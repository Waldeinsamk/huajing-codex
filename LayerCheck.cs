// 只在独立测试进程内运行。不发送输入、不获取截图、不查询任何外部程序的身份。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Huajing
{
    internal static class LayerCheck
    {
        internal static IntPtr Host;
        // 测试副本在此标志生效时模拟系统返回的 DWM_CLOAKED_SHELL。
        internal static bool OtherDesktop;
        internal static int Clipped(out int flag) { flag=2; return 0; }
        private static int renders;
        private const uint Required = 0x00080000 | 0x20 | 0x80 | 0x08000000;

        // 只操作测试宿主及其独立的邻窗，核验叠加层的几何、可见性和前后关系。
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect rect);
        [DllImport("user32.dll")] private static extern uint GetWindowLongW(IntPtr h, int index);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);

        // 从内存提供带透明度的色块，让像素上载走正式代码。
        private static Bitmap Render(int width, int height)
        {
            renders++;
            Bitmap image = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(image))
                g.Clear(Color.FromArgb(80, 15, 137, 148));
            return image;
        }

        // 只让自己的消息队列完成布局和显示，避免注入任何输入。
        private static void Pump(int milliseconds)
        {
            Stopwatch timer = Stopwatch.StartNew();
            do { Application.DoEvents(); Thread.Sleep(5); } while (timer.ElapsedMilliseconds < milliseconds);
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        // 以两个本程序句柄为端点检查窗口顺序，跳过中间窗口，不读取其标题或内容。
        private static bool Above(IntPtr upper, IntPtr lower)
        {
            IntPtr h = lower;
            for (int n=0; n<256 && h!=IntPtr.Zero; n++)
            {
                h = GetWindow(h, 3);
                if (h == upper) return true;
            }
            return false;
        }

        // 前台判定只比较句柄。邻窗位于前台时，必须保持在壁纸和宿主之上。
        private static void Verify(Form form, Overlay overlay, int expectedRenders, Form front = null)
        {
            Pump(35);
            IntPtr layer = overlay.TestLayer;
            Require(GetForegroundWindow() == (front==null ? Host : front.Handle), "Overlay changed foreground.");
            Require(layer != IntPtr.Zero && overlay.Visible && IsWindowVisible(layer), "Layer not visible: " + overlay.Status);
            Require(Above(layer,Host), "Layer is below its host.");
            if (front!=null) Require(Above(front.Handle,layer), "Layer covers the foreground sibling.");
            uint style = GetWindowLongW(layer, -20);
            Require((style & Required) == Required && (style & 8) == 0, "Extended style " + style.ToString("X8"));
            Require((GetWindowLongW(layer, -16) & 0x08000000) != 0, "Layer input not disabled.");
            Rect r;
            Require(GetWindowRect(layer, out r), "Layer bounds not available.");
            Rectangle bounds = form.RectangleToScreen(form.ClientRectangle);
            // 每个测试窗口的四条边都须与壁纸 HWND 一致，中心和左右两侧均可点穿。
            Require(bounds==Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),"Whole window mismatch");
            Point p=new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
            if(front==null) {
                Require(WindowFromPoint(new Point(bounds.Left+5,p.Y))==Host,"Left click-through");
                Require(WindowFromPoint(new Point(bounds.Right-5,p.Y))==Host,"Right click-through");
            }
            IntPtr expected = front!=null && front.Bounds.Contains(p) ? front.Handle : Host;
            Require(WindowFromPoint(p) == expected, "Center hit test failed.");
            // 部分遮挡时分别检查露在外面的壁纸区域和被邻窗遮住的区域。
            if (front!=null)
            {
                Point exposed = new Point(bounds.Left+32,p.Y);
                if (!front.Bounds.Contains(exposed)) Require(WindowFromPoint(exposed)==Host,"Exposed part did not pass input.");
                Point sibling = new Point(front.Left+32,front.Top+front.Height/2);
                Require(WindowFromPoint(sibling)==front.Handle,"Sibling did not receive its own hit.");
            }
            Require(renders == expectedRenders, "Unexpected render count " + renders);
        }

        // 只让测试窗体获得焦点，若系统尚在恢复窗口，给消息队列留出短暂处理时间。
        private static void FocusOwn(Form form)
        {
            if (!form.Visible) form.Show();
            form.Activate();
            Stopwatch timer=Stopwatch.StartNew();
            do { Pump(30); } while (GetForegroundWindow()!=form.Handle && timer.ElapsedMilliseconds<600);
            Require(GetForegroundWindow()==form.Handle,"Own test window did not receive focus.");
        }

        // 允许后台宿主查找按低频轮询执行。恢复后仍由 Verify 严格核对实际层级与位置。
        private static void WaitVisible(Overlay overlay, int revision)
        {
            Stopwatch timer=Stopwatch.StartNew();
            do {
                overlay.Tick(true,revision,Render);
                if (overlay.Visible) return;
                Pump(65);
            } while (timer.ElapsedMilliseconds<2600);
            Require(false, "Timed out finding own host: "+overlay.Status);
        }

        // 两扇无所有权关系的临时窗体模拟并排与重叠。它们没有向其他进程发送输入。
        private static int Run(bool accelerated)
        {
            using (Form form = new Form())
            using (Form peer = new Form())
            using (Overlay overlay = new Overlay())
            {
                overlay.PreferGpu=accelerated;
                form.Text = "花境 · 显示测试";
                Rectangle work=Screen.PrimaryScreen.WorkingArea;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(work.Left+Math.Max(0,(work.Width-750)/2),work.Top+Math.Max(0,(work.Height-240)/2));
                form.AutoScaleMode = AutoScaleMode.None;
                form.FormBorderStyle = FormBorderStyle.None;
                form.ClientSize = new Size(360, 210);
                form.BackColor = Color.FromArgb(231, 241, 236);
                form.Paint += delegate(object sender, PaintEventArgs args)
                {
                    TextRenderer.DrawText(args.Graphics, "花境 · 正在测试壁纸显示", form.Font,
                        form.ClientRectangle, Color.DarkSlateGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };
                // 第二扇测试窗始终为普通非置顶窗口，模拟单独运行的浏览器。
                peer.Text="花境 · 邻窗测试";
                peer.StartPosition=FormStartPosition.Manual;
                peer.AutoScaleMode=AutoScaleMode.None;
                peer.FormBorderStyle=FormBorderStyle.None;
                peer.BackColor=Color.FromArgb(230,237,250);
                peer.Paint += delegate(object sender, PaintEventArgs args)
                {
                    TextRenderer.DrawText(args.Graphics,"花境 · 正在测试分屏",peer.Font,
                        peer.ClientRectangle,Color.MidnightBlue,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                };
                Host = form.Handle;
                form.Show();
                form.Activate();
                // 调试启动有时不会获得焦点。等待用户或测试工具只激活本测试窗口。
                Stopwatch waiting = Stopwatch.StartNew();
                while (GetForegroundWindow() != Host && waiting.ElapsedMilliseconds < 30000) Pump(60);
                Pump(240);
                if (GetForegroundWindow() != Host)
                {
                    Console.Error.WriteLine("INCONCLUSIVE: Windows did not foreground the disposable form.");
                    return 2;
                }
                // 首次 Tick 前邻窗就已位于前台，避免测试仅覆盖“记住上一次活动宿主”的情形。
                Rectangle split = new Rectangle(form.Right+12,form.Top,form.Width,form.Height);
                peer.Bounds=split;
                FocusOwn(peer);
                Require(GetWindow(peer.Handle,4)==IntPtr.Zero && GetWindow(Host,4)==IntPtr.Zero,"Forms must be independent.");
                WaitVisible(overlay,1);
                if(accelerated)Require(overlay.UsesGpu,"DirectComposition fallback 0x"+overlay.GraphicsError.ToString("X8"));
                Console.WriteLine("Active renderer: "+(overlay.UsesGpu?"DirectComposition":"compatibility"));
                Verify(form,overlay,1,peer);
                Console.WriteLine("PASS cold start with sibling foreground, layer below sibling");

                // 先让宿主获得再失去焦点，确认壁纸常驻，且不会盖在部分或完全遮挡的邻窗上。
                FocusOwn(form);
                overlay.Tick(true,1,Render);
                Verify(form,overlay,1);
                FocusOwn(peer);
                overlay.Tick(true,1,Render);
                Verify(form,overlay,1,peer);
                peer.Location=new Point(form.Left+form.Width/3,form.Top);
                Pump(30);
                overlay.Tick(true,1,Render);
                Verify(form,overlay,1,peer);
                peer.Bounds=form.Bounds;
                Pump(30);
                overlay.Tick(true,1,Render);
                Verify(form,overlay,1,peer);
                peer.Bounds=split;
                FocusOwn(form);
                overlay.Tick(true,1,Render);
                Verify(form,overlay,1);
                peer.Hide();
                Console.WriteLine("PASS split focus loss, partial/full overlap and focus return");

                // 继续执行原有的移动、缩放、暂停、恢复与版本更新测试。
                overlay.Tick(true, 1, Render);
                Verify(form, overlay, 1);
                Console.WriteLine("PASS layer upload, visibility, styles, Z order, focus and center hit test");

                // 平移和恢复均复用缓存，改变尺寸与修订号才重绘。
                form.Location = new Point(form.Left + 12, form.Top + 8);
                Pump(35);
                overlay.Tick(true, 1, Render);
                Verify(form, overlay, 1);
                form.ClientSize = new Size(396, 228);
                Pump(35);
                overlay.Tick(true, 1, Render);
                Require(!overlay.Visible && renders == 1, "Resize debounce failed.");
                overlay.Tick(true, 1, Render);
                Verify(form, overlay, 2);
                IntPtr layer = overlay.TestLayer;
                overlay.Tick(false, 1, Render);
                Require(!overlay.Visible && !IsWindowVisible(layer), "Pause failed.");
                overlay.Tick(true, 1, Render);
                Verify(form, overlay, 2);
                overlay.Tick(true, 2, Render);
                Verify(form, overlay, 3);
                Console.WriteLine("PASS move, resize debounce, pause, resume, cache and revision");

                // 邻窗保持可交互。最小化时撤去图层，恢复后使用已有像素。
                peer.Location=new Point(form.Right+12,form.Top);
                FocusOwn(peer);
                form.WindowState=FormWindowState.Minimized;
                Pump(80);
                Require(form.WindowState==FormWindowState.Minimized,"Host failed to minimize.");
                overlay.Tick(true,2,Render);
                Require(!overlay.Visible && !IsWindowVisible(layer),"Minimized host left layer visible.");
                form.WindowState=FormWindowState.Normal;
                Pump(120);
                FocusOwn(peer);
                WaitVisible(overlay,2);
                Verify(form,overlay,3,peer);
                Console.WriteLine("PASS minimize and background restore");

                // 只模拟属于另一个虚拟桌面的状态，系统当前桌面与其他应用不会被移动。
                OtherDesktop=true;
                overlay.Tick(true,2,Render);
                Require(!overlay.Visible && !IsWindowVisible(layer),"Cloaked host left layer visible.");
                OtherDesktop=false;
                WaitVisible(overlay,2);
                Verify(form,overlay,3,peer);
                Console.WriteLine("PASS simulated desktop cloak and recovery");

                // 仅隐藏和关闭测试宿主，不影响其他窗口。关闭后不得继续绘制或复用失效句柄。
                form.Hide();
                Pump(30);
                overlay.Tick(true, 2, Render);
                Require(!overlay.Visible && !IsWindowVisible(layer), "Hidden host left layer visible.");
                FocusOwn(form);
                WaitVisible(overlay,2);
                Verify(form,overlay,3);
                // 跨越高分辨率阈值后检查纹理与实际窗口是否仍匹配。移动与连续滚动不得触发额外上传。
                for(int i=0;i<120;i++)overlay.Tick(true,2,Render);
                Verify(form,overlay,3);
                if(work.Width>=1740 && work.Height>=940) {
                    form.Bounds=new Rectangle(work.Left+12,work.Top+12,1700,900);
                    WaitVisible(overlay,3);
                    Verify(form,overlay,4);
                    Require(overlay.UsesGpu==accelerated,"Unexpected renderer change");
                }
                int count=renders;
                overlay.PreferGpu=!accelerated;
                WaitVisible(overlay,4);
                Verify(form,overlay,count+1);
                overlay.PreferGpu=accelerated;
                WaitVisible(overlay,5);
                Verify(form,overlay,count+2);
                // 反复在两个设备和静态模式间切换。动画帧只更新参数，不触发底图重绘。
                if(accelerated) {
                    var profile=new MotionProfile{Enabled=true,Fast=true,Picture=12,Style=1,Amount=76,Dark=true,Rate=24,Aspect=1.777};
                    overlay.ConfigureMotion(profile);
                    WaitVisible(overlay,6);
                    Verify(form,overlay,count+3);
                    Require(overlay.MotionLive&&overlay.Preferred,"Motion missing on high performance device");
                    Console.WriteLine("Dynamic device "+overlay.AdapterName);
                    for(int i=0;i<8;i++) {Pump(45);overlay.Tick(true,6,Render);overlay.Animate();}
                    Require(overlay.Presented>=5&&renders==count+3,"Motion uploaded extra images or stopped");
                    profile.Style=2;profile.Rate=15;profile.Amount=43;
                    overlay.ConfigureMotion(profile);overlay.Tick(true,6,Render);overlay.Animate();
                    Verify(form,overlay,count+3);
                    OtherDesktop=true;overlay.Tick(true,6,Render);
                    Require(!overlay.MotionLive&&overlay.Animate()==0,"Motion on hidden desktop");
                    OtherDesktop=false;WaitVisible(overlay,6);Verify(form,overlay,count+3);
                    form.WindowState=FormWindowState.Minimized;Pump(160);overlay.Tick(true,6,Render);
                    Require(!overlay.MotionLive&&overlay.Animate()==0,"Motion while minimized");
                    form.WindowState=FormWindowState.Normal;Pump(120);FocusOwn(form);
                    WaitVisible(overlay,6);Verify(form,overlay,count+3);
                    profile.Fast=false;
                    overlay.ConfigureMotion(profile);WaitVisible(overlay,6);Verify(form,overlay,count+4);
                    Require(overlay.MotionLive&&!overlay.Preferred,"Default adapter toggle failed");
                    Console.WriteLine("Default device "+overlay.AdapterName);
                    overlay.Tick(false,6,Render);
                    Require(!overlay.MotionLive&&overlay.Animate()==0&&!overlay.UsesGpu,"Motion did not release on pause");
                    WaitVisible(overlay,6);Verify(form,overlay,count+5);
                    form.ClientSize=new Size(460,350);WaitVisible(overlay,6);Verify(form,overlay,count+6);
                    Require(overlay.MotionLive,"Animation lost after resize");
                    profile.Enabled=false;
                    overlay.ConfigureMotion(profile);WaitVisible(overlay,6);Verify(form,overlay,count+7);
                    Require(!overlay.MotionLive&&overlay.UsesGpu&&overlay.Animate()==0,"Return to performance failed");
                    Console.WriteLine("PASS motion, mode switch, no extra uploads, minimize, pause, resize, restore and click-through");
                }
                layer=overlay.TestLayer;
                Console.WriteLine("PASS full width, switch renderer, resize, all click-through, 120 stable ticks");
                FocusOwn(peer);
                form.Close();
                Pump(35);
                Require(!IsWindow(Host),"Test host did not close.");
                overlay.Tick(true,2,Render);
                Require(!overlay.Visible && !IsWindowVisible(layer),"Closed host left layer visible.");
                overlay.Dispose();
                Require(!IsWindow(layer), "Layer was not destroyed.");
                Console.WriteLine("PASS host hide, close and disposal");
                return 0;
            }
        }

        // 独立超时保护只作用于本次测试进程。
        [STAThread]
        public static int Main(string[] args)
        {
            Thread guard = new Thread(new ThreadStart(delegate
            {
                Thread.Sleep(45000);
                Console.Error.WriteLine("FAIL test timeout");
                Environment.Exit(124);
            }));
            guard.IsBackground = true;
            guard.Start();
            try { return Run(Array.IndexOf(args,"--gpu")>=0); }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL " + error.Message);
                return 1;
            }
        }
    }
}
