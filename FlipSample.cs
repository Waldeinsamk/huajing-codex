// 仅供 FrameCheck 使用。将一张测试程序自己的固定长图上传到独立 D3D11 纹理，
// 逐帧复制不同的纵向区域到自己的交换链，并等待垂直同步。没有读取屏幕或其他窗口的途径。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Huajing {
    internal sealed class FlipSample:IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct Chain {
            public uint W,H,Frequency,Divider,Format,Scan,Scaling,Samples,Quality,Usage,Buffers;
            public IntPtr Window;
            public int Windowed,Effect,Flags;
        }
        [StructLayout(LayoutKind.Sequential)] struct ImageDesc {
            public uint W,H,MipLevels,ArraySize,Format,Samples,Quality,Usage,Bind,Cpu,Flags;
        }
        [StructLayout(LayoutKind.Sequential)] struct Initial {public IntPtr Pixels;public uint Stride,Slice;}
        [StructLayout(LayoutKind.Sequential)] struct Area {public uint Left,Top,Front,Right,Bottom,Back;}
        [DllImport("d3d11.dll",ExactSpelling=true)]
        static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter,uint kind,IntPtr library,uint flags,IntPtr levels,uint count,
            uint version,ref Chain desc,out IntPtr swap,out IntPtr device,out uint feature,out IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BufferAt(IntPtr obj,uint i,ref Guid id,out IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MaxLatency(IntPtr obj,uint n);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Present(IntPtr obj,uint sync,uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeImage(IntPtr obj,ref ImageDesc d,ref Initial data,out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyArea(IntPtr obj,IntPtr dst,uint sub,uint x,uint y,uint z,IntPtr src,uint s,ref Area area);
        IntPtr swap,dev,ctx,output,content;
        Present present;CopyArea copy;
        readonly int w,h,limit;
        static T Slot<T>(IntPtr target,int n) where T:class{
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(target),n*IntPtr.Size),typeof(T));
        }
        // 限制排队深度，避免交换链缓存掩盖卡顿。测试进程与花境的 GPU 对象相互独立。
        internal FlipSample(IntPtr window,int width,int height,Bitmap scene){
            w=width;h=height;limit=scene.Height-h;
            if(scene.Width!=w||limit<0)throw new ArgumentException();
            try{
                var desc=new Chain{W=(uint)w,H=(uint)h,Format=87,Samples=1,Usage=32,Buffers=2,Window=window,Windowed=1,Effect=4};
                uint level;
                Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(IntPtr.Zero,1,IntPtr.Zero,32,IntPtr.Zero,0,7,ref desc,out swap,out dev,out level,out ctx));
                var id=new Guid("77db970f-6276-48ba-ba28-070143b4392c");
                IntPtr dx;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dev,ref id,out dx));
                try{Marshal.ThrowExceptionForHR(Slot<MaxLatency>(dx,12)(dx,1));}finally{Marshal.Release(dx);}
                id=new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Marshal.ThrowExceptionForHR(Slot<BufferAt>(swap,9)(swap,0,ref id,out output));
                var d=new ImageDesc{W=(uint)w,H=(uint)scene.Height,MipLevels=1,ArraySize=1,Format=87,Samples=1,Bind=8};
                var bits=scene.LockBits(new Rectangle(0,0,w,scene.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try {
                    if(bits.Stride<4*w)throw new Exception("Test texture stride");
                    var data=new Initial{Pixels=bits.Scan0,Stride=(uint)bits.Stride};
                    Marshal.ThrowExceptionForHR(Slot<MakeImage>(dev,5)(dev,ref d,ref data,out content));
                } finally {scene.UnlockBits(bits);}
                present=Slot<Present>(swap,8);copy=Slot<CopyArea>(ctx,46);
            }catch{Dispose();throw;}
        }
        // 统计每次同步提交间隔；不依赖固定刷新率，不抓取实际显示内容。
        internal void Scroll(int y) {
            if(y<0||y>limit)throw new ArgumentOutOfRangeException();
            var a=new Area{Top=(uint)y,Right=(uint)w,Bottom=(uint)(y+h),Back=1};
            copy(ctx,output,0,0,0,0,content,0,ref a);
            int hr=present(swap,1,0);
            if(hr!=0)throw new Exception("Test surface not presented: "+hr.ToString("X8"));
        }
        static void Drop(ref IntPtr value){if(value!=IntPtr.Zero){Marshal.Release(value);value=IntPtr.Zero;}}
        public void Dispose(){Drop(ref content);Drop(ref output);Drop(ref swap);Drop(ref ctx);Drop(ref dev);}
    }
}
