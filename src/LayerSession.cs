// 设置面板与专属主题进程之间只有进程号、状态与三个固定信号；没有任意命令、网页内容或脚本接口。
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Runtime.InteropServices;

namespace Huajing {
    internal sealed class LayerSession : IDisposable {
        const string Key=@"Local\Huajing.Layer.v2.";
        readonly MemoryMappedFile memory;
        readonly MemoryMappedViewAccessor slot;
        readonly EventWaitHandle apply,pause,terminateStyle;
        internal enum Stage { Closed, Starting, Waiting, Applied, Paused, Failed, Offline, FileError, Restored, Confirmed }
        internal LayerSession() {
            memory=MemoryMappedFile.CreateOrOpen(Key+"Info",64,MemoryMappedFileAccess.ReadWrite);
            slot=memory.CreateViewAccessor(0,64,MemoryMappedFileAccess.ReadWrite);
            apply=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"Apply");
            pause=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"Pause");
            terminateStyle=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"Restore");
        }
        // 内存中的状态只对本次 Windows 登录有效，运行标志由唯一的主题进程持有。
        internal bool Active {
            get {
                EventWaitHandle marker;
                if (!EventWaitHandle.TryOpenExisting(Key+"Active",out marker)) return false;
                using(marker) return marker.WaitOne(0);
            }
        }
        internal uint ClientId {get {return Active ? slot.ReadUInt32(0) : 0;}}
        // 第三个整数标记本次已加载的样式版本。旧通道该位为零，面板不会把它当作新版。
        // 样式修订号按发布次序递增，28 代表预先调色的全幅静态底图。
        internal const int StyleRevision = 28;
        internal bool PreviousStyle {get {return Active && slot.ReadInt32(8)<StyleRevision;}}
        // 每次面板刷新只打开一次运行标志，复用同一会话的窗口编号与状态。
        internal Stage ReadState(out uint clientId) {
            bool active=Active;
            clientId=active?slot.ReadUInt32(0):0;
            Stage s=(Stage)slot.ReadInt32(4);
            return active ? s : (s==Stage.Failed ? Stage.Failed : Stage.Closed);
        }
        internal void Refresh() { if (Active) {pause.Reset();terminateStyle.Reset();apply.Set();} }
        internal void Pause() { if (Active) {apply.Reset();pause.Set();} }
        internal void Restore() { if (Active) {apply.Reset();pause.Reset();terminateStyle.Set();} }

        // 从用户主动点选的入口启动分层窗口；已经启动时只重新应用主题。
        internal void LaunchOrApply() {
            if (Active) { Refresh(); return; }
            if (CodexInstall.Find()==null) throw new FileNotFoundException("没有找到官方商店版 Codex。");
            slot.Write(0,0);slot.Write(4,(int)Stage.Starting);
            var psi=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--theme-service") {
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
            };
            using(var child=Process.Start(psi)) {if(child==null) throw new IOException("未能打开分层启动器。");}
        }

        // Electron 的匿名通道若提前断开，可能使其关联窗口退出。因此由单独的进程负责生命周期。
        internal static int Serve() {
            bool first;
            using (var single=new Mutex(true,Key+"Unique",out first)) {
                if (!first) return 0;
                using (var bridge=new LayerSession())
                using (var lifetime=new EventWaitHandle(false,EventResetMode.ManualReset,Key+"Active"))
                using (var launch=new ThemeLaunch()) {
                    bridge.apply.Reset(); bridge.pause.Reset(); bridge.terminateStyle.Reset();
                    bridge.slot.Write(0,0); bridge.slot.Write(4,(int)Stage.Starting);
                    bridge.slot.Write(8,StyleRevision); lifetime.Set();
                    bool failed=false;
                    try {
                        launch.Start();
                        bridge.slot.Write(0,launch.Client.Id);
                        bridge.Run(launch);
                    } catch(Exception) {
                        failed=true;bridge.slot.Write(4,(int)Stage.Failed);
                    } finally {
                        // 即使发生主题错误，保持通道直到用户自行退出分层客户端。绝不终止用户的工作。
                        if (launch.Client!=null) {
                            try { if (!launch.Client.HasExited) launch.Client.WaitForExit(); } catch(InvalidOperationException) {}
                        }
                        bridge.slot.Write(0,0);bridge.slot.Write(4,(int)(failed?Stage.Failed:Stage.Closed));
                        lifetime.Reset();bridge.slot.Write(8,0);
                    }
                    return failed?1:0;
                }
            }
        }

        // 只记录新进程自身的顶层窗口句柄。发现新窗口后再加载样式，避免定时请求页面列表。
        private delegate bool EnumProc(IntPtr h,IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        static long WindowState(int client) {
            long value=0;
            EnumWindows(delegate(IntPtr h,IntPtr data){
                uint pid;
                if(GetWindowThreadProcessId(h,out pid)!=0 && pid==(uint)client && IsWindowVisible(h)) value^=h.ToInt64();
                return true;
            },IntPtr.Zero);
            return value;
        }

        // 只在有新设置、文档刷新或出现新工作窗口时替换样式。暂停后停止页面查询并清空样式。
        private void Run(ThemeLaunch launch) {
            var channel=new StyleChannel(launch);
            var maker=new LayerTheme();
            string path=Options.LayerPath(Options.SettingsPath);
            Options opt=Options.Load(path,true);
            bool suspended=false, refresh=true, night=opt.NightAt(DateTime.Now);
            int version=0;
            var age=Stopwatch.StartNew();
            long pollAt=0;
            long windows=0,nextWindowCheck=0;
            string css="";
            bool success=false;
            WaitHandle[] signals={apply,pause,terminateStyle};
            while(!launch.Client.HasExited) {
                // 样式确认后或暂停期间减少空闲唤醒。用户操作依然通过信号即时唤醒，无需等待超时。
                int request=WaitHandle.WaitAny(signals,suspended?1200:channel.Confirmed?750:220);
                if(launch.Client.HasExited)break;
                try {
                    if(channel.Broken) {
                        slot.Write(4,(int)Stage.Offline);
                        launch.Client.WaitForExit();break;
                    }
                    if (request==1 || request==2) {
                        suspended=true;channel.Restore();css="";
                        slot.Write(4,(int)(request==1?Stage.Paused:Stage.Restored));continue;
                    }
                    if(request==0) {
                        opt=Options.Load(path,true);
                        suspended=false;refresh=true;
                    }
                    if(suspended)continue;
                    if(!opt.Enabled) {
                        channel.Restore();suspended=true;css="";
                        slot.Write(4,(int)Stage.Paused);continue;
                    }
                    bool dim=opt.NightAt(DateTime.Now);
                    if (dim!=night) {night=dim;refresh=true;}
                    if(refresh) {
                        try {css=maker.Style(opt,night,request==0 && opt.Index==Art.Local);}
                        catch(Exception) {
                            channel.Restore();suspended=true;slot.Write(4,(int)Stage.FileError);continue;
                        }
                        version++;refresh=false;pollAt=0;
                    }
                    if(age.ElapsedMilliseconds>=nextWindowCheck) {
                        long now=WindowState(launch.Client.Id);
                        if (now!=windows) {windows=now;pollAt=0;}
                        nextWindowCheck=age.ElapsedMilliseconds+2200;
                    }
                    if (age.ElapsedMilliseconds<pollAt && !channel.RefreshNeeded) {
                        if(channel.Applied>0&&!channel.Confirmed && channel.VerifyStyle())slot.Write(4,(int)Stage.Confirmed);
                        continue;
                    }
                    int count=channel.Update(css,version);
                    if(count>0) {
                        success=true;slot.Write(4,(int)(channel.Confirmed?Stage.Confirmed:Stage.Applied));
                    } else slot.Write(4,(int)(age.ElapsedMilliseconds>30000 && channel.Matched>0?Stage.Failed:Stage.Waiting));
                    // 加载早期再次确认样式表；平稳后低频查找新窗口，不重复传图。
                    if (count==0) pollAt=age.ElapsedMilliseconds+(age.ElapsedMilliseconds<20000?1600:9000);
                    else pollAt=age.ElapsedMilliseconds<8000 ? age.ElapsedMilliseconds+1800 : Int64.MaxValue;
                } catch(Exception) {
                    slot.Write(4,(int)Stage.Failed);pollAt=age.ElapsedMilliseconds+5000;
                    Thread.Sleep(500);
                }
            }
            // 例如商店版应用拒绝建立第二个实例时，明确说明未能加载，保留原程序。
            if (!success && age.ElapsedMilliseconds<7000 && !suspended)
                throw new InvalidOperationException("分层窗口没有完成启动。");
        }
        public void Dispose() {
            apply.Dispose();pause.Dispose();terminateStyle.Dispose();
            slot.Dispose();memory.Dispose();
        }
    }
}
