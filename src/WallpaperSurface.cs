// 只为花境创建的独立壁纸窗口提供 DirectComposition 表面及可选的动态交换链。
// 本类只上传用户挑选的图片，不获取宿主的图像、设备、上下文或输入。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Huajing {
    internal sealed partial class WallpaperSurface : IDisposable {
        // 接口与槽位来自 Windows SDK 的 d3d11.h、dcomp.h、dxgi.h，限本项目的 x64 进程。
        static readonly Guid DeviceId=new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        static readonly Guid CompositionId=new Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
        static readonly Guid SurfaceId=new Guid("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
        static readonly Guid TextureId=new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        const uint BGRA=87,Premultiplied=1;
        IntPtr device,context,compositor,target,visual,surface;
        int width,height;
        bool disposed;

        // 所有原生对象都由本进程创建，在创建它的 UI 线程上释放。
        [DllImport("d3d11.dll",ExactSpelling=true)]
        static extern int D3D11CreateDevice(IntPtr adapter,uint driver,IntPtr software,uint flags,IntPtr levels,uint levelCount,uint sdk,out IntPtr dev,out uint level,out IntPtr immediate);
        [DllImport("dcomp.dll",ExactSpelling=true)]
        static extern int DCompositionCreateDevice(IntPtr dxgi,ref Guid iid,out IntPtr result);
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint key,byte alpha,uint flags);
        [StructLayout(LayoutKind.Sequential)] struct Origin {public int X,Y;}
        [StructLayout(LayoutKind.Sequential)] struct Bounds {public uint Left,Top,Front,Right,Bottom,Back;}
        [StructLayout(LayoutKind.Sequential)] struct Description {public uint Width,Height,Format,Samples,Quality;}
        [StructLayout(LayoutKind.Sequential)] struct Matrix {public float M11,M12,M21,M22,X,Y;}

        // 对每种调用明确声明 COM 签名，避免引入额外的图形运行库。
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Call(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateTarget(IntPtr self,IntPtr window,int top,out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateVisual(IntPtr self,out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateSurface(IntPtr self,uint w,uint h,uint format,uint alpha,out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetObject(IntPtr self,IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BeginDraw(IntPtr self,IntPtr rect,ref Guid id,out IntPtr update,out Origin offset);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetSize(IntPtr self,out Description desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Upload(IntPtr self,IntPtr resource,uint subresource,ref Bounds box,IntPtr data,uint pitch,uint depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CheckDevice(IntPtr self,out int valid);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetScale(IntPtr self,ref Matrix transform);

        // 只解析本类所创建的 COM 图形对象的已知接口方法。
        static T Method<T>(IntPtr obj,int index) where T:class {
            if(obj==IntPtr.Zero)throw new InvalidOperationException("图形对象尚未初始化。");
            IntPtr proc=Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),IntPtr.Size*index);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(proc,typeof(T));
        }
        static void Check(int hr) {
            if(hr<0)throw new COMException("Windows 图形合成不可用。",hr);
        }
        static IntPtr Query(IntPtr obj,Guid id) {
            IntPtr p;Check(Marshal.QueryInterface(obj,ref id,out p));return p;
        }
        static void Free(ref IntPtr p) {
            if(p!=IntPtr.Zero){IntPtr old=p;p=IntPtr.Zero;Marshal.Release(old);}
        }

        // 性能模式保持系统默认硬件，动态可选高性能硬件。显式指定适配器时必须使用 UNKNOWN 驱动类型。
        internal WallpaperSurface(IntPtr ownWindow,bool highPerformance=false) {
            IntPtr dxgi=IntPtr.Zero,adapter=IntPtr.Zero;
            try {
                if(IntPtr.Size!=8 || ownWindow==IntPtr.Zero)throw new NotSupportedException();
                if(!SetLayeredWindowAttributes(ownWindow,0,255,2))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                uint level;
                if(highPerformance)adapter=PreferredAdapter();
                Check(D3D11CreateDevice(adapter,highPerformance?0u:1u,IntPtr.Zero,0x20,IntPtr.Zero,0,7,out device,out level,out context));
                dxgi=Query(device,DeviceId);
                Preferred=highPerformance;
                // 设备名称仅用于显示，老驱动未提供 Adapter1 时不妨碍静态绘制。
                try {IdentifyDevice(dxgi);} catch(COMException) {AdapterName="";}
                var id=CompositionId;
                Check(DCompositionCreateDevice(dxgi,ref id,out compositor));
                Check(Method<CreateTarget>(compositor,6)(compositor,ownWindow,1,out target));
                Check(Method<CreateVisual>(compositor,7)(compositor,out visual));
                Check(Method<SetObject>(target,3)(target,visual));
            } catch {Dispose();throw;}
            finally {Free(ref dxgi);Free(ref adapter);}
        }

        // 设备切换或重置后通知宿主改用兼容绘制；检查不会触发图像上传。
        internal bool Available {
            get {
                if(disposed)return false;
                int valid;
                return Method<CheckDevice>(compositor,26)(compositor,out valid)>=0&&valid!=0&&Method<Call>(device,39)(device)>=0;
            }
        }

        // 静态图只在换图、调整样式和变更尺寸时提交一次。平移与聊天滚动没有 Present 循环。
        internal void Paint(Bitmap bitmap,int destinationWidth,int destinationHeight) {
            int w=bitmap.Width,h=bitmap.Height;
            if(surface==IntPtr.Zero || w!=width || h!=height) {
                IntPtr next=IntPtr.Zero;
                try {
                    Check(Method<CreateSurface>(compositor,8)(compositor,(uint)w,(uint)h,BGRA,Premultiplied,out next));
                    Check(Method<SetObject>(visual,15)(visual,next));
                    Free(ref surface);surface=next;next=IntPtr.Zero;width=w;height=h;
                }finally{Free(ref next);}
            }
            IntPtr update=IntPtr.Zero,texture=IntPtr.Zero;
            var id=SurfaceId;Origin offset;
            Check(Method<BeginDraw>(surface,3)(surface,IntPtr.Zero,ref id,out update,out offset));
            int endResult;
            try {
                // DComp 可能将多张表面放在同一纹理上。严格检查返回的偏移和尺寸后再复制。
                Description desc;
                Check(Method<GetSize>(update,8)(update,out desc));
                if(offset.X<0||offset.Y<0||desc.Format!=BGRA||desc.Samples!=1||
                   (long)offset.X+w>desc.Width||(long)offset.Y+h>desc.Height)throw new InvalidOperationException("图形表面范围异常。");
                texture=Query(update,TextureId);
                var box=new Bounds{Left=(uint)offset.X,Top=(uint)offset.Y,Front=0,
                    Right=(uint)(offset.X+w),Bottom=(uint)(offset.Y+h),Back=1};
                var bits=bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try {
                    if(bits.Stride<checked(w*4))throw new InvalidOperationException("壁纸行宽异常。");
                    Method<Upload>(context,48)(context,texture,0,ref box,bits.Scan0,(uint)bits.Stride,0);
                }finally{bitmap.UnlockBits(bits);}
            }finally{
                Free(ref texture);Free(ref update);
                endResult=Method<Call>(surface,4)(surface);
            }
            Check(endResult);
            ApplyScale(destinationWidth,destinationHeight,w,h);
        }
        void ApplyScale(int destinationWidth,int destinationHeight,int w,int h) {
            // 物理窗口始终与宿主等大，缩放仅作用于纹理。应用文字不在这个视觉对象里。
            var scale=new Matrix{M11=(float)destinationWidth/w,M22=(float)destinationHeight/h};
            // Windows 元数据中的 SetTransform2 为矩阵重载（槽位 8），槽位 7 接收变换对象。
            Check(Method<SetScale>(visual,8)(visual,ref scale));
            Check(Method<Call>(compositor,3)(compositor));
            Check(Method<Call>(device,39)(device));
        }

        // 删除本程序自己的静态表面，释放全部引用。不接触其他窗口或其交换链。
        public void Dispose() {
            if(disposed)return;
            disposed=true;
            if(motion!=null){motion.Dispose();motion=null;}
            Free(ref surface);Free(ref visual);Free(ref target);Free(ref compositor);
            Free(ref context);Free(ref device);
        }
    }
}
