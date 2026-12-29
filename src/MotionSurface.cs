// 动态模式独占一组 GPU 资源。静态模式既不创建交换链，也不保留动画定时器。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Huajing {
    // 值类型快照只包含壁纸自身的参数。取景要和 Art.Render 的居中填充完全一致。
    internal struct MotionProfile {
        internal bool Enabled,Fast,Dark;
        internal int Picture,Style,Amount,Rate;
        internal double Aspect;
        internal int Scene {
            get {
                if(Style>=1&&Style<=3)return Style;
                if(Picture==10||Picture==12)return 1;
                if(Picture==1||Picture==3||Picture==11||Picture==13)return 2;
                return 3;
            }
        }
        internal int Frames {get{return Rate==24||Rate==30?Rate:15;}}
        internal static string Label(int scene) {return scene==1?"极光":scene==2?"飘雪":"星光";}
    }

    internal sealed partial class WallpaperSurface {
        // 只对本程序的翻转交换链进行绘制，所有后台资源与主应用程序完全隔离。
        MotionPipeline motion;
        internal bool Moving {get{return motion!=null;}}
        internal int Presented {get{return motion==null?0:motion.Presented;}}
        internal int Dropped {get{return motion==null?0:motion.Dropped;}}
        internal void PaintMotion(Bitmap bitmap,int w,int h,MotionProfile profile,double time) {
            if(motion==null||motion.Width!=bitmap.Width||motion.Height!=bitmap.Height) {
                if(motion!=null){motion.Dispose();motion=null;}
                motion=new MotionPipeline(this,bitmap.Width,bitmap.Height);
                Check(Method<SetObject>(visual,15)(visual,motion.Chain));
            }
            motion.UploadPaper(bitmap);
            if(!motion.Draw(profile,time)&&motion.Presented==0)throw new InvalidOperationException("动态壁纸首帧未能显示。");
            ApplyScale(w,h,bitmap.Width,bitmap.Height);
        }
        internal bool Animate(MotionProfile profile,double time) {
            return motion!=null&&motion.Draw(profile,time);
        }

        // 纹理、常量缓冲区和渲染目标的描述符对应 Windows SDK 的 dxgi1_2.h、d3d11.h。
        sealed partial class MotionPipeline:IDisposable {
            [StructLayout(LayoutKind.Sequential)] struct SwapDesc {
                public uint Width,Height,Format,Stereo,Samples,Quality,Usage,Buffers,Scaling,Effect,Alpha,Flags;
            }
            [StructLayout(LayoutKind.Sequential)] struct ImageDesc {
                public uint W,H,Mips,ArraySize,Format,Samples,Quality,Usage,Bind,Cpu,Flags;
            }
            [StructLayout(LayoutKind.Sequential)] struct BufferDesc {
                public uint Size,Usage,Bind,Cpu,Flags,Stride;
            }
            [StructLayout(LayoutKind.Sequential)] struct Viewport {public float Left,Top,Width,Height,MinZ,MaxZ;}
            [StructLayout(LayoutKind.Sequential)] struct Uniforms {
                public float Seconds,Gain,Effect,Paper,OriginX,OriginY,CropX,CropY,Width,Height,Dark,Reserved;
            }

            // COM 调用签名只对应本类使用的接口方法。热路径缓存委托，避免每帧分配和反射。
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeChain(IntPtr factory,IntPtr dev,ref SwapDesc d,IntPtr restrictOutput,out IntPtr chain);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetBuffer(IntPtr chain,uint number,ref Guid iid,out IntPtr buffer);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeTexture(IntPtr dev,ref ImageDesc d,IntPtr data,out IntPtr image);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeBuffer(IntPtr dev,ref BufferDesc d,IntPtr data,out IntPtr value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeView(IntPtr dev,IntPtr tex,IntPtr d,out IntPtr view);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeShader(IntPtr dev,byte[] bytes,UIntPtr size,IntPtr linkage,out IntPtr shader);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void BindShader(IntPtr ctx,IntPtr shader,IntPtr classes,uint count);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void BindResources(IntPtr ctx,uint slot,uint count,ref IntPtr resource);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetTopology(IntPtr ctx,uint topology);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetView(IntPtr ctx,uint count,ref Viewport rect);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void BindTargets(IntPtr ctx,uint count,ref IntPtr view,IntPtr depth);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UploadData(IntPtr ctx,IntPtr image,uint slot,IntPtr region,IntPtr data,uint pitch,uint size);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UpdateSky(IntPtr ctx,IntPtr buffer,uint slot,IntPtr region,ref Uniforms data,uint pitch,uint size);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DrawTriangle(IntPtr ctx,uint count,uint start);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PresentFrame(IntPtr chain,uint sync,uint flags);

            readonly IntPtr ctx;
            IntPtr chain,output,view,paper,resource,vertex,pixel,constants;
            internal readonly int Width,Height;
            internal IntPtr Chain {get{return chain;}}
            internal int Presented {get;private set;}
            internal int Dropped {get;private set;}
            BindTargets targets;
            UpdateSky update;
            DrawTriangle draw;
            PresentFrame present;
            bool disposed;

            // 只接受构建时内嵌的两段固定字节码，不使用外部着色器、脚本或用户文件。
            static IntPtr Shader(IntPtr device,string name,int slot) {
                using(var stream=typeof(WallpaperSurface).Assembly.GetManifestResourceStream(name)) {
                    if(stream==null||stream.Length<32||stream.Length>1048576)throw new InvalidDataException("内嵌动效不可用。");
                    using(var reader=new BinaryReader(stream)) {
                        byte[] bytes=reader.ReadBytes((int)stream.Length);
                        IntPtr shader;
                        Check(Method<MakeShader>(device,slot)(device,bytes,(UIntPtr)bytes.Length,IntPtr.Zero,out shader));
                        return shader;
                    }
                }
            }

            // 仅在首次启用、重配显卡或纹理尺寸变化时分配。交换链用预乘透明色，保留原有文字保护。
            internal MotionPipeline(WallpaperSurface owner,int w,int h) {
                Width=w;Height=h;
                IntPtr dev=owner.device;ctx=owner.context;
                IntPtr factory=IntPtr.Zero;
                try {
                    factory=owner.DeviceFactory();
                    var desc=new SwapDesc{Width=(uint)w,Height=(uint)h,Format=BGRA,Samples=1,
                        Usage=32,Buffers=2,Scaling=0,Effect=3,Alpha=Premultiplied};
                    Check(Method<MakeChain>(factory,24)(factory,dev,ref desc,IntPtr.Zero,out chain));
                    Guid id=TextureId;
                    Check(Method<GetBuffer>(chain,9)(chain,0,ref id,out output));
                    Check(Method<MakeView>(dev,9)(dev,output,IntPtr.Zero,out view));
                    var tex=new ImageDesc{W=(uint)w,H=(uint)h,Mips=1,ArraySize=1,Format=BGRA,Samples=1,Bind=8};
                    Check(Method<MakeTexture>(dev,5)(dev,ref tex,IntPtr.Zero,out paper));
                    Check(Method<MakeView>(dev,7)(dev,paper,IntPtr.Zero,out resource));
                    var buffer=new BufferDesc{Size=(uint)Marshal.SizeOf(typeof(Uniforms)),Bind=4};
                    Check(Method<MakeBuffer>(dev,3)(dev,ref buffer,IntPtr.Zero,out constants));
                    vertex=Shader(dev,"Motion.vs",12);
                    pixel=Shader(dev,"Motion.ps",15);
                    Method<SetTopology>(ctx,24)(ctx,4);
                    Method<BindShader>(ctx,11)(ctx,vertex,IntPtr.Zero,0);
                    Method<BindShader>(ctx,9)(ctx,pixel,IntPtr.Zero,0);
                    Method<BindResources>(ctx,8)(ctx,0,1,ref resource);
                    Method<BindResources>(ctx,16)(ctx,0,1,ref constants);
                    var viewport=new Viewport{Width=w,Height=h,MaxZ=1};
                    Method<SetView>(ctx,44)(ctx,1,ref viewport);
                    targets=Method<BindTargets>(ctx,33);
                    update=Method<UpdateSky>(ctx,48);
                    draw=Method<DrawTriangle>(ctx,13);
                    present=Method<PresentFrame>(chain,8);
                }catch{Dispose();throw;}
                finally{Free(ref factory);}
            }

            // 换图时才从 CPU 上传一次底图，动画每帧只传 48 字节参数。
            internal void UploadPaper(Bitmap image) {
                var data=image.LockBits(new Rectangle(0,0,Width,Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try {
                    if(data.Stride<checked(4*Width))throw new InvalidDataException("动效底图行宽异常。");
                    Method<UploadData>(ctx,48)(ctx,paper,0,IntPtr.Zero,data.Scan0,(uint)data.Stride,0);
                }finally{image.UnlockBits(data);}
            }

            // 仅独立测试程序集实现此方法。C# 会在正式构建中移除声明及调用。
            partial void TestFrame();

            // 使用实际时间推进相位。显卡队列繁忙时跳帧，不等待，不补帧，也不占用宿主的渲染线程。
            internal bool Draw(MotionProfile profile,double seconds) {
                double target=(double)Width/Height;
                double aspect=profile.Aspect>0?profile.Aspect:target;
                float cropX=(float)Math.Min(1,target/aspect),cropY=(float)Math.Min(1,aspect/target);
                var values=new Uniforms{Seconds=(float)seconds,Gain=Math.Max(0,Math.Min(100,profile.Amount))*.014f,
                    Effect=profile.Scene,Paper=profile.Picture,Width=Width,Height=Height,Dark=profile.Dark?1:0,
                    OriginX=.5f*(1-cropX),OriginY=.28f*(1-cropY),CropX=cropX,CropY=cropY};
                update(ctx,constants,0,IntPtr.Zero,ref values,0,0);
                targets(ctx,1,ref view,IntPtr.Zero);
                draw(ctx,3,0);
                TestFrame();
                int hr=present(chain,0,8); // DXGI_PRESENT_DO_NOT_WAIT
                if(hr==unchecked((int)0x887A000A)||hr==0x087A0001){Dropped++;return false;}
                Check(hr);
                Presented++;return true;
            }

            // 清掉 GPU 上下文持有的绑定引用，再释放自有交换链，切回性能模式不遗留动画对象。
            public void Dispose() {
                if(disposed)return;
                disposed=true;
                if(ctx!=IntPtr.Zero) {
                    IntPtr nil=IntPtr.Zero;
                    Method<BindTargets>(ctx,33)(ctx,0,ref nil,IntPtr.Zero);
                    Method<BindResources>(ctx,8)(ctx,0,1,ref nil);
                    Method<BindResources>(ctx,16)(ctx,0,1,ref nil);
                    Method<BindShader>(ctx,11)(ctx,IntPtr.Zero,IntPtr.Zero,0);
                    Method<BindShader>(ctx,9)(ctx,IntPtr.Zero,IntPtr.Zero,0);
                }
                Free(ref constants);Free(ref pixel);Free(ref vertex);Free(ref resource);
                Free(ref paper);Free(ref view);Free(ref output);Free(ref chain);
            }
        }
    }
}
