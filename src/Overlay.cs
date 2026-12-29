// 花境：只绘制自己的壁纸窗口。所有入口都在创建本对象的 WPF 调度线程调用。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Huajing
{
    internal sealed class Overlay : IDisposable
    {
        // 只接受商店版桌面主程序。固定发布者和目录层级，排除 resources 中的同名 CLI。
        private static readonly Regex DesktopPath = new Regex(
            @"\AC:\\Program Files\\WindowsApps\\OpenAI\.Codex_[0-9]+(?:\.[0-9]+){3}_(?:x64|arm64|x86|neutral)__2p2nqsd0c76g0\\app\\(?:ChatGPT|Codex)\.exe\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsCodexPath(string path)
        {
            if (String.IsNullOrEmpty(path)) return false;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
            return DesktopPath.IsMatch(path);
        }

        // 保存跟随的主窗口及其进程编号。切到浏览器后继续使用同一图层和像素。
        private IntPtr layer, tracked, lastForeground;
        private uint trackedPid;
        private int lastScan, lastIdentityCheck;
        private bool scanned;
        private bool disposed, hasPixels;
        private int imageWidth, imageHeight, imageRevision;
        private int pendingWidth, pendingHeight;
        private WallpaperSurface surface;
        private bool preferGpu;
        private int lastDeviceCheck;
        internal bool UsesGpu {get{return surface!=null;}}
        // 动态模式与静态模式共用同一个穿透窗口。停止时不轮询 GPU，不创建后台渲染线程。
        private MotionProfile motion;
        private long lastMotion,nextMotion;
        private double seconds;
        internal int AdapterError {get;private set;}
        internal int MotionError {get;private set;}
        internal bool MotionLive {get{return Visible&&surface!=null&&surface.Moving;}}
        internal int Presented {get{return surface==null?0:surface.Presented;}}
        internal int Dropped {get{return surface==null?0:surface.Dropped;}}
        internal string AdapterName {get{return surface==null?"":surface.AdapterName;}}
        internal string ShortName {get{return surface==null?"":surface.ShortName;}}
        internal string AdapterLuid {get{return surface==null?"":surface.AdapterLuid;}}
        internal bool Preferred {get{return surface!=null&&surface.Preferred;}}
        internal void ConfigureMotion(MotionProfile value) {
            if(motion.Enabled!=value.Enabled||(value.Enabled&&motion.Fast!=value.Fast)){
                ReleaseLayer();
                GraphicsError=AdapterError=MotionError=0;
                seconds=0;
            }
            if(motion.Rate!=value.Rate)nextMotion=0;
            motion=value;
        }
        internal int GraphicsError {get;private set;}
        // 兼容绘制与显卡表面的窗口属性不同，切换时重建花境自己的窗口，不改动目标应用。
        internal bool PreferGpu {
            get{return preferGpu;}
            set {
                if(value==preferGpu)return;
                ReleaseLayer();preferGpu=value;GraphicsError=0;
            }
        }
        private long retryAfter;
        public string Status { get; private set; }
        public bool Visible { get; private set; }
        // 分层窗口已经在内容下方画了背景，旧模式只跟随普通启动的其余 Codex 窗口。
        public static uint ExcludePid { get; set; }
        // 在视口原生尺寸和约 1600x900 的纹理预算中取较小值，保留纵横比。
        // 兼容模式仍按物理宽高直接上传，任一模式都不裁去窗口中央和右侧。
        internal static Size TextureSize(int width,int height,bool gpu,bool dynamicPaper=false) {
            if(width<1||height<1)throw new ArgumentOutOfRangeException("width");
            // 动态帧在混合显卡上可能需要跨设备传送，限制每帧像素数，静态保留 2.7 的预算。
            double area=dynamicPaper?921600.0:1440000.0,edge=dynamicPaper?1600.0:1920.0;
            double scale=gpu?Math.Min(1,Math.Min(edge/Math.Max(width,height),Math.Sqrt(area/width/height))):1;
            return new Size(Math.Max(1,(int)Math.Round(width*scale)),Math.Max(1,(int)Math.Round(height*scale)));
        }
        // 复用已有限权路径检查，避免每次经过浏览器窗口都枚举该进程的模块。
        internal static bool IsOrdinaryClient(IntPtr hwnd,uint pid) {
            return IsDesktopClient(hwnd,pid);
        }

        public Overlay()
        {
            Status = "等待 Codex 窗口";
        }

        // 每次核对宿主窗口、几何和层级。出错时先隐藏，限制重试频率以保护界面响应。
        public void Tick(bool enabled, int revision, Func<int, int, Bitmap> render)
        {
            if (disposed) return;
            if (!enabled)
            {
                retryAfter = 0;
                if(surface!=null&&surface.Moving)ReleaseLayer();
                Hide("已暂停");
                return;
            }
            if (DateTime.UtcNow.Ticks < retryAfter) return;
            try
            {
                Update(revision, render);
            }
            catch (Exception error)
            {
                Win32Exception win32 = error as Win32Exception;
                Hide(win32 == null ? "壁纸绘制失败" : "窗口错误 " + win32.NativeErrorCode);
                retryAfter = DateTime.UtcNow.AddSeconds(2).Ticks;
            }
        }

        // 前台状态仅用来识别用户新选中的另一个 Codex 窗口，不作为显示条件。
        private void Update(int revision, Func<int, int, Bitmap> render)
        {
            Frame frame;
            if (!ResolveTarget(out frame))
            {
                Hide("等待 Codex 窗口");
                return;
            }
            IntPtr target=tracked;

            // 桌面切换后旧图层可能仍在原虚拟桌面。只重建花境自己的窗口。
            int cloak;
            if (layer!=IntPtr.Zero && DwmGetWindowAttribute(layer,DWMWA_CLOAKED,out cloak,4)==0 && cloak!=0)
                ReleaseLayer();
            // 少量定时检查只用于处理显卡重置。稳定显示时不会提交新的墙纸表面。
            if(surface!=null && unchecked((uint)(Environment.TickCount-lastDeviceCheck))>=4000) {
                lastDeviceCheck=Environment.TickCount;
                if(!surface.Available)FailGraphics(unchecked((int)0x887A0005));
            }

            // 始终置顶的宿主无法由普通窗口覆盖，避免为此提升壁纸的层级。
            if ((GetWindowLongW(target, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
            {
                Hide("Codex 已置顶");
                return;
            }

            // 拖动窗口边缘时等待尺寸连续两帧一致。平移窗口与首次显示无需等待。
            bool resized = imageWidth != frame.Width || imageHeight != frame.Height;
            if (hasPixels && resized && (pendingWidth != frame.Width || pendingHeight != frame.Height))
            {
                pendingWidth = frame.Width;
                pendingHeight = frame.Height;
                Hide("正在调整窗口");
                return;
            }
            pendingWidth = pendingHeight = 0;
            if (resized && Visible) Hide("正在调整窗口");

            // 绘制可能花费一段时间，上载前再次核对同一窗口、进程和尺寸。
            if (!hasPixels || resized || imageRevision != revision)
            {
                var texture=TextureSize(frame.Width,frame.Height,preferGpu&&GraphicsError==0,motion.Enabled&&MotionError==0);
                using (Bitmap bitmap = render(texture.Width,texture.Height))
                {
                    if (bitmap == null || bitmap.Width != texture.Width || bitmap.Height != texture.Height)
                        throw new ArgumentException("壁纸尺寸与窗口不一致。");
                    Frame current;
                    if (!CurrentFrame(out current) || current.Width != frame.Width || current.Height != frame.Height)
                    {
                        Hide("正在调整窗口");
                        return;
                    }
                    frame = current;
                    if(!Submit(bitmap,frame))return;
                    imageWidth = frame.Width;
                    imageHeight = frame.Height;
                    imageRevision = revision;
                    hasPixels = true;
                }
            }
            Position(target, frame);
        }

        // 仅当焦点发生改变时考虑新目标。没有可见目标时才低频寻找已经打开的后台窗口。
        private bool ResolveTarget(out Frame frame)
        {
            IntPtr foreground=GetForegroundWindow();
            bool changed=foreground!=lastForeground;
            lastForeground=foreground;
            if (changed && foreground!=tracked && TryTrack(foreground,out frame)) return true;
            if (CurrentFrame(out frame)) return true;
            // 被最小化的窗口仍可恢复，保留其身份以便下次立即继续显示。
            int now=Environment.TickCount;
            if (scanned && unchecked((uint)(now-lastScan))<1250) return false;
            scanned=true; lastScan=now;
            IntPtr candidate=FindDesktopClient();
            return candidate!=IntPtr.Zero && TryTrack(candidate,out frame);
        }

        // 拒绝临时工具窗、对话框和本程序的图层，避免它们替换主窗口。
        private static bool MainFrame(IntPtr hwnd,out Frame frame)
        {
            frame=new Frame();
            return hwnd!=IntPtr.Zero && GetWindow(hwnd,GW_OWNER)==IntPtr.Zero &&
                (GetWindowLongW(hwnd,GWL_EXSTYLE)&(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE))==0 &&
                GetFrame(hwnd,out frame);
        }

        // 验证进程身份后才能切换。重用旧像素前先收起图层，避免跳到别的应用上。
        private bool TryTrack(IntPtr hwnd,out Frame frame)
        {
            frame=new Frame();
            uint pid;
            if (hwnd==IntPtr.Zero || GetWindowThreadProcessId(hwnd,out pid)==0 || pid==0 ||
                !MainFrame(hwnd,out frame) || !IsDesktopClient(hwnd,pid)) return false;
            if (tracked!=hwnd || trackedPid!=pid) Hide("正在跟随 Codex");
            tracked=hwnd; trackedPid=pid; lastIdentityCheck=Environment.TickCount;
            return true;
        }

        // 每一帧检查句柄和所属进程，定期复核路径，低成本防止窗口句柄被复用。
        private bool CurrentFrame(out Frame frame)
        {
            frame=new Frame();
            uint pid;
            if (tracked==IntPtr.Zero || GetWindowThreadProcessId(tracked,out pid)==0 || pid!=trackedPid || pid==ExcludePid) return false;
            if (unchecked((uint)(Environment.TickCount-lastIdentityCheck))>=5000) {
                if (!IsDesktopClient(tracked,pid)) return false;
                lastIdentityCheck=Environment.TickCount;
            }
            return MainFrame(tracked,out frame);
        }

        // 以下两个方法仅负责商店版身份验证与无焦点启动时的发现，独立测试替换此段。
        private static bool IsDesktopClient(IntPtr hwnd,uint pid)
        {
            if (pid==ExcludePid) return false;
            // 仅查询程序映像路径。既不保存路径，也不读取标题、窗口内容或屏幕像素。
            IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                int length = 512;
                StringBuilder path = new StringBuilder(length);
                return QueryFullProcessImageNameW(process, 0, path, ref length) && IsCodexPath(path.ToString());
            }
            finally { CloseHandle(process); }
        }

        // 启动时 Edge 可能已经在前台。先筛选安装路径匹配的进程，再按窗口层级寻找可见主窗口。
        private static IntPtr FindDesktopClient()
        {
            var ids=new HashSet<uint>();
            foreach (string name in new string[]{"ChatGPT","Codex"}) {
                foreach (Process p in Process.GetProcessesByName(name)) {
                    using (p) {
                        uint id=(uint)p.Id;
                        if (IsDesktopClient(IntPtr.Zero,id)) ids.Add(id);
                    }
                }
            }
            if (ids.Count==0) return IntPtr.Zero;
            IntPtr found=IntPtr.Zero;
            EnumWindows(delegate(IntPtr window,IntPtr unused) {
                uint pid; Frame bounds;
                if (GetWindowThreadProcessId(window,out pid)!=0 && ids.Contains(pid) &&
                    MainFrame(window,out bounds) && (GetWindowLongW(window,GWL_EXSTYLE)&WS_EX_TOPMOST)==0) {
                    found=window;
                    return false;
                }
                return true;
            },IntPtr.Zero);
            return found;
        }

        // 按物理像素取客户区与可见边界的交集，不含阴影和不可见的缩放边框。支持负屏幕坐标。
        private static bool GetFrame(IntPtr hwnd, out Frame frame)
        {
            frame = new Frame();
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || !IsWindowEnabled(hwnd)) return false;
            int cloaked;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, 4) != 0 || cloaked != 0) return false;
            Frame client, outer;
            Point32 origin = new Point32();
            if (!GetClientRect(hwnd, out client) || !ClientToScreen(hwnd, ref origin)) return false;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out outer, 16) != 0) return false;
            frame.Left = Math.Max(origin.X, outer.Left);
            frame.Top = Math.Max(origin.Y, outer.Top);
            frame.Right = Math.Min(origin.X + client.Width, outer.Right);
            frame.Bottom = Math.Min(origin.Y + client.Height, outer.Bottom);
            // 忽略尺寸异常的临时窗口，限制瞬时内存占用，同时容纳一块 8K 屏幕。
            return frame.Width >= 240 && frame.Height >= 160 && frame.Width <= 16384 && frame.Height <= 16384
                && (long)frame.Width * frame.Height <= 33554432L;
        }

        // 设备不可用时按高性能动态、系统动态、静态显卡、兼容绘制依次退回。
        // 各档最多失败一次，避免设备失效后陷入反复创建设备的循环。
        private void FailGraphics(int code) {
            if(code==0)code=-1;
            if(motion.Enabled&&MotionError==0) {
                if(motion.Fast&&AdapterError==0)AdapterError=code;
                else MotionError=code;
            }else GraphicsError=code;
            ReleaseLayer();
        }

        // 调度器按目标时刻单次唤醒。掉帧后跳过错过的时刻，隐藏后恢复不跳到很久以后的相位。
        internal int Animate() {
            if(!MotionLive)return 0;
            long now=Stopwatch.GetTimestamp();
            int rate=Status=="后台常驻"?Math.Min(8,motion.Frames):motion.Frames;
            long period=Stopwatch.Frequency/rate;
            if(now>=nextMotion) {
                if(lastMotion!=0)seconds+=Math.Min(.25,(now-lastMotion)/(double)Stopwatch.Frequency);
                lastMotion=now;
                try {surface.Animate(motion,seconds);}
                catch(Exception err){FailGraphics(err.HResult);return 0;}
                nextMotion+=period;
                if(nextMotion<=now)nextMotion=now+period;
            }
            return Math.Max(1,(int)Math.Ceiling((nextMotion-Stopwatch.GetTimestamp())*1000.0/Stopwatch.Frequency));
        }

        // 只在花境自有窗口上使用 DirectComposition。设备或接口不可用时恢复全幅兼容模式。
        private bool Submit(Bitmap bitmap,Frame frame)
        {
            if(preferGpu && GraphicsError==0) {
                try {
                    EnsureLayer(frame,true);
                    bool active=motion.Enabled&&MotionError==0;
                    if(surface==null)surface=new WallpaperSurface(layer,active&&motion.Fast&&AdapterError==0);
                    if(active) {
                        surface.PaintMotion(bitmap,frame.Width,frame.Height,motion,seconds);
                        lastMotion=Stopwatch.GetTimestamp();
                        nextMotion=lastMotion+Stopwatch.Frequency/motion.Frames;
                    }else surface.Paint(bitmap,frame.Width,frame.Height);
                    lastDeviceCheck=Environment.TickCount;
                    return true;
                } catch(Exception error) {
                    FailGraphics(error.HResult);
                    // 下个周期按下一种模式重新创建位图，绝不把较小的 GPU 纹理交给旧版上传函数。
                    return false;
                }
            }
            EnsureLayer(frame,false);
            Paint(bitmap,frame);
            return true;
        }

        // 两条路径都保持透明穿透、禁用输入、不抢焦点、不进任务栏，不设置宿主所有权。
        private void EnsureLayer(Frame frame,bool direct)
        {
            if (layer != IntPtr.Zero) return;
            uint flags=WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if(direct)flags|=WS_EX_NOREDIRECTIONBITMAP;
            layer = CreateWindowExW(flags,
                "STATIC", null, WS_POPUP | WS_DISABLED, frame.Left, frame.Top, frame.Width, frame.Height,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (layer == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        // “插入位置”必须来自真实顺序，不能跳过系统为前台进程保留的隐藏窗口。
        // “显示顺序”只考虑能实际遮挡宿主的窗口，例如重叠的 Edge 或花境设置面板。
        private bool InSlot(IntPtr target, Frame client)
        {
            if (layer==IntPtr.Zero) return false;
            IntPtr other=target;
            for (int n=0; n<192; n++) {
                other=GetWindow(other,GW_HWNDPREV);
                if (other==IntPtr.Zero) break;
                if (other==layer) return true;
                // 普通壁纸不能越过置顶窗口。跨入该区后无需再查找。
                if ((GetWindowLongW(other,GWL_EXSTYLE)&WS_EX_TOPMOST)!=0) break;
                if (!IsWindowVisible(other) || IsIconic(other)) continue;
                int hidden;
                if (DwmGetWindowAttribute(other,DWMWA_CLOAKED,out hidden,4)==0 && hidden!=0) continue;
                Frame bounds;
                if (!GetWindowRect(other,out bounds)) break;
                if (bounds.Left<client.Right && bounds.Right>client.Left &&
                    bounds.Top<client.Bottom && bounds.Bottom>client.Top) break;
            }
            return false;
        }

        // 放到紧挨 Codex 的上方。若 Edge 在前，壁纸自然排在 Edge 之下，重叠区域由系统裁切。
        private void Position(IntPtr target, Frame frame)
        {
            // 如果旁边的应用正在前台，优先保持它在壁纸上方，即使两者此时尚未重叠。
            IntPtr before=GetWindow(target,GW_HWNDPREV);
            bool ordered=before==layer || (GetForegroundWindow()==target && InSlot(target,frame));
            Frame old;
            bool placed = GetWindowRect(layer, out old) && old.Left == frame.Left && old.Top == frame.Top
                && old.Width == frame.Width && old.Height == frame.Height;
            // 当前帧已经确认宿主可见、边界匹配且壁纸就在它上面。稳定滚动时直接复用窗口，
            // 不再查询第二次客户区与遮挡链。移动、重排、暂停或切桌面依然走下面的完整检查。
            if(Visible && placed && before==layer && IsWindowVisible(layer)) {
                Status=GetForegroundWindow()==target?"正在显示":"后台常驻";
                return;
            }
            if (!Visible || !IsWindowVisible(layer) || !ordered || !placed)
            {
                // 仅当上面没有普通窗口时靠到普通窗口带顶部，不把壁纸提升为全局置顶窗口。
                if (ordered || (before != IntPtr.Zero && (GetWindowLongW(before, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0))
                    before = IntPtr.Zero;
                uint flags = SWP_SHOWWINDOW | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
                if (ordered) flags |= SWP_NOZORDER;
                if (placed) flags |= SWP_NOMOVE | SWP_NOSIZE;
                if (!SetWindowPos(layer, before, frame.Left, frame.Top, frame.Width, frame.Height, flags))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            // 宿主移动或切换虚拟桌面时立刻撤去旧位置图层。单纯切换焦点无需清除像素。
            Frame current;
            if (!CurrentFrame(out current) || current.Left!=frame.Left || current.Top!=frame.Top ||
                current.Width!=frame.Width || current.Height!=frame.Height || !IsWindowVisible(layer) ||
                (GetWindowLongW(target,GWL_EXSTYLE)&WS_EX_TOPMOST)!=0) {
                Hide("正在调整窗口");
                return;
            }
            // 跨进程排序会短暂滞后。仅当图层遮到前面的应用时主动收起。
            // 若图层尚在 Codex 后方，保留窗口并在下一帧纠正，避免反复隐藏和重建。
            if (!InSlot(target,frame)) {
                if (GetForegroundWindow()!=target) Hide("正在调整窗口");
                else { Visible=false; Status="正在恢复前台显示"; }
                return;
            }
            Visible=true;
            Status=GetForegroundWindow()==target ? "正在显示" : "后台常驻";
        }

        // 负高度 DIB 按从上到下的顺序存储，与预乘 Alpha 的 GDI+ 壁纸一致。无须从屏幕取色。
        private void Paint(Bitmap bitmap, Frame frame)
        {
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            IntPtr dib = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                BitmapHeader header = new BitmapHeader();
                header.Size = (uint)Marshal.SizeOf(typeof(BitmapHeader));
                header.Width = frame.Width;
                header.Height = -frame.Height;
                header.Planes = 1;
                header.BitCount = 32;
                IntPtr pixels;
                dib = CreateDIBSection(dc, ref header, 0, out pixels, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || pixels == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

                // 紧密排列的位图可整块复制，带填充或反向行距的位图逐行复制。
                BitmapData source = bitmap.LockBits(new Rectangle(0, 0, frame.Width, frame.Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    int stride = checked(frame.Width * 4);
                    if (source.Stride == stride)
                        CopyMemory(pixels, source.Scan0, new UIntPtr(checked((uint)(stride * frame.Height))));
                    else
                        for (int y = 0; y < frame.Height; y++)
                            CopyMemory(IntPtr.Add(pixels, y * stride), IntPtr.Add(source.Scan0, y * source.Stride),
                                new UIntPtr((uint)stride));
                }
                finally { bitmap.UnlockBits(source); }

                // 仅向自身窗口提交像素，透明度由壁纸的各个像素控制。
                previous = SelectObject(dc, dib);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                Point32 destination = new Point32 { X = frame.Left, Y = frame.Top };
                Point32 size = new Point32 { X = frame.Width, Y = frame.Height };
                Point32 start = new Point32();
                Blend blend = new Blend { ConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
                if (!UpdateLayeredWindow(layer, IntPtr.Zero, ref destination, ref size, dc, ref start,
                    0, ref blend, ULW_ALPHA)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                // 即便绘制失败也解除选中并回收 GDI 对象。窗口已有自己的像素副本。
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
                DeleteDC(dc);
                if (dib != IntPtr.Zero) DeleteObject(dib);
            }
        }

        // 隐藏时保留缓存，关闭时销毁自己的句柄。两种操作均可重复调用。
        private void Hide(string status)
        {
            if (layer != IntPtr.Zero && (Visible || IsWindowVisible(layer)))
                ShowWindow(layer, SW_HIDE);
            Visible = false;
            lastMotion=nextMotion=0;
            Status = status;
        }

        // 释放旧桌面上的图层后允许在新桌面上重建；首次重绘时补传缓存像素。
        private void ReleaseLayer()
        {
            Hide("已关闭");
            if(surface!=null){surface.Dispose();surface=null;}
            if (layer != IntPtr.Zero) DestroyWindow(layer);
            layer = IntPtr.Zero;
            hasPixels = false;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            ReleaseLayer();
        }

        // Win32 基础数据结构。POINT 与 SIZE 均由两个 32 位有符号数构成。
        [StructLayout(LayoutKind.Sequential)]
        private struct Point32 { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Frame
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Blend { public byte Operation, Flags, ConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapHeader
        {
            public uint Size;
            public int Width, Height;
            public ushort Planes, BitCount;
            public uint Compression, SizeImage;
            public int XPelsPerMeter, YPelsPerMeter;
            public uint ClrUsed, ClrImportant;
        }

        // 仅检索合格主窗口，并读取其窗口层级、客户区和桌面管理器的可见范围。
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, GW_HWNDPREV = 3, GW_OWNER = 4;
        private const int GWL_EXSTYLE = -20, DWMWA_CLOAKED = 14, DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        private delegate bool EnumWindowCallback(IntPtr hwnd,IntPtr param);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowCallback callback,IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern uint GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Frame rect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Frame rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref Point32 point);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out Frame rect, int bytes);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int flag, int bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        // 这些操作仅用于花境自己创建的窗口。
        private const uint WS_POPUP = 0x80000000, WS_DISABLED = 0x08000000, WS_EX_LAYERED = 0x80000,
            WS_EX_NOREDIRECTIONBITMAP = 0x00200000,
            WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 8;
        private const uint SWP_SHOWWINDOW = 0x40, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200,
            SWP_NOZORDER = 4, SWP_NOMOVE = 2, SWP_NOSIZE = 1;
        private const int SW_HIDE = 0;
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(uint exStyle, string type, string name, uint style, int x, int y,
            int width, int height, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);

        // 内存位图和分层窗口像素传输。所有缓冲区都属于本进程。
        private const byte AC_SRC_ALPHA = 1;
        private const uint ULW_ALPHA = 2;
        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        private static extern void CopyMemory(IntPtr destination, IntPtr source, UIntPtr length);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr layer, IntPtr destinationDC, ref Point32 dest,
            ref Point32 size, IntPtr sourceDC, ref Point32 origin, uint colorKey, ref Blend blend, uint flags);
    }
}
