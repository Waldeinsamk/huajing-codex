// 只绘制本程序生成的固定样例和花境内置壁纸。比较每次绘制到 DwmFlush 返回的时间。
// 这些时间是测试窗口的本地帧间隔，不等于 Codex 的实际帧率。不会读取桌面像素或发送输入。
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Huajing {
    // CompileCheck.ps1 的测试替身仅把本进程创建的一个窗口识别为宿主。
    internal static class LayerCheck {
        internal static IntPtr Host;
        internal static bool OtherDesktop {get{return false;}}
        internal static int Clipped(out int v){v=0;return 0;}
    }
    internal static class FrameCheck {
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint rop);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        static int uploads;
        static Bitmap paper;
        // 两种叠加必须使用同一位图。克隆仅发生在首次提交，排除启动与解码时间。
        static Bitmap MakeLayer(int w,int h) {
            var scaled=Overlay.TextureSize(paper.Width,paper.Height,true);
            if((w!=paper.Width||h!=paper.Height)&&(w!=scaled.Width||h!=scaled.Height))throw new Exception("Unstable size");
            uploads++;
            if(w==paper.Width&&h==paper.Height)return (Bitmap)paper.Clone();
            var smaller=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(smaller))g.DrawImage(paper,new Rectangle(0,0,w,h));
            return smaller;
        }

        // 全部文字在测试内生成。每一帧从内存画布向本程序自己的窗口写入移动后的行。
        static Bitmap Scene(int w,int h) {
            var page=new Bitmap(w,h+800,PixelFormat.Format32bppRgb);
            using(var g=Graphics.FromImage(page))
            using(var font=new Font("SimSun",14))
            using(var number=new Font("Times New Roman",15))
            using(var text=new SolidBrush(Color.FromArgb(228,236,245)))
            using(var panel=new SolidBrush(Color.FromArgb(32,43,57))) {
                g.Clear(Color.FromArgb(18,26,36));
                for(int i=0;i*118<h+800;i++){
                    int y=i*118;
                    g.FillRectangle(panel,50,y+6,w-100,98);
                    g.DrawString((i+1).ToString("D3"),number,Brushes.Aquamarine,68,y+23);
                    g.DrawString("花境 · 独立滚动测试     仅显示本地样例，完成后会自行关闭。",font,text,126,y+22);
                    g.DrawString("山谷上空飘过浅绿色的极光，湖面映出星辰。",font,text,126,y+58);
                }
            }
            return page;
        }
        // 分三种情况交错测量。排除切换壁纸和预热帧，失去焦点时中止，避免统计后台数据。
        static void Sample(Form host,IntPtr srcdc,Graphics dst,FlipSample flip,int mode,List<double> times,int frames) {
            using(var overlay=new Overlay()){
                overlay.PreferGpu=mode==2;
                uploads=0;
                if(mode!=0)overlay.Tick(true,1,MakeLayer);
                if(mode==2&&!overlay.UsesGpu)throw new Exception("GPU fallback: "+overlay.GraphicsError.ToString("X8"));
                if(mode!=0&&!overlay.Visible)throw new Exception("Layer unavailable: "+overlay.Status);
                long prev=0,nextTick=0;
                var age=Stopwatch.StartNew();
                int w=host.ClientSize.Width,h=host.ClientSize.Height;
                for(int i=-12;i<frames;i++) {
                    Application.DoEvents();
                    if(GetForegroundWindow()!=LayerCheck.Host||host.IsDisposed)throw new Exception("Sample lost focus during mode "+mode+" frame "+i);
                    if(mode!=0 && age.ElapsedMilliseconds>=nextTick) {
                        overlay.Tick(true,1,MakeLayer);nextTick=age.ElapsedMilliseconds+90;
                        if(!overlay.Visible)throw new Exception("Layer not visible");
                    }
                    int y=(i+12)*9%790;
                    if(flip!=null)flip.Scroll(y);
                    else {
                        IntPtr dc=dst.GetHdc();
                        try {
                            if(!BitBlt(dc,0,0,w,h,srcdc,0,y,0x00cc0020))throw new Exception("Failed to draw own bitmap");
                            GdiFlush();
                        } finally {dst.ReleaseHdc(dc);}
                        Marshal.ThrowExceptionForHR(DwmFlush());
                    }
                    long t=Stopwatch.GetTimestamp();
                    if(i>=0)times.Add((t-prev)*1000.0/Stopwatch.Frequency);
                    prev=t;
                }
                if(uploads!=(mode==0?0:1))throw new Exception("Extra image uploads");
            }
        }
        static double P(List<double> xs,double p){return xs[(int)Math.Ceiling(xs.Count*p)-1];}
        // 同一台机器、同一个显示器和窗口，分别跑三次，输出中位数与尾部间隔。
        [STAThread] static int Main(string[] args) {
            try {
                var work=Screen.PrimaryScreen.WorkingArea;
                int w=Math.Min(1824,work.Width-128),h=Math.Min(984,work.Height-128);
                if(w<480||h<350)return 2;
                using(var art=new Art(12,""))
                using(paper=Clarity.Render(art,w,h,100,0,0,false,true,2,true))
                using(var host=new Form{Text="花境 · 帧间隔对照",StartPosition=FormStartPosition.CenterScreen,
                    FormBorderStyle=FormBorderStyle.None,AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(w,h),BackColor=Color.FromArgb(18,26,36)})
                using(var page=Scene(w,h)) {
                    host.Show();host.Activate();LayerCheck.Host=host.Handle;
                    Console.WriteLine("Synthetic frame test ready.");
                    // 等首次窗口激活完成后才统计，不强行抢回用户切换掉的焦点。
                    Stopwatch focus=Stopwatch.StartNew();
                    do {Application.DoEvents();System.Threading.Thread.Sleep(10);}
                    while((focus.ElapsedMilliseconds<220||GetForegroundWindow()!=LayerCheck.Host)&&focus.ElapsedMilliseconds<60000);
                    if(GetForegroundWindow()!=LayerCheck.Host)throw new Exception("Own test form was not foregrounded.");
                    var samples=new[]{new List<double>(),new List<double>(),new List<double>()};
                    // 在测量前完成全部位图转换，明确使用可读的内存 DC，避免 GetHdc 的临时表面影响数据。
                    IntPtr src=CreateCompatibleDC(IntPtr.Zero),bits=page.GetHbitmap(),old=SelectObject(src,bits);
                    try {
                        if(old==IntPtr.Zero||old==new IntPtr(-1))throw new Exception("Test bitmap unavailable");
                        using(var dst=host.CreateGraphics())
                        using(var flip=Array.IndexOf(args,"--flip")>=0?new FlipSample(host.Handle,w,h,page):null) {
                            Console.WriteLine(flip==null?"GDI + DwmFlush":"D3D11 + DXGI flip-discard");
                            foreach(int mode in new[]{0,1,2,1,2,0,2,0,1})Sample(host,src,dst,flip,mode,samples[mode],90);
                        }
                    } finally {
                        if(old!=IntPtr.Zero&&old!=new IntPtr(-1))SelectObject(src,old);
                        DeleteDC(src);DeleteObject(bits);
                    }
                    host.Close();
                    Console.WriteLine("Synthetic window {0}x{1}, 3 passes, 90 measured frames each.",w,h);
                    int k=0;
                    foreach(var series in samples){
                        series.Sort();
                        Console.WriteLine("{0}: count={1} P50={2:F3} P95={3:F3} P99={4:F3} max={5:F3} ms",new[]{"plain","legacy","gpu"}[k++],series.Count,P(series,.5),P(series,.95),P(series,.99),P(series,1));
                    }
                }
                return 0;
            } catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
        }
    }
}
