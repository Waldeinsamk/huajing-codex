// 仅为花境自己的 Direct3D 设备选择适配器。不会更改系统、驱动或 Codex 的图形首选项。
using System;
using System.Runtime.InteropServices;

namespace Huajing {
    internal sealed partial class WallpaperSurface {
        static readonly Guid Factory1Id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        static readonly Guid Factory2Id=new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
        static readonly Guid Factory6Id=new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
        static readonly Guid Adapter1Id=new Guid("29038f61-3839-4626-91fd-086879011a05");

        // DXGI_ADAPTER_DESC1 的三个 SIZE_T 在本程序的 x64 目标上均为 64 位。
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct AdapterInfo {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
            public uint Vendor,Model,Subsystem,Revision;
            public ulong Dedicated,System,Shared;
            public uint LuidLow,LuidHigh,Flags;
        }
        [DllImport("dxgi.dll",ExactSpelling=true)]
        static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumAdapter(IntPtr factory,uint index,out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumPreferred(IntPtr factory,uint index,uint preference,ref Guid iid,out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInfo(IntPtr adapter,out AdapterInfo info);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetParent(IntPtr child,ref Guid iid,out IntPtr parent);

        // 动态模式可请求 DXGI 高性能顺序，跳过软件和远程设备。旧版系统按专用显存大小择优。
        static IntPtr PreferredAdapter() {
            IntPtr factory=IntPtr.Zero,modern=IntPtr.Zero,best=IntPtr.Zero;
            try {
                Guid id=Factory1Id;
                Check(CreateDXGIFactory1(ref id,out factory));
                id=Factory6Id;
                bool ranked=Marshal.QueryInterface(factory,ref id,out modern)>=0;
                ulong largest=0;
                for(uint i=0;i<32;i++) {
                    IntPtr item=IntPtr.Zero;
                    try {
                        id=Adapter1Id;
                        int hr=ranked?Method<EnumPreferred>(modern,29)(modern,i,2,ref id,out item)
                                     :Method<EnumAdapter>(factory,12)(factory,i,out item);
                        if(hr==unchecked((int)0x887A0002))break; // DXGI_ERROR_NOT_FOUND
                        Check(hr);
                        AdapterInfo info;
                        Check(Method<GetInfo>(item,10)(item,out info));
                        if((info.Flags&3)!=0)continue;
                        if(best==IntPtr.Zero||info.Dedicated>largest) {
                            Free(ref best);best=item;item=IntPtr.Zero;largest=info.Dedicated;
                        }
                        if(ranked)break;
                    } finally {Free(ref item);}
                }
                if(best==IntPtr.Zero)throw new NotSupportedException("未找到可用的硬件显卡。");
                IntPtr chosen=best;best=IntPtr.Zero;return chosen;
            } finally {Free(ref best);Free(ref modern);Free(ref factory);}
        }

        // 从实际 D3D 设备反查显卡。设备名称只用于本地状态栏，绝不把期望值当作已生效的设备。
        internal string AdapterName {get;private set;}
        internal string AdapterLuid {get;private set;}
        internal bool Preferred {get;private set;}
        internal string ShortName {
            get {
                string value=AdapterName??"";
                return value.Replace("NVIDIA GeForce ","").Replace("AMD Radeon(TM) Graphics","AMD Radeon").Replace("(TM)","").Replace("(R)","").Trim();
            }
        }
        void IdentifyDevice(IntPtr dxgi) {
            IntPtr adapter=IntPtr.Zero,newer=IntPtr.Zero;
            try {
                Check(Method<CreateVisual>(dxgi,7)(dxgi,out adapter));
                newer=Query(adapter,Adapter1Id);
                AdapterInfo info;
                Check(Method<GetInfo>(newer,10)(newer,out info));
                AdapterName=(info.Name??"").Trim();
                AdapterLuid=info.LuidHigh.ToString("x8")+"_"+info.LuidLow.ToString("x8");
            }finally{Free(ref newer);Free(ref adapter);}
        }

        // 创建交换链必须使用与实际设备同源的工厂。返回值由调用方释放。
        IntPtr DeviceFactory() {
            IntPtr dxgi=IntPtr.Zero,adapter=IntPtr.Zero,factory=IntPtr.Zero;
            try {
                dxgi=Query(device,DeviceId);
                Check(Method<CreateVisual>(dxgi,7)(dxgi,out adapter));
                Guid id=Factory2Id;
                Check(Method<GetParent>(adapter,6)(adapter,ref id,out factory));
                return factory;
            }finally{Free(ref adapter);Free(ref dxgi);}
        }
    }
}
