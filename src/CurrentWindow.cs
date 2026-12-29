// 花境 2.9。换图入口只发送本机下一张请求，不执行客户端启动、窗口激活或会话切换。
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Threading;
using System.Runtime.InteropServices;
using System.Text;

namespace Huajing {
    internal static class CurrentWindow {
        // 分层只能在用户单独选择、且没有任何 Codex 实例时开启。窗口最小化或藏到托盘也算运行中。
        internal static bool CanStart(bool explicitlyRequested,bool serviceActive,bool desktopRunning) {
            return explicitlyRequested && !serviceActive && !desktopRunning;
        }
        internal static bool DesktopRunning() {
            string installed=null;
            try { installed=CodexInstall.Find(); } catch(Exception) {}
            // 既核对进程名称，也核对包路径。官方 CLI 在 resources 下，不计作桌面实例。
            foreach(string name in new string[]{"ChatGPT","Codex"}){
                foreach(var proc in Process.GetProcessesByName(name)) using(proc){
                    try {
                        string path=proc.MainModule.FileName;
                        if(Overlay.IsCodexPath(path)||(!String.IsNullOrEmpty(installed)&&String.Equals(path,installed,StringComparison.OrdinalIgnoreCase)))return true;
                    } catch (InvalidOperationException) { /* 已自然退出。 */ }
                    catch (ArgumentException) { /* 查询时进程正在退出。 */ }
                    catch (System.ComponentModel.Win32Exception) {
                        // 不能排除正在运行的桌面版时不发起多开。
                        if(name=="ChatGPT")return true;
                    }
                }
            }
            return false;
        }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
        [DllImport("user32.dll",ExactSpelling=true)] static extern uint GetWindowLongW(IntPtr hwnd,int index);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetClassNameW(IntPtr hwnd,StringBuilder text,int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int key,out int value,int len);
        delegate bool Visit(IntPtr hwnd,IntPtr param);
        [DllImport("user32.dll")]static extern bool EnumWindows(Visit visitor,IntPtr param);
        // 只缓存一次前台窗口身份与选择结果。没有标题或内容。用户主动切图、窗口变化立即重新确认。
        internal sealed class ForegroundCheck {
            uint layer,owner;
            IntPtr foreground;
            int checkedAt;
            internal bool ShouldScan(uint client,IntPtr window,uint pid,int now,bool explicitCheck) {
                bool changed=client!=layer||window!=foreground||owner!=pid;
                layer=client;foreground=window;owner=pid;
                if(client==0 || pid==client)return false;
                if(!explicitCheck && !changed && unchecked((uint)(now-checkedAt))<8000)return false;
                checkedAt=now;
                return true;
            }
        }
        static readonly ForegroundCheck foregroundCheck=new ForegroundCheck();
        static bool selectedLayer;
        // 支持升级前已同时打开两种模式的情形，选择当前可见的最前一扇桌面主窗口。
        // 不在花境自己的面板、工具窗口、启动辅助窗口或其他应用上绘制壁纸。
        internal static bool IsLayer(uint layerId,bool prior,bool explicitCheck) {
            uint pid=0;
            IntPtr foreground=layerId==0?IntPtr.Zero:GetForegroundWindow();
            if(foreground!=IntPtr.Zero)GetWindowThreadProcessId(foreground,out pid);
            bool scan=foregroundCheck.ShouldScan(layerId,foreground,pid,Environment.TickCount,explicitCheck);
            if(layerId==0)return selectedLayer=false;
            if(pid==layerId)return selectedLayer=true;
            if(!scan)return selectedLayer;
            bool selected=prior;
            var kind=new StringBuilder(64);
            EnumWindows(delegate(IntPtr h,IntPtr unused) {
                if(!IsWindowVisible(h)||IsIconic(h)||GetWindow(h,4)!=IntPtr.Zero||
                    (GetWindowLongW(h,-20)&0x08000080)!=0)return true;
                kind.Length=0;
                if(GetClassNameW(h,kind,64)==0||kind.ToString()!="Chrome_WidgetWin_1")return true;
                int cloak;
                if (DwmGetWindowAttribute(h,14,out cloak,4)!=0||cloak!=0) return true;
                uint owner;
                if(GetWindowThreadProcessId(h,out owner)==0)return true;
                if(owner==layerId){selected=true;return false;}
                if(!Overlay.IsOrdinaryClient(h,owner))return true;
                selected=false;return false;
            },IntPtr.Zero);
            return selectedLayer=selected;
        }
        // 以用户所见的图库次序循环。跳过本地选图入口，避免快捷键弹出文件选择器。
        internal static int Step(int index,int direction) {
            int count=Art.Count;
            int n=index<0||index>=count?Art.Landscapes:index;
            int step=direction<0?-1:1;
            do {n=(n+step+count)%count;}while(n==Art.Local);
            return n;
        }
    }
    internal sealed partial class Panel {
        Semaphore nextRequested;
        DateTime nextBankCheck=DateTime.MinValue;
        // 面板、通知区和快捷键共用这一条切图路径。离线单元测试使用相同方法。
        internal void Cycle(int delta) {
            FollowActive(true);
            SelectArt(CurrentWindow.Step(opt.Index,delta),opt.Custom);
            if(!host.IsVisible && !editingLayer && !layer.Visible && tray.Visible)
                tray.ShowBalloonTip(1250,"花境 · "+names[opt.Index],"壁纸已选好，Codex 窗口显示时生效。",System.Windows.Forms.ToolTipIcon.Info);
        }
        internal void FollowActive(bool immediate,uint? current=null) {
            if(session==null||(!immediate && DateTime.UtcNow<nextBankCheck))return;
            nextBankCheck=DateTime.UtcNow.AddMilliseconds(480);
            bool useLayer=CurrentWindow.IsLayer(current??session.ClientId,editingLayer,immediate);
            if(useLayer!=editingLayer)SwitchStudio(useLayer);
        }
        // 每次点击只处理一次。没有延迟任务、退出监听或开机启动，下一次尝试必须再次点击。
        internal static void DispatchManualStart(bool busy,bool active,bool running,Action notify,Action start) {
            if(busy)return;
            if(!CurrentWindow.CanStart(true,active,running)){notify();return;}
            start();
        }
        void RequestTransparentStart() {
            if(session==null || nowStarting || quitting)return;
            bool active=session.Active;
            bool desktop=active||CurrentWindow.DesktopRunning();
            DispatchManualStart(nowStarting,active,desktop,delegate {ShowGlassNotice(active);},StartTheme);
        }
        // 提示与自动刷新的状态栏分离，防止提示在下一帧消失。只允许用户关闭提示，不关闭客户端。
        internal void ShowGlassNotice(bool active) {
            if(session!=null && !host.IsVisible)ShowPanel();
            returnAfterNotice="PickLayered";
            CloseMotionOptions();
            if (Find<Grid>("Dialog").Visibility==Visibility.Visible)CloseDialog();
            Find<TextBlock>("GlassNoticeTitle").Text=active?"透明会话已经启动":"请先完全退出 Codex";
            Find<TextBlock>("GlassNoticeBody").Text=active?
               "已有分层会话。回到原窗口即可继续工作。如需刷新样式，请在花境点击「重新应用当前壁纸」。":
               "请先保存工作，在 Codex 的菜单或托盘图标上选择「退出」。完全退出后，回到花境点击「透明启动」。";
            Find<TextBlock>("GlassNoticeNote").Text=active?"本次不会打开第二个客户端。":
               "只点右上角的 × 可能会收至托盘。花境不会代你退出，退出后也不会自动启动。";
            // 新面板伴随尚未退出的旧分层窗口时，重新应用壁纸仍只会加载那一版的样式。
            if (active && session!=null && session.PreviousStyle) {
                Find<TextBlock>("GlassNoticeTitle").Text="当前窗口仍在使用旧版样式";
                Find<TextBlock>("GlassNoticeBody").Text="保存工作并从菜单或托盘完全退出 Codex，再回来点「透明启动」，就能使用新版的全幅底图。";
                Find<TextBlock>("GlassNoticeNote").Text="不必退出这个新版面板。花境不会代你关闭任何窗口。";
            }
            Find<Grid>("GlassNotice").Visibility=Visibility.Visible;
            Find<Button>("GlassNoticeOK").Focus();
        }
        void CloseGlassNotice() {
            Find<Grid>("GlassNotice").Visibility=Visibility.Collapsed;
            if(showingLauncher)CheckDesktopPresence();
            Find<Button>(showingLauncher?returnAfterNotice:"TransparentStart").Focus();
        }
    }
}
