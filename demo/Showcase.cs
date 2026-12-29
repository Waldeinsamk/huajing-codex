// 花境 2.8 离线展示。只使用内置作品、程序自建的无窗口纹理和固定文字示例。
// 与正式应用分开编译。不会启动花境面板、连接 Codex、枚举窗口或读取桌面内容。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Imaging;
using W=System.Windows;
using UI=System.Windows.Controls;
using Media=System.Windows.Media;

namespace Huajing {
    internal sealed partial class WallpaperSurface {
        // 与 MotionCheck 相同的无窗口管线。动画只改变光照和粒子，底图坐标及 Alpha 保持不变。
        internal sealed class DemoPaper:IDisposable {
            readonly MotionPipeline pipeline;
            readonly MotionProfile profile;
            readonly Bitmap image;
            readonly GCHandle pixels;
            double previous=-1;
            internal DemoPaper(WallpaperSurface gpu,int index,int effect,int opacity) {
                using(var art=new Art(index,""))
                using(var data=Clarity.Render(art,1280,720,100,0,0,false,true,0,true)){
                    profile=new MotionProfile{Picture=index,Style=effect,Rate=15,Fast=true,Enabled=true,
                        Amount=opacity,Dark=true,Aspect=art.Ratio};
                    pipeline=new MotionPipeline(gpu,1280,720);
                    pipeline.Prepare(gpu.device);
                    pipeline.UploadPaper(data);
                    pixels=GCHandle.Alloc(pipeline.TestPixels,GCHandleType.Pinned);
                    image=new Bitmap(1280,720,1280*4,PixelFormat.Format32bppPArgb,pixels.AddrOfPinnedObject());
                }
            }
            internal Bitmap At(double t) {
                t=Math.Floor((t+.000001)*profile.Frames)/profile.Frames;
                if(t!=previous){pipeline.Draw(profile,t);previous=t;}
                return image;
            }
            public void Dispose() {
                image.Dispose();pixels.Free();Free(ref pipeline.Staging);pipeline.Dispose();
            }
        }
        // 每种场景单独创建设备，重叠转场时不共用输入纹理或常量。
        internal static WallpaperSurface DemoDevice() {
            try{return new WallpaperSurface(true);}catch{return new WallpaperSurface(false);}
        }
    }

    internal sealed class Showcase:IDisposable {
        const int Wd=1920,Ht=1080;
        const float Scale=1.5f;
        const double Period=15;
        const double Intro=8,Length=Intro+26;
        readonly WallpaperSurface[] devices=new WallpaperSurface[5];
        readonly WallpaperSurface.DemoPaper[] paper=new WallpaperSurface.DemoPaper[5];
        readonly Bitmap underlay=ImagePlane(),branding=ImagePlane(),scene=ImagePlane(),frame=ImagePlane();
        readonly Bitmap[] labels=new Bitmap[4];
        readonly Bitmap[] stages=new Bitmap[5];
        readonly PointF[] targets=new PointF[5];
        // 五个点击前后的实际启动页状态与按钮位置。帧数与屏幕刷新率无关。
        readonly Bitmap[] gallery=new Bitmap[6];
        readonly PointF[] galleryTargets=new PointF[5];
        static readonly double[] galleryTicks={1.38,2.69,4.14,5.28,6.63};
        RectangleF monitor;
        readonly byte[] bytes=new byte[Wd*Ht*4];
        readonly string[] names={"静夜冰湖","晨曦冰川","星月夜","静夜冰湖"};
        readonly string[] fx={"极光","飘雪","星光"};
        static readonly Color pearl=Color.FromArgb(244,249,251),mist=Color.FromArgb(194,212,226),mint=Color.FromArgb(157,245,215);
        // 坐标以 1280 × 720 为基准。中文为宋体，英文数字为 Times New Roman。
        static Bitmap ImagePlane(){return new Bitmap(Wd,Ht,PixelFormat.Format32bppPArgb);}
        static Graphics Canvas(Bitmap page){
            var g=Graphics.FromImage(page);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.InterpolationMode=InterpolationMode.Bilinear;
            g.ScaleTransform(Scale,Scale);
            return g;
        }
        static void Text(Graphics g,string content,float x,float y,float px,Color ink,bool latin=false,bool bold=false,bool centered=false){
            using(var format=(StringFormat)StringFormat.GenericTypographic.Clone())
            using(var brush=new SolidBrush(ink))
            using(var font=new Font(latin?"Times New Roman":"SimSun",px,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel)){
                format.Alignment=centered?StringAlignment.Center:StringAlignment.Near;
                format.LineAlignment=StringAlignment.Center;
                format.FormatFlags|=StringFormatFlags.NoWrap;
                g.DrawString(content,font,brush,new PointF(x,y),format);
            }
        }
        static GraphicsPath Round(float x,float y,float w,float h,float r) {
            float d=r*2;
            var p=new GraphicsPath();
            p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure();return p;
        }
        static void Plaque(Graphics g,float x,float y,float w,float h,float r,Color fill,Color stroke,float thickness) {
            using(var p=Round(x,y,w,h,r))
            using(var b=new SolidBrush(fill))
            using(var pen=new Pen(stroke,thickness)) {
                g.FillPath(b,p);if(thickness>0)g.DrawPath(pen,p);
            }
        }
        static void Dot(Graphics g,float x,float y,float r,Color c) {
            using(var b=new SolidBrush(c))g.FillEllipse(b,x-r,y-r,r*2,r*2);
        }
        static void Line(Graphics g,float x1,float y1,float x2,float y2,float w,Color c){
            using(var pen=new Pen(c,w)){pen.StartCap=pen.EndCap=LineCap.Round;g.DrawLine(pen,x1,y1,x2,y2);}
        }
        static void Petals(Graphics g,float x,float y){
            var save=g.Save();g.TranslateTransform(x,y);
            using(var b=new SolidBrush(pearl))for(int i=0;i<5;i++){g.FillEllipse(b,-5.5f,-20,11,15.3f);g.RotateTransform(72);}
            Dot(g,0,0,3.3f,Color.FromArgb(255,212,136));g.Restore(save);
        }
        // 固定的桌面工作区示例。代码只绘制示例内容，不需要任何已有会话或桌面截图。
        static void PaintWorkspace(Graphics g){
            using(var b=new LinearGradientBrush(new Rectangle(0,0,1280,720),Color.FromArgb(16,24,37),Color.FromArgb(10,16,24),90f)){
                g.FillRectangle(b,0,0,1280,720);
            }
            Text(g,"今天想做点什么？",640,321,39,Color.White,false,true,true);
            for(int i=8;i>=1;i--)Plaque(g,344-i,367-i*.25f,592+i*2,115+i*.95f,22+i*.45f,Color.FromArgb(3,0,0,0),Color.Transparent,0);
            Plaque(g,344,362,592,116,22,Color.FromArgb(29,37,49),Color.FromArgb(140,171,185,204),1.1f);
            Text(g,"描述任务，或输入",368,393,18,Color.FromArgb(209,220,234));
            Text(g,"/",519,393,22,pearl,true);
            Text(g,"查看命令",534,393,18,Color.FromArgb(209,220,234));
            Line(g,369,447,385,447,2.1f,pearl);Line(g,377,439,377,455,2.1f,pearl);
            using(var p=new Pen(mist,1.6f)){
                p.LineJoin=LineJoin.Round;
                g.DrawPolygon(p,new[]{new PointF(411,440),new PointF(418,440),new PointF(421,443),new PointF(429,443),new PointF(429,454),new PointF(411,454)});
            }
            Text(g,"选择文件夹",439,447,15.5f,pearl);
            Text(g,"Codex",803,446,19,pearl,true,true);
            Line(g,860,445,864,449,1.6f,pearl);Line(g,864,449,868,445,1.6f,pearl);
            Dot(g,903,446,17,pearl);
            var ink=Color.FromArgb(21,28,40);
            Line(g,903,453,903,439,2,ink);Line(g,897,445,903,439,2,ink);Line(g,903,439,909,445,2,ink);
        }
        // 将品牌和章节信息置于画面边缘，中央工作区保留完整天空、山脊和水面。
        static void PaintBrand(Graphics g) {
            using(var top=new LinearGradientBrush(new Rectangle(0,0,1280,123),Color.FromArgb(96,5,13,25),Color.FromArgb(0,5,13,25),90))
            using(var bottom=new LinearGradientBrush(new Rectangle(0,561,1280,159),Color.FromArgb(0,6,12,25),Color.FromArgb(182,4,12,22),90)){
                g.FillRectangle(top,0,0,1280,123);g.FillRectangle(bottom,0,561,1280,159);
            }
            Petals(g,60,52);
            Text(g,"花境",92,52,32,pearl,false,true);
            Line(g,176,41,176,63,1,Color.FromArgb(117,mist));
            Text(g,"2.9.1",193,53,23,mist,true);
        }
        void PaintCaption(Graphics g,int id) {
            bool still=id==3;
            var tint=still?mist:mint;
            Plaque(g,1093,32,145,42,21,Color.FromArgb(92,7,18,32),Color.FromArgb(85,204,231,243),1);
            Dot(g,1118,53,7.8f,Color.FromArgb(30,tint));Dot(g,1118,53,3.7f,tint);
            Text(g,still?"性能模式":"动态模式",1176,53,18,pearl,false,false,true);
            Text(g,(still?"04":"0"+(id+1)),43,647,22,tint,true);
            Line(g,81,647,111,647,1,Color.FromArgb(158,tint));
            Text(g,names[id],128,646,28,pearl,false,true);
            if(still)Text(g,"静态壁纸",1135,648,23,pearl);
            else for(int j=0;j<3;j++){
                float x=981+100*j;
                Text(g,fx[j],x+23,646,21,j==id?mint:mist,false,j==id,true);
                Line(g,x,670,x+46,670,j==id?3:1.3f,j==id?mint:Color.FromArgb(82,mist));
            }
        }

        // 把仅含固定示例的内存视觉树绘制到离线画布，所有帧都不调用屏幕采集接口。
        static Bitmap PanelBitmap(W.FrameworkElement container) {
            var raster=new RenderTargetBitmap(1864,1356,192,192,Media.PixelFormats.Pbgra32);
            raster.Render(container);
            var image=new Bitmap(1864,1356,PixelFormat.Format32bppPArgb);
            var locked=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.WriteOnly,image.PixelFormat);
            try{raster.CopyPixels(new W.Int32Rect(0,0,image.Width,image.Height),locked.Scan0,locked.Stride*image.Height,locked.Stride);}
            finally{image.UnlockBits(locked);}
            return image;
        }
        // 通过真正的图库按钮选择梵高、星月夜、全部、晨曦冰川、静夜冰湖，示例不触发客户端启动。
        void SetupGallery(Panel panel,W.FrameworkElement container) {
            panel.UseMotion(true);
            panel.OpenLauncher();
            var steps=new[]{panel.Find<UI.Button>("GalleryVanGogh"),panel.GalleryItem(6),
                panel.Find<UI.Button>("GalleryAll"),panel.GalleryItem(11),panel.GalleryItem(12)};
            string[] selected={"静夜冰湖","静夜冰湖","星月夜","星月夜","晨曦冰川","静夜冰湖"};
            for(int i=0;i<gallery.Length;i++){
                if(i>0)steps[i-1].RaiseEvent(new W.RoutedEventArgs(UI.Button.ClickEvent));
                if(panel.Find<UI.TextBlock>("NowTitle").Text!=selected[i])throw new Exception("Unexpected sample selection");
                string type=i==2||i==3?"星光":i==4?"飘雪":"极光";
                panel.Find<UI.TextBlock>("NowDetail").Text="普通壁纸  ·  "+type+"动效  ·  固定示例";
                container.Measure(new W.Size(932,678));container.Arrange(new W.Rect(0,0,932,678));container.UpdateLayout();
                if(i<steps.Length) {
                    var button=steps[i];
                    if(button.ActualWidth<24||button.Visibility!=W.Visibility.Visible)throw new Exception("Missing gallery button");
                    var point=button.TranslatePoint(new W.Point(button.ActualWidth*.51,button.ActualHeight*.54),container);
                    galleryTargets[i]=new PointF((float)point.X,(float)point.Y);
                }
                gallery[i]=PanelBitmap(container);
            }
            panel.OpenStudio();panel.UseMotion(false);
        }
        // 在内存中排版正式的 XAML。只设置测试目录下的固定偏好，不调用 Panel.Start 或显示任何窗口。
        void SetupStudio() {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"demo-prefs.json");
            var demo=new Options{Index=12,Clear=true,ClearStrength=100,ClearFocus=0,TextContrast=0,
                MotionLevel=96,MotionRate=15,Enabled=true,FastAdapter=true,ScrollFirst=true};
            if(!demo.Save(path))throw new IOException("Demo settings could not be created.");
            using(var a=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var b=new EventWaitHandle(false,EventResetMode.ManualReset))
            using(var panel=new Panel(a,b,path)) {
                var container=(W.FrameworkElement)panel.Find<UI.Grid>("Bar");
                while(Media.VisualTreeHelper.GetParent(container) is W.FrameworkElement&&
                      !(Media.VisualTreeHelper.GetParent(container) is UI.Viewbox))container=(W.FrameworkElement)Media.VisualTreeHelper.GetParent(container);
                System.Windows.Documents.TextElement.SetFontFamily(container,new Media.FontFamily("Times New Roman, SimSun"));
                Click(panel,"ModeDark");
                SetupGallery(panel,container);
                // 依次模拟预览控件的选中态，定位点取自相关按钮中心，保持随布局更新。
                string[] actions={"MotionMode","MotionOptions","Scene2","Scene0","BackToStill"};
                for(int j=0;j<actions.Length;j++) {
                    if(j>0)Click(panel,actions[j-1]);
                    var button=panel.Find<UI.Button>(actions[j]);
                    var preview=panel.Find<UI.Image>("Preview");
                    preview.Source=null;
                    panel.Find<UI.TextBlock>("ArtMeta").Text=j==0?"模拟预览":"动效预览";
                    panel.Find<UI.TextBlock>("Status").Text=j==0?"性能模式  ·  静夜冰湖  ·  固定示例":
                        "动态模式  ·  "+(j==3?"飘雪":"极光")+"  ·  15 FPS  ·  固定示例";
                    panel.Find<UI.TextBlock>("MotionDevice").Text="当前显卡  ·  "+devices[0].AdapterName;
                    container.Measure(new W.Size(932,678));container.Arrange(new W.Rect(0,0,932,678));container.UpdateLayout();
                    if(button.ActualWidth<20||button.Visibility!=W.Visibility.Visible)throw new Exception("Invalid demo button "+actions[j]);
                    var point=button.TranslatePoint(new W.Point(button.ActualWidth*.56,button.ActualHeight*.63),container);
                    targets[j]=new PointF((float)point.X,(float)point.Y);
                    // 预览 Image 未放图片时没有固有尺寸，使用 XAML 分配给它的固定视口。
                    var viewport=panel.Find<UI.Grid>("SampleViewport");
                    var box=viewport.TranslatePoint(new W.Point(0,0),container);
                    monitor=new RectangleF((float)box.X,(float)box.Y,(float)viewport.ActualWidth,(float)viewport.ActualHeight);
                    if(monitor.Width<500||monitor.Height<280)throw new Exception("Missing preview bounds");
                    stages[j]=PanelBitmap(container);
                }
            }
        }
        static void Click(Panel sample,string id){
            sample.Find<UI.Button>(id).RaiseEvent(new W.RoutedEventArgs(UI.Button.ClickEvent));
        }
        static float Ease(double x) {x=Math.Max(0,Math.Min(1,x));return (float)(x*x*(3-2*x));}
        static void Blend(Graphics g,Bitmap src,float amount) {
            if(amount<=0)return;
            if(amount>=1){g.DrawImageUnscaled(src,0,0);return;}
            using(var attr=new ImageAttributes()) {
                var colors=new ColorMatrix{Matrix33=amount};
                attr.SetColorMatrix(colors);
                g.DrawImage(src,new Rectangle(0,0,Wd,Ht),0,0,Wd,Ht,GraphicsUnit.Pixel,attr);
            }
        }

        // 白色指针轨迹只是演示图形。按键涟漪和移动均由时间轴生成，没有鼠标输入注入。
        void Pointer(Graphics g,double t,bool home=false) {
            double[] ticks=home?galleryTicks:new double[]{1.36,3.0,4.57,6.37,8.06};
            var from=home?new PointF(349,460):new PointF(569,377);
            PointF p=from;
            for(int i=0;i<ticks.Length;i++){
                float k=Ease((t-ticks[i]+.74)/.64);
                var to=home?galleryTargets[i]:targets[i];
                p=new PointF(from.X+(to.X-from.X)*k,from.Y+(to.Y-from.Y)*k-(float)Math.Sin(k*Math.PI)*12);
                double dt=t-ticks[i];
                if(dt>=0&&dt<.40){
                    float wave=Ease(dt/.40);
                    using(var pen=new Pen(Color.FromArgb((int)(220*(1-wave)),home?Color.FromArgb(66,219,177):Color.FromArgb(5,145,113)),2.5f))
                        g.DrawEllipse(pen,to.X-8-17*wave,to.Y-8-17*wave,16+34*wave,16+34*wave);
                }
                if(t<ticks[i])break;
                from=to;
            }
            var state=g.Save();g.TranslateTransform(p.X,p.Y);
            using(var pen=new Pen(Color.White,1.6f))
            using(var b=new SolidBrush(Color.FromArgb(15,31,44))){
                var arrow=new[]{new PointF(0,0),new PointF(1.3f,22),new PointF(7,17),
                    new PointF(11,25),new PointF(15.5f,22.8f),new PointF(11.5f,15),new PointF(19.8f,14)};
                pen.LineJoin=LineJoin.Round;g.FillPolygon(b,arrow);g.DrawPolygon(pen,arrow);
            }
            g.Restore(state);
        }
        // 首段在点图时切换后方的示例壁纸。GIF 只取面板区域，首尾在同一位置自然衔接。
        void Gallery(double t,bool cropOnly) {
            int part=0;
            while(part<galleryTicks.Length&&t>=galleryTicks[part])part++;
            using(var g=Canvas(scene)) {
                g.Clear(Color.FromArgb(14,24,34));
                if(!cropOnly){
                    int art=part==2||part==3?2:part==4?1:0;
                    g.DrawImage(paper[art].At(t+1),new RectangleF(0,0,1280,720));
                }
                g.TranslateTransform(174,21);
                g.DrawImage(gallery[part],new Rectangle(0,0,932,678));
                Pointer(g,t,true);
            }
        }
        void Studio(double t) {
            int step=t<1.36?0:t<3?1:t<4.57?2:t<6.37?3:t<8.06?4:0;
            using(var g=Canvas(scene)){
                g.Clear(Color.FromArgb(14,24,34));
                g.DrawImage(paper[step==0?3:step==3?4:0].At(t+1),new RectangleF(0,0,1280,720));
                using(var shade=new SolidBrush(Color.FromArgb(64,0,8,18)))g.FillRectangle(shade,0,0,1280,720);
                g.TranslateTransform(174,21);
                g.DrawImage(stages[step],new Rectangle(0,0,932,678));
                var save=g.Save();
                using(var bounds=Round(monitor.Left+.5f,monitor.Top+.5f,monitor.Width-1,monitor.Height-1,13)){
                    g.SetClip(bounds,CombineMode.Intersect);
                    g.DrawImage(paper[step==0?3:step==3?4:0].At(t+1),monitor);
                }
                g.Restore(save);
                Pointer(g,t);
            }
        }

        // 三段景色间做短叠化。第一段在结尾前从负时间进入，跨越循环边界时相位连续。
        void Workspace(int id,double time) {
            using(var g=Graphics.FromImage(scene)){
                g.DrawImageUnscaled(underlay,0,0);
                g.InterpolationMode=InterpolationMode.Bilinear;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(paper[id].At(time),new Rectangle(0,0,Wd,Ht));
                g.DrawImageUnscaled(branding,0,0);g.DrawImageUnscaled(labels[id],0,0);
            }
        }
        Bitmap Render(double t) {
            using(var g=Graphics.FromImage(frame)){
                if(t<Intro){
                    Gallery(t,false);Blend(g,scene,1);
                    if(t>Intro-.44){Workspace(0,1+t-Intro);Blend(g,scene,Ease((t-Intro+.44)/.44));}
                    return frame;
                }
                t-=Intro;
                if(t<Period) {
                    int k=(int)(t/5);
                    double at=t-k*5;
                    Workspace(k,at+1);Blend(g,scene,1);
                    if(at>=4.5){Workspace((k+1)%3,at-4);Blend(g,scene,Ease((at-4.5)*2));}
                }else if(t<24.6) {
                    double shot=t-Period;
                    if(shot<.48){Workspace(0,1+shot);Blend(g,scene,1);}
                    Studio(shot);
                    Blend(g,scene,Ease(shot/.48));
                    if(shot>9.08){Workspace(3,0);Blend(g,scene,Ease((shot-9.08)/.52));}
                }else {
                    Workspace(3,0);Blend(g,scene,1);
                }
            }
            return frame;
        }
        internal Showcase(bool studio) {
            using(var g=Canvas(underlay))PaintWorkspace(g);
            using(var g=Canvas(branding))PaintBrand(g);
            for(int i=0;i<labels.Length;i++){
                labels[i]=ImagePlane();
                using(var g=Canvas(labels[i]))PaintCaption(g,i);
            }
            int[] ids={12,11,6,12,12},effects={1,2,3,1,2};
            for(int i=0;i<devices.Length;i++){
                devices[i]=WallpaperSurface.DemoDevice();
                paper[i]=new WallpaperSurface.DemoPaper(devices[i],ids[i],effects[i],i==3?0:96);
            }
            if(studio)SetupStudio();
        }
        // 仅将 BGRA 帧写入二进制标准输出。诊断信息使用标准错误，防止污染编码流。
        void WriteFrame(Stream stream,double t,bool galleryOnly) {
            if(galleryOnly)Gallery(t,true);
            Bitmap canvas=galleryOnly?scene:Render(t);
            var data=canvas.LockBits(new Rectangle(0,0,Wd,Ht),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try{
                if(data.Stride!=Wd*4)throw new InvalidOperationException();
                Marshal.Copy(data.Scan0,bytes,0,bytes.Length);
            }finally{canvas.UnlockBits(data);}
            stream.Write(bytes,0,bytes.Length);
        }
        public void Dispose(){
            foreach(var p in paper)if(p!=null)p.Dispose();
            foreach(var d in devices)if(d!=null)d.Dispose();
            foreach(var m in labels)if(m!=null)m.Dispose();
            foreach(var m in stages)if(m!=null)m.Dispose();
            foreach(var m in gallery)if(m!=null)m.Dispose();
            frame.Dispose();scene.Dispose();underlay.Dispose();branding.Dispose();
        }
        // 产品演示与花境主程序有不同入口。没有命令行文件路径输入，没有读取偏好或用户资源的步骤。
        [STAThread] static int Main(string[] args) {
            try {
                bool video=Array.IndexOf(args,"--video")>=0;
                bool loop=Array.IndexOf(args,"--loop")>=0;
                bool home=Array.IndexOf(args,"--gallery")>=0;
                if((video||loop||home)&&!Console.IsOutputRedirected)throw new Exception("Pipe raw frames to the encoder.");
                using(var demo=new Showcase(!loop)){
                    if(video||loop||home){
                        int fps=loop?15:home?12:30;
                        using(var stream=Console.OpenStandardOutput()){
                            for(int i=0;i<fps*(loop?Period:home?Intro:Length);i++)
                                demo.WriteFrame(stream,(double)i/fps+(loop?Intro:0),home);
                        }
                    }else{
                        int i=0;
                        string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"demo-stills");
                        Directory.CreateDirectory(dir);
                        foreach(double t in new double[]{0,1.6,2.95,4.3,5.5,6.9,8,10.7,14.1,19.7,23.9,25.45,26.95,28.14,30.36,33.0}){
                            using(var small=new Bitmap(960,540,PixelFormat.Format32bppRgb)){
                                using(var g=Graphics.FromImage(small)){
                                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                                    g.DrawImage(demo.Render(t),new Rectangle(0,0,960,540));
                                }
                                small.Save(Path.Combine(dir,"sample-"+i+++".png"),ImageFormat.Png);
                            }
                        }
                        Console.WriteLine("Rendered "+i+" local scenes with "+demo.devices[0].AdapterName);
                    }
                }
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
