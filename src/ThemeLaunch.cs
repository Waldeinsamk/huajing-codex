// 花境 2.0。只允许从已注册的官方商店包启动新的桌面客户端。不会连接任何现有实例或浏览器。
using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO.Pipes;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace Huajing {
    internal static class CodexInstall {
        private const string Family="OpenAI.Codex_2p2nqsd0c76g0";
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names, ref uint length, IntPtr data);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder data);
        // Windows 返回的安装目录必须与花境的商店包路径白名单同时匹配。
        internal static string Find() {
            uint count=0,size=0;
            int err=GetPackagesByPackageFamily(Family,ref count,IntPtr.Zero,ref size,IntPtr.Zero);
            if (err!=122 || size==0 || count==0 || size>65536 || count>128) return null;
            IntPtr names=Marshal.AllocHGlobal(checked((int)count*IntPtr.Size)), buf=IntPtr.Zero;
            try {
                buf=Marshal.AllocHGlobal(checked((int)size*2));
                if (GetPackagesByPackageFamily(Family,ref count,names,ref size,buf)!=0) return null;
                string path=null;
                Version newest=new Version(0,0);
                for (int i=0;i<count;i++) {
                    string name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,IntPtr.Size*i));
                    if (String.IsNullOrEmpty(name) || !name.StartsWith("OpenAI.Codex_",StringComparison.Ordinal)) continue;
                    string[] pieces=name.Split('_');
                    Version v;
                    if (pieces.Length!=5 || !Version.TryParse(pieces[1],out v) || v<newest) continue;
                    uint cap=1024; var s=new StringBuilder((int)cap);
                    if (GetPackagePathByFullName(name,ref cap,s)!=0) continue;
                    string file=Path.Combine(s.ToString(),"app","ChatGPT.exe");
                    if (Overlay.IsCodexPath(file) && File.Exists(file)) {path=file; newest=v;}
                }
                return path;
            } finally {
                if (buf!=IntPtr.Zero) Marshal.FreeHGlobal(buf);
                Marshal.FreeHGlobal(names);
            }
        }
    }

    // 匿名管道仅在创建子进程时继承，既无网络端口，也没有可供其他程序连接的命名服务。
    internal sealed class ThemeLaunch : IDisposable {
        private AnonymousPipeServerStream send,receive;
        internal Process Client { get; private set; }
        internal Stream Input { get { return receive; } }
        internal Stream Output { get { return send; } }
        internal static string ThemeProfile {
            get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HuajingCodex","DesktopTheme");}
        }

        // 用户主动选择分层启动后，使用新客户端自己的桌面缓存。绝不复制登录记录。
        internal void Start() {
            if (Client!=null) throw new InvalidOperationException("本次分层进程已经启动。");
            // 即使在面板检查后用户又手动打开了普通版，工作进程也会独立拒绝多开。
            if(CurrentWindow.DesktopRunning())throw new InvalidOperationException("已有 Codex 客户端，取消分层启动。");
            string file=CodexInstall.Find();
            if (file==null) throw new FileNotFoundException("未找到受支持的商店版客户端。");
            string profile=ThemeProfile;
#if HJ_SANDBOX_TEST
            // 隔离测试仅使用空白测试目录，避免碰触正在使用的个人配置。
            string scratch=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"isolated-"+Guid.NewGuid().ToString("N"));
            profile=Path.Combine(scratch,"app");
#endif
            Directory.CreateDirectory(profile);
            send=new AnonymousPipeServerStream(PipeDirection.Out,HandleInheritability.Inheritable,65536);
            receive=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable,65536);
            string handles=send.GetClientHandleAsString()+","+receive.GetClientHandleAsString();
            var si=new ProcessStartInfo();
            si.FileName=file;
            si.WorkingDirectory=Path.GetDirectoryName(file);
            si.UseShellExecute=false;
            si.Arguments="--remote-debugging-pipe --remote-debugging-io-pipes="+handles+" --user-data-dir=\""+profile+"\"";
            si.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]=profile;
#if HJ_SANDBOX_TEST
            // 不转发用于测试以外的辅助连接、会话或密钥环境变量。
            string home=Path.Combine(scratch,"home");
            Directory.CreateDirectory(home);
            foreach (string name in new List<string>(Keys(si))) {
                if (name.StartsWith("CODEX_",StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("OPENAI_",StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("CHATGPT_",StringComparison.OrdinalIgnoreCase)) si.EnvironmentVariables.Remove(name);
            }
            si.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]=profile;
            si.EnvironmentVariables["CODEX_HOME"]=home;
#endif
            // 系统商店签名的桌面程序是唯一的启动目标，参数不包含主题文件名或任意命令。
            if(CurrentWindow.DesktopRunning())throw new InvalidOperationException("已有 Codex 客户端，取消分层启动。");
            Client=Process.Start(si);
            send.DisposeLocalCopyOfClientHandle();
            receive.DisposeLocalCopyOfClientHandle();
        }
#if HJ_SANDBOX_TEST
        static IEnumerable<string> Keys(ProcessStartInfo si) {
            foreach (string key in si.EnvironmentVariables.Keys) yield return key;
        }
#endif
        // 正式版仅在独立客户端自行退出后释放匿名通道；断开管道可能触发 Electron 退出。
        public void Dispose() {
            if (send!=null) send.Dispose();
            if (receive!=null) receive.Dispose();
            if (Client!=null) Client.Dispose();
        }
    }
}
