// 只验证空白独立配置的匿名样式通道。不会关闭当前 Codex，也不输出标题、路径、页面内容或账号信息。
using System;
using System.Threading;
using System.Diagnostics;
namespace Huajing {
  static class LayerProbe {
    static int Main(string[] args) {
      try {
        bool found=CodexInstall.Find()!=null;
        Console.WriteLine("OfficialPackageAvailable="+found);
        if (!found || args.Length!=1 || args[0]!="--check-new-profile") return found?0:1;
        using (var launch=new ThemeLaunch()) {
          launch.Start();
          var client=launch.Client;
          Console.WriteLine("NewIsolatedInstance="+client.Id);
          var channel=new StyleChannel(launch);
          var span=Stopwatch.StartNew();
          int acknowledged=0;
          // 测试时只用嵌入的壁纸和模拟样例，绝不读取真实面板的个人设置。
          var art=new LayerTheme();
          var options=Options.NewLayer();
          string css=art.Style(options,false,false);
          try {
            while (!client.HasExited && !channel.Broken && span.ElapsedMilliseconds<26000) {
              Thread.Sleep(700);
              int count=channel.Update(css,1);
              Console.WriteLine("Pages={0} Eligible={1} Phase={2} Error={3} StylesApplied={4}",channel.Pages,channel.Matched,channel.Phase,channel.LastError,count);
              if(count>0 && span.ElapsedMilliseconds>7000) {
                // 未登入的临时配置没有工作区。用不改变外观的根节点变量验证“收到”与“匹配”判据。
                bool matched=channel.VerifyStyle();
                Console.WriteLine("WorkspaceSpecificRules="+matched);
                if(channel.Update(css+"\nhtml{--huajing-qa:1}",11)==0) throw new Exception("probe sheet");
                Thread.Sleep(1050);
                bool recognized=channel.VerifyStyle();
                Console.WriteLine("OwnStyleUsageConfirmed="+recognized);
                if(!recognized) throw new Exception("no verification feedback");
                options.Index=12;
                if(channel.Update(art.Style(options,false,false),2)==0) throw new Exception("image");
                Console.WriteLine("NewWallpaperAccepted=True");
                options.Dark=false;
                if(channel.Update(art.Style(options,false,false),3)==0) throw new Exception("light");
                Console.WriteLine("LightStyleAccepted=True");
                if(channel.Update("",4)==0)throw new Exception("pause");
                channel.Restore();
                Console.WriteLine("PausedAndRemoved=True");
                acknowledged=channel.Update(css,5);
                Console.WriteLine("Reconnected="+acknowledged);
                if(acknowledged>0 && channel.Update("",6)==0)throw new Exception("cleanup");
                channel.Restore();
                Console.WriteLine("ClearedAndDetached=True");
                break;
              }
            }
          } finally {Console.WriteLine("Exited={0}, PipeClosed={1}",client.HasExited,channel.Broken);}
          return acknowledged>0?0:2;
        }
      } catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name+" "+ex.HResult);return 3; }
    }
  }
}
