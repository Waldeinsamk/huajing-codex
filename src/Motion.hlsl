// 只读取花境预先处理过的预乘色壁纸。坐标始终固定，动态光线与雪粒独立于底图。
// 参数按 16 字节对齐，与 MotionSurface.cs 的 Uniforms 一致。
#ifdef PREVIEW_FX
// 小窗预览复用相同的粒子、着色和反射方程，仅接收预览图片，不包含面板上的样例文字。
sampler2D PreviewPaper : register(s0);
float2 TimeGain : register(c0);
float2 ArtTone : register(c1);
float2 Crop : register(c2);
#define Seconds TimeGain.x
#define Gain TimeGain.y
#define Paper ArtTone.x
#define Dark ArtTone.y
#define Effect PREVIEW_FX
#else
Texture2D<float4> Picture : register(t0);
cbuffer Sky : register(b0) {
    float Seconds, Gain, Effect, Paper;
    float OriginX, OriginY, CropX, CropY;
    float Width, Height, Dark, Reserved;
};

// 单个覆盖视口的三角形，不需要顶点缓冲区、深度缓冲区或图片插值。
float4 Screen(uint id : SV_VertexID) : SV_Position {
    float2 v=float2((id<<1)&2,id&2);
    return float4(v*float2(2,-2)+float2(-1,1),0,1);
}
#endif

// 稳定的空间种子。时间只进入平滑变化的相位，不使用逐帧随机闪烁。
float2 seed(float2 p) {
    float3 k=frac(p.xyx*float3(.1031,.1030,.0973));
    k+=dot(k,k.yzx+33.33);
    return frac((k.xx+k.yz)*k.zy);
}
float grain(float x) {
    float2 h=seed(float2(floor(x),19));
    float2 j=seed(float2(floor(x)+1,19));
    float f=frac(x);
    return lerp(h.x,j.x,f*f*(3-2*f));
}
float gauss(float x) { return exp2(-x*x); }

// 单颗星有明亮的星核、低亮光晕，亮度随各自周期呼吸。所在位置与原画绑定。
float stars(float2 p,float density,float time) {
    float2 grid=p*float2(1.77778,1)*density;
    float2 cell=floor(grid);
    float2 r=seed(cell);
    float2 q=frac(grid)-.15-.70*r;
    float twinkle=.54+.46*sin(time*(.67+1.28*r.y)+22*r.x);
    float d=dot(q,q);
    float glow=exp2(-d*162)+2.6*exp2(-d*1550);
    return glow*twinkle*smoothstep(.61,.94,seed(cell+17.2).y);
}

// 发光粒子在磁力线方向形成光帘。两层波峰分别向两侧传递，离光帘下缘越远越偏紫。
float3 curtain(float2 p,float time,float ridge,float span,float second) {
    float x=p.x+.056*p.y+.019*sin(7*p.x+time*.29+second);
    float a=x*9.1+time*.43+second*2.8;
    float b=x*22-time*.66+1.2*sin(a);
    float lineY=ridge+span*(.61*sin(a)+.25*sin(b)+.09*sin(2.4*b+a));
    float h=lineY-p.y;
    float height=.055+.091*grain(x*6.2-time*.21);
    float across=x+.024*sin(14*x+time*.56)+.007*sin(37*x-time*.35)+time*.031;
    float folds=grain(across*33)*.46+grain(across*92)*.35+grain(across*243)*.19;
    float body=smoothstep(-.021,.016,h)*exp2(-max(0,h)*1.52/height);
    float foot=gauss((h-.002)/.0095);
    float halo=gauss((h-.018)/.093);
    float rays=(.095+2.11*folds*folds)*(.28+.92*grain(9*x+time*.35+second));
    float3 tint=lerp(float3(.18,1,.59),float3(.67,.37,1),smoothstep(.006,.108,h+.04*second));
    return tint*((body*1.24+.49*foot)*rays+.097*halo);
}

// 用同一位置和时刻计算天幕及倒影。水面法线由不同方向的行波叠加，岸线外没有倒影。
// 所有计算发生在原图的归一化坐标里，因此窗口分屏后光带仍贴合山峰与湖岸。
float3 northernLights(float2 p,float time) {
    bool ice=Paper==12;
    bool alpine=Paper==10;
    float shore=ice?.508:.625;
    bool lake=(ice||alpine)&&p.y>shore;
    float2 sky=p;
    float transmittance=1;
    float glint=0;
    if(lake) {
        float z=p.y-shore;
        float travel=log2(1+z*6.5);
        float wave=.57*sin(154*travel+18*p.x-time*1.47)
                   +.26*sin(306*travel-47*p.x-time*2.06)
                   +.17*sin(603*travel+81*p.x+time*2.36);
        float shade=smoothstep(0,.047,z)*smoothstep(ice?.63:.82,ice?.69:.88,p.y);
        float left=(ice?.264:.181)*(1-smoothstep(0,.096,z));
        float right=(ice?.666:.712)+.34*smoothstep(0,.057,z);
        float water=smoothstep(left,left+.03,p.x)*(1-smoothstep(right-.014,right+.018,p.x));
        sky.y=shore-z*(ice?1.0:1.12)+wave*(.004+.049*z);
        sky.x+=z*(.009*sin(191*travel+time)+.028*wave);
        transmittance=water*smoothstep(0,.036,z)*(.35+.38*shade)*(.62+.45*wave);
        glint=water*pow(saturate(wave+.05),5.0)*(.10+.22*shade);
    }
    float high=ice?.262:(alpine?.40:.32);
    float slope=ice?.09:(alpine?.20:.135);
    float ridge=high-slope*sky.x+.017*sin(sky.x*6-time*.24);
    float ceiling=ice?.291:(alpine?.50:.428);
    if(alpine) ceiling=min(ceiling,.151+sky.x*1.20);
    if(ice) ceiling-=.094*gauss((sky.x-.884)/.052);
    float mask=1-smoothstep(ceiling-.04,ceiling+.013,sky.y);
    float3 light=0;
    if(mask>.001) {
        light=curtain(sky,time,ridge,.065,0);
#ifndef PREVIEW_FX
        // 桌面版再叠一层远处的紫蓝光帘。面板小图只展示近处光帘，减少额外开销。
        light+=.49*curtain(sky,-.71*time,ridge-.062,.047,1);
#endif
        light*=mask*transmittance;
        if(!lake)light+=float3(.76,.89,1)*stars(sky,17,time)*mask*.51;
    }
    return light+float3(.25,.85,1)*glint;
}

// 不同景深的雪粒按重力方向下落，阵风有独立相位。远处较慢，近处有柔和的散焦。
float snowPlane(float2 xy,float time,float scale,float speed,float radius,float offset) {
    float t=time*speed;
    float2 q=xy*scale+float2(-.38*t+.16*sin(.75*t+offset),-t)+offset;
    q.x+=.167*sin(xy.y*5.6-.75*t+offset);
    float2 cell=floor(q);
    float2 rnd=seed(cell);
    float2 delta=frac(q)-.2-.60*rnd;
    delta.x+=.091*sin(time*(.83+.52*rnd.x)+rnd.y*33);
    delta.y+=.034*sin(time*.96+rnd.x*41);
    float size=radius*(.51+.95*rnd.y);
    float d=dot(delta,delta)/(size*size);
    float opacity=smoothstep(.26,.88,seed(cell+3.76).x);
    return (exp2(-d)+.20*exp2(-d*.19))*opacity;
}

// 明暗只影响补光色调。始终输出底图原有的 Alpha，禁止光效盖厚文字或填满透明像素。
#ifdef PREVIEW_FX
float4 Weather(float2 uv : TEXCOORD0) : COLOR0 {
    float4 base=tex2D(PreviewPaper,uv);
    float2 p=(1-Crop)*float2(.50,.28)+uv*Crop;
    float2 space=uv*float2(516.0/290,1);
#else
float4 Weather(float4 at : SV_Position) : SV_Target {
    float4 base=Picture.Load(int3(int2(at.xy),0));
    if(base.a==0||Gain==0)return base;
    float2 uv=at.xy/float2(Width,Height);
    float2 p=float2(OriginX,OriginY)+uv*float2(CropX,CropY);
    float2 space=at.xy/Height;
#endif
    float3 emission=0;
    if(Effect==1) {
        emission=northernLights(p,Seconds);
    } else if(Effect==2) {
        float flakes=snowPlane(space,Seconds,19,.56,.025,6.4)*.78
                    +snowPlane(space,Seconds,11,.63,.024,15.9)*1.34
                    +snowPlane(space,Seconds,5,.52,.021,28.3)*.94;
        emission=float3(.74,.91,1.00)*flakes;
    } else {
        float field=stars(space*float2(.5625,1),12,Seconds)*.83+
                    stars(space*float2(.5625,1)+.237,23,Seconds*.71)*.63;
        emission=lerp(float3(1,.79,.36),float3(.55,.83,1),.5+.5*sin(6*uv.x+Seconds*.25))*field;
    }
    float3 glow=saturate(emission*Gain);
    float3 bright=base.rgb+(base.a-base.rgb)*glow;
    float3 cool=base.rgb*(1-saturate(.86*glow.grb+.12*glow.brg));
    float3 finalColor=lerp(cool,bright,Dark);
    // 对关闭文字保护的高浓度原图同样限制额外亮度变化。
    return float4(clamp(finalColor,max(0,base.rgb-.22),min(base.a,base.rgb+.22)),base.a);
}
