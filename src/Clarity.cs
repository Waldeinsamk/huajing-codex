// 全区清晰模式。只处理用户选中的壁纸，不读取窗口、屏幕、输入或对话内容。
using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace Huajing
{
    internal static class Clarity
    {
        // 预先计算亮度修正。第一维是原有透明度，第二维为预乘亮度。
        // 两张查找表由所有画面复用，避免每次移动滑块都逐像素开方或相除。
        private static readonly short[] LightTone = BuildTone(false);
        private static readonly short[] DarkTone = BuildTone(true);

        private static short[] BuildTone(bool dark)
        {
            var map = new short[256 * 256];
            for (int a = 1; a <= 255; a++)
            {
                for (int y = 0; y <= a; y++)
                {
                    // 柔和的 S 曲线增强中间调的笔触。浅色主题提亮最暗处，深色主题收敛最亮处。
                    double t = (double)y / a;
                    double contrast = 0.42 * t * (1.0 - t) * (2.0 * t - 1.0);
                    double balance = dark ? -0.09 * t * t : 0.09 * (1.0 - t) * (1.0 - t);
                    map[(a << 8) | y] = (short)Math.Round((contrast + balance) * a * 256.0);
                }
            }
            return map;
        }

        // 返回调用方负责释放的预乘 BGRA 图像。取景、模糊、中央淡化和夜间模式沿用原有算法。
        public static Bitmap Render(Art art, int w, int h, int strength, int blur, int focus, bool night, bool dark, int textContrast=0,bool adaptive=false)
        {
            if (art == null) throw new ArgumentNullException("art");
            int level = Math.Max(0, Math.Min(100, strength));
            Bitmap image = art.Render(w, h, level == 0 ? 0 : 100, blur, focus, night);
            try
            {
                if(level>0 && adaptive) AdjustScene(image,level,dark,textContrast);
                else if (level > 0) Adjust(image, level, dark, textContrast);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        // 只对已裁好的整张壁纸采样。展开冰湖等暗场的层次，控制高光。
        // 整张图使用受限的透明度保护文字。夜间和原图自带的透明度都按比例保留。
        private static unsafe void AdjustScene(Bitmap image,int level,bool dark,int style) {
            int w=image.Width,h=image.Height;
            int strength=level*((dark?28:33)-4*Math.Max(0,Math.Min(2,style)));
            var pixels=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
            try {
                int[] hist=new int[256];int samples=0;
                for(int y=0;y<h;y+=Math.Max(1,h/96)) {
                    byte* row=(byte*)pixels.Scan0+y*pixels.Stride;
                    for(int x=0;x<w;x+=Math.Max(1,w/48)) {
                        byte* p=row+4*x;
                        if(p[3]<8)continue;
                        int lum=(54*p[2]+183*p[1]+19*p[0]+128)>>8;
                        hist[Math.Min(255,lum*255/p[3])]++;samples++;
                    }
                }
                // 忽略极少数极亮、极暗像素；近乎纯色的图片不作强制拉伸。
                int lo=0,hi=255,minCount=samples/33,acc=0;
                while(lo<255&&(acc+=hist[lo])<=minCount)lo++;
                acc=0;
                while(hi>0&&(acc+=hist[hi])<=minCount)hi--;
                if(hi-lo<22){lo=0;hi=255;}
                var lut=new byte[256];
                for(int v=0;v<256;v++) {
                    double stretched=Math.Max(0,Math.Min(255,(v-lo)*255.0/(hi-lo)));
                    lut[v]=(byte)Math.Round(.26*v+.74*stretched);
                }
                for(int y=0;y<h;y++) {
                    byte* p=(byte*)pixels.Scan0+y*pixels.Stride;
                    for(int x=0;x<w;x++,p+=4) {
                        int a=p[3],next=(a*strength+5000)/10000;
                        if(next==0){*(uint*)p=0;continue;}
                        for(int channel=0;channel<3;channel++){
                            int value=a==255?p[channel]:Math.Min(255,(p[channel]*255+a/2)/a);
                            p[channel]=(byte)((lut[value]*next+127)/255);
                        }
                        p[3]=(byte)next;
                    }
                }
            } finally {image.UnlockBits(pixels);}
        }

        // 每个颜色分量的定点值含 8 位小数，覆盖系数含 14 位小数。
        // 最后一次性舍入，并保证任何分量都不超过该像素的透明度。
        private static byte Channel(int value, int opacity, int alpha)
        {
            int scaled = (value * opacity + (1 << 21)) >> 22;
            return (byte)(scaled < 0 ? 0 : scaled > alpha ? alpha : scaled);
        }

        // 只观察壁纸自身的预乘颜色。浅色界面去掉冲淡深色字的白色分量，深色界面反向处理。
        // 同步降低透明度通道，尽可能保留壁纸在浅底或深底上的颜色，避免做整图灰度化。
        private static unsafe void PreserveContrast(byte* pixel, bool dark, int style)
        {
            int a=pixel[3];
            int lo=Math.Min(pixel[0],Math.Min(pixel[1],pixel[2]));
            int hi=Math.Max(pixel[0],Math.Max(pixel[1],pixel[2]));
            int neutral=dark ? a-hi : lo;
            int removed=style==1 ? (neutral*13+8)/16 : neutral;
            int subtract=dark ? 0 : removed;
            int remaining=a-removed;
            if (remaining==0) { *(uint*)pixel=0; return; }

            // 两档分别限制画面覆盖比例与最亮笔触的染色量。上限随滑块、阅读区和夜间参数同比缩放。
            int tint=(dark ? a-lo : hi)-removed;
            int alphaCap=(a*(style==1 ? 10 : 6)+8)/16;
            int tintCap=(a*(style==1 ? 6 : 3)+8)/16;
            int scale=remaining>alphaCap ? (alphaCap*4096)/remaining : 4096;
            if (tint>tintCap) scale=Math.Min(scale,(tintCap*4096)/tint);
            for (int i=0;i<3;i++) pixel[i]=(byte)(((pixel[i]-subtract)*scale+2048)>>12);
            pixel[3]=(byte)((remaining*scale+2048)>>12);
        }

        // 将色彩调整和对比度保护合并为一次遍历，不需要额外窗口或逐帧处理。
        private static unsafe void Adjust(Bitmap image, int level, bool dark, int textContrast)
        {
            // 满档下浅色最多覆盖 33%，深色最多覆盖 28%，覆盖量随滑杆线性变化。
            // 饱和度最多增加 42%，依靠提升色彩区分度保留画面表现力。
            int opacity = (int)Math.Round(level * (dark ? 0.0028 : 0.0033) * 16384);
            int saturation = (int)Math.Round(level * 0.0042 * 256);
            short[] tone = dark ? DarkTone : LightTone;
            int w = image.Width, h = image.Height;
            var rect = new Rectangle(0, 0, w, h);
            BitmapData data = image.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                // 逐行原地处理，尊重实际行距，不分配第二张全尺寸位图。
                if (Math.Abs((long)data.Stride) < 4L * w) throw new InvalidOperationException("壁纸缓冲区行宽无效。");
                for (int y = 0; y < h; y++)
                {
                    byte* p = (byte*)data.Scan0 + y * data.Stride;
                    for (int x = 0; x < w; x++, p += 4)
                    {
                        // 按原始透明度计算贡献，完全透明区域保持透明，半透明边缘不出现深色轮廓。
                        int a = p[3];
                        int alpha = (a * opacity + 8192) >> 14;
                        if (alpha == 0) { p[0] = p[1] = p[2] = p[3] = 0; continue; }
                        int b = p[0], g = p[1], r = p[2];
                        int luma = (54 * r + 183 * g + 19 * b + 128) >> 8;
                        int shift = (tone[(a << 8) | luma] * level) / 100 - luma * saturation;
                        int gain = 256 + saturation;
                        p[0] = Channel(b * gain + shift, opacity, alpha);
                        p[1] = Channel(g * gain + shift, opacity, alpha);
                        p[2] = Channel(r * gain + shift, opacity, alpha);
                        p[3] = (byte)alpha;
                        if (textContrast>0) PreserveContrast(p,dark,textContrast);
                    }
                }
            }
            finally { image.UnlockBits(data); }
        }
    }
}
