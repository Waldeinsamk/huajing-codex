// 跨进程回归检查。主进程只绘制花境图层，子进程只操作自己创建的测试窗口。
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Huajing
{
    // 匹配 CompileCheck.ps1 生成的隔离代码，禁止访问真实客户端。
    internal static class LayerCheck
    {
        internal static IntPtr Host;
        internal static bool OtherDesktop { get { return false; } }
        internal static int Clipped(out int value) { value=2; return 0; }
    }

    internal static class CrossCheck
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern uint GetWindowLongW(IntPtr h,int index);
        // 核对另一个进程的测试窗体仍能接收鼠标。只查询内置测试位置，不发送点击。
        [StructLayout(LayoutKind.Sequential)] struct Bounds {public int x,y,r,b;}
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds bounds);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
        static readonly ConcurrentQueue<string> lines=new ConcurrentQueue<string>();
        static IntPtr peer, helper;

        // 轮询时两个进程都处理本线程的窗口消息，防止焦点转换被同步等待锁住。
        static void Pump(int ms)
        {
            Stopwatch s=Stopwatch.StartNew();
            do { Application.DoEvents(); Thread.Sleep(6); } while(s.ElapsedMilliseconds<ms);
        }
        static void Must(bool value,string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        // 独立窗体与附属小窗均由子进程创建，无截图、输入模拟或外部窗口控制。
        static Form Window(string title,Rectangle bounds,Color color)
        {
            Form form=new Form { Text=title, StartPosition=FormStartPosition.Manual,
                AutoScaleMode=AutoScaleMode.None, FormBorderStyle=FormBorderStyle.None,
                Bounds=bounds, BackColor=color };
            form.Paint+=delegate(object sender,PaintEventArgs args) {
                TextRenderer.DrawText(args.Graphics,title,form.Font,form.ClientRectangle,
                    Color.MidnightBlue,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            };
            return form;
        }

        // 子进程仅从父进程管道接收固定测试步骤。管道关闭时退出，不留下测试窗口。
        static int Child(bool withHelper)
        {
            if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
            Thread input=new Thread(new ThreadStart(delegate {
                string command;
                while ((command=Console.ReadLine())!=null) lines.Enqueue(command);
                lines.Enqueue("stop");
            }));
            input.IsBackground=true; input.Start();
            Rectangle area=Screen.PrimaryScreen.WorkingArea;
            Rectangle left=new Rectangle(area.X+Math.Max(0,(area.Width-708)/2),area.Y+Math.Max(0,(area.Height-240)/2),348,212);
            Rectangle right=new Rectangle(left.Right+12,left.Y,left.Width,left.Height);
            using (Form a=Window("花境 · 跨进程宿主测试",left,Color.Honeydew))
            using (Form b=Window("花境 · 跨进程邻窗测试",right,Color.AliceBlue))
            using (Form c=Window("附属窗",new Rectangle(left.X+8,left.Y+8,86,36),Color.Cornsilk))
            {
                // 初次未获前台时最多等待 30 秒，不强制抢夺其他应用的焦点。
                a.Show(); a.Activate();
                Stopwatch wait=Stopwatch.StartNew();
                while(GetForegroundWindow()!=a.Handle && wait.ElapsedMilliseconds<30000) {
                    string abort;
                    if (lines.TryDequeue(out abort) && abort=="stop") return 0;
                    Pump(20);
                }
                if(GetForegroundWindow()!=a.Handle) { Console.WriteLine("NOFOCUS"); return 2; }
                b.Show(); b.Activate(); Pump(120);
                Console.WriteLine("{0} {1} {2}",a.Handle.ToInt64(),b.Handle.ToInt64(),c.Handle.ToInt64());
                wait.Restart();
                while(wait.ElapsedMilliseconds<12000) {
                    Pump(8);
                    string cmd;
                    if (!lines.TryDequeue(out cmd)) continue;
                    if (cmd=="stop") return 0;
                    IntPtr active=GetForegroundWindow();
                    if(active!=a.Handle && active!=b.Handle && active!=c.Handle) {
                        Console.WriteLine("NOFOCUS"); return 2;
                    }
                    // 所有 Activate 调用均针对本子进程自己的可见窗体。
                    if (cmd=="owned" && withHelper) { c.Show(a); a.Activate(); }
                    else if(cmd=="host") a.Activate();
                    else if(cmd=="split") { b.Bounds=right; b.Activate(); }
                    else if(cmd=="overlap") { b.Left=left.Left+132; b.Activate(); }
                    else return 3;
                    Pump(85);
                    Console.WriteLine(cmd);
                }
                return 4;
            }
        }

        // 仅比较本次测试句柄的相对层级。跳过不可见系统辅助窗，不提取任何标题或内容。
        static bool Above(IntPtr upper,IntPtr lower)
        {
            for(int i=0;i<256 && lower!=IntPtr.Zero;i++) {
                lower=GetWindow(lower,3);
                if (lower==upper) return true;
            }
            return false;
        }
        static Bitmap Render(int width,int height)
        {
            Bitmap result=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
            using(Graphics g=Graphics.FromImage(result)) g.Clear(Color.FromArgb(100,32,133,122));
            return result;
        }

        // 仅在子进程回传窗口标识并核实所属进程后，才允许创建壁纸图层。
        static IntPtr VerifyOwner(string raw,int child)
        {
            IntPtr h=new IntPtr(long.Parse(raw)); uint id;
            Must(h!=IntPtr.Zero && GetWindowThreadProcessId(h,out id)!=0 && id==child,"Child HWND mismatch");
            return h;
        }
        static string WaitLine(Process child,int timeout)
        {
            Stopwatch s=Stopwatch.StartNew();
            while(s.ElapsedMilliseconds<timeout) {
                string line;
                if (lines.TryDequeue(out line)) return line;
                if(child.HasExited) break;
                Pump(8);
            }
            throw new InvalidOperationException("Child unavailable or timed out");
        }

        // 每次焦点移动后连续确认三次。宿主在前时检查壁纸在其上方，邻窗在前时还需处于邻窗下方。
        static void Step(Process child,Overlay overlay,string cmd,bool hostActive,bool owned)
        {
            if (cmd!="start") {
                child.StandardInput.WriteLine(cmd);
                string reply=WaitLine(child,1800);
                Must(reply==cmd,"No focus or unexpected child response: "+reply);
            }
            IntPtr expected=hostActive?LayerCheck.Host:peer;
            Must(GetForegroundWindow()==expected,cmd+" did not activate its own window");
            for(int i=0;i<3;i++) {
                overlay.Tick(true,1,Render);
                if(overlay.MotionLive)overlay.Animate();
                Pump(72);
                IntPtr layer=overlay.TestLayer;
                Must(GetForegroundWindow()==expected,cmd+" foreground changed");
                Must(overlay.Visible && layer!=IntPtr.Zero && IsWindowVisible(layer),cmd+" layer hidden: "+overlay.Status);
                Must(Above(layer,LayerCheck.Host),cmd+" layer below host");
                Must((GetWindowLongW(layer,-20)&0x08080020)==0x08080020,cmd+" missing layer styles");
                if(overlay.PreferGpu)Must(overlay.UsesGpu,cmd+" DirectComposition fallback: "+overlay.GraphicsError.ToString("X8"));
                Bounds box;
                if(!owned && hostActive && GetWindowRect(LayerCheck.Host,out box))
                    Must(WindowFromPoint(new Point(box.x+20,box.y+20))==LayerCheck.Host,cmd+" overlay intercepted other process input");
                if(!hostActive) Must(Above(peer,layer),cmd+" layer above peer");
                if(owned) Must(IsWindowVisible(helper) && Above(helper,LayerCheck.Host),cmd+" helper misplaced");
            }
            Console.WriteLine("PASS "+cmd+" hostActive="+hostActive+" helper="+owned);
        }

        // 同一可执行文件有控制器、普通双窗和带附属窗双窗三种运行模式。
        static int Controller(bool withHelper,bool accelerated,bool animate)
        {
            var start=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,withHelper?"--pair-owned":"--pair");
            start.UseShellExecute=false; start.CreateNoWindow=true;
            start.RedirectStandardInput=true; start.RedirectStandardOutput=true;
            using(Process child=Process.Start(start))
            using(Overlay overlay=new Overlay()) {
                overlay.PreferGpu=accelerated;
                // 显卡动态同样使用测试子进程，无需读取任何真实应用。
                if(animate)overlay.ConfigureMotion(new MotionProfile{Enabled=true,Fast=true,Picture=12,
                    Style=1,Amount=76,Rate=24,Aspect=1.777,Dark=true});
                child.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                    if(e.Data!=null) lines.Enqueue(e.Data);
                };
                child.BeginOutputReadLine();
                try {
                    string line=WaitLine(child,33000);
                    if (line=="NOFOCUS") { Console.Error.WriteLine("INCONCLUSIVE: no initial foreground"); return 2; }
                    string[] ids=line.Split(' ');
                    Must(ids.Length==3,"Invalid child reply");
                    LayerCheck.Host=VerifyOwner(ids[0],child.Id);
                    peer=VerifyOwner(ids[1],child.Id);
                    helper=VerifyOwner(ids[2],child.Id);
                    Step(child,overlay,"start",false,false);
                    if(animate)Must(overlay.MotionLive&&overlay.Preferred,"Dynamic composition missing");
                    Step(child,overlay,"host",true,false);
                    Step(child,overlay,"split",false,false);
                    Step(child,overlay,"host",true,false);
                    Step(child,overlay,"overlap",false,false);
                    Step(child,overlay,"host",true,false);
                    if(withHelper) {
                        Step(child,overlay,"owned",true,true);
                        Step(child,overlay,"split",false,true);
                        Step(child,overlay,"host",true,true);
                    }
                    return 0;
                } finally {
                    // 先释放图层，再让子进程关闭自己的窗体；不强制终止任何进程。
                    overlay.Dispose();
                    if(!child.HasExited) {
                        try { child.StandardInput.WriteLine("stop"); child.StandardInput.Close(); }
                        catch(System.IO.IOException) { }
                    }
                    Stopwatch done=Stopwatch.StartNew();
                    while(!child.HasExited && done.ElapsedMilliseconds<1500) Pump(10);
                }
            }
        }

        // 默认跑完整用例，--basic 仅跑两个独立主窗，不展示附属窗。
        [STAThread]
        static int Main(string[] args)
        {
            try {
                if (args.Length==1 && args[0]=="--pair") return Child(false);
                if (args.Length==1 && args[0]=="--pair-owned") return Child(true);
            bool animate=Array.IndexOf(args,"--motion")>=0;
            return Controller(Array.IndexOf(args,"--basic")<0,animate||Array.IndexOf(args,"--gpu")>=0,animate);
            } catch(Exception e) { Console.Error.WriteLine("FAIL "+e.Message); return 1; }
        }
    }
}
