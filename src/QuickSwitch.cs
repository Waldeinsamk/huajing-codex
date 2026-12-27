// 花境 2.5.1 快捷入口。向现有花境发送一次换图信号，完全不操作 Codex 窗口。
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;
[assembly: AssemblyTitle("花境 · 当前窗口换壁纸")]
[assembly: AssemblyProduct("花境")]
[assembly: AssemblyVersion("2.5.1.0")]

namespace Huajing {
    internal static class Switcher {
        internal const string Signal=@"Local\Huajing.Codex.v1.NextPicture";
        // 兼容之前的桌面快捷方式。旧参数同样只切换壁纸，绝不会切换或启动 Codex。
        internal static bool IsAllowed(string[] args) {
            return args.Length==0 || (args.Length==1 &&
                  (args[0]=="--next" || args[0]=="--toggle" || args[0]=="--layered" || args[0]=="--normal"));
        }
        // 计数信号可以保留快速连续的按键，无需常驻的键盘监听。
        internal static bool Request(string name) {
            Semaphore next;
            if (!Semaphore.TryOpenExisting(name,out next))return false;
            using(next) {try{next.Release();}catch(SemaphoreFullException){}}
            return true;
        }
        // 当面板尚未运行时，只允许启动同目录中配套且经过核对的花境程序。
        static void OpenPanelInTray() {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"花境.exe");
            if(!File.Exists(file))throw new IOException("请将花境.exe 和花境一键切换.exe 放在同一个目录。");
            using(var stream=File.OpenRead(file))
            using(var sha=SHA256.Create()) {
                if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=Trusted.Manager)
                    throw new IOException("主程序与快捷入口版本不匹配。请打开花境.exe，直接点击壁纸。");
            }
            using(var p=Process.Start(new ProcessStartInfo(file,"--next --tray"){
                UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file),CreateNoWindow=true
            })){}
        }
        [STAThread] static int Main(string[] args) {
            try {
                if(!IsAllowed(args))return 3;
                if(!Request(Signal))OpenPanelInTray();
                return 0;
            }catch(Exception ex){
                MessageBox.Show(ex.Message,"花境 · 换壁纸",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return 1;
            }
        }
    }
}
