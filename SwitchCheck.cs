// 验证新版换图入口的互斥、参数与信号，不访问实际客户端或已运行花境的频道。
using System;
using System.Threading;
namespace Huajing {
    static class WindowTest {
        static int checks;
        static void Check(bool value,string note){if(!value)throw new Exception(note);checks++;}
        static int Main(){
            string privateId=@"Local\Huajing.SwitchTest."+Guid.NewGuid().ToString("N");
            Check(!Switcher.Request(privateId),"no active manager");
            foreach(string arg in new[]{"--toggle","--layered","--normal","--next"})
                Check(Switcher.IsAllowed(new[]{arg}),"old flags map to next picture");
            Check(Switcher.IsAllowed(new string[0]),"default");
            Check(!Switcher.IsAllowed(new[]{"--theme-service"}),"no service startup flag");
            Check(!Switcher.IsAllowed(new[]{"--next","--layered"}),"no extra flags");
            // 只验证临时信号量。不会产生窗口切换或调用任何外部程序。
            using(var queue=new Semaphore(0,32,privateId)){
                for(int i=0;i<4;i++) Check(Switcher.Request(privateId),"enqueued");
                for(int i=0;i<4;i++) Check(queue.WaitOne(0),"one increment");
                Check(!queue.WaitOne(0),"empty queue");
            }
            Check(!Switcher.Request(privateId),"nothing resident");
            Console.WriteLine("PASS "+checks+" shortcut checks.");
            return 0;
        }
    }
}
