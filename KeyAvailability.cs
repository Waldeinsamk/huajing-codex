// 只判断这个组合键能否临时注册，立即释放，不读取或模拟按键，也不创建常驻任务。
using System;
using System.Runtime.InteropServices;
class KeyAvailability {
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr window,int identifier,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UnregisterHotKey(IntPtr window,int identifier);
    static int Main() {
        // 使用 Windows 标准的 Ctrl、Alt 与 J 虚拟键值。
        const int id=15771;
        if(!RegisterHotKey(IntPtr.Zero,id,3,0x4A))return 1;
        return UnregisterHotKey(IntPtr.Zero,id)?0:2;
    }
}
