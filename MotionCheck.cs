// 隔离的像素测试。只用固定的两幅内置风景和程序自己创建的无窗口交换链。
// 测试从不访问桌面、外部窗口或用户设置，正式应用不包含此文件。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Huajing {
    internal sealed partial class WallpaperSurface {
        sealed partial class MotionPipeline {
            [StructLayout(LayoutKind.Sequential)] struct Mapped {public IntPtr Bytes;public uint Pitch,Slice;}
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResource(IntPtr ctx,IntPtr dst,IntPtr src);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MapImage(IntPtr ctx,IntPtr texture,uint index,uint mode,uint flags,out Mapped map);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UnmapImage(IntPtr ctx,IntPtr texture,uint index);
            internal IntPtr Staging;
            internal byte[] TestPixels;

            // 只拷贝当前测试程序刚刚绘制的私有纹理，逐行跳过硬件填充。
            partial void TestFrame() {
                Method<CopyResource>(ctx,47)(ctx,Staging,output);
                Mapped map;
                Check(Method<MapImage>(ctx,14)(ctx,Staging,0,1,0,out map));
                try {
                    if(map.Pitch<(uint)(Width*4))throw new Exception("Invalid fixture stride");
                    for(int y=0;y<Height;y++)
                        Marshal.Copy(IntPtr.Add(map.Bytes,checked(y*(int)map.Pitch)),TestPixels,y*Width*4,Width*4);
                }finally{Method<UnmapImage>(ctx,15)(ctx,Staging,0);}
            }
            internal void Prepare(IntPtr dev) {
                var d=new ImageDesc{W=(uint)Width,H=(uint)Height,Mips=1,ArraySize=1,Format=BGRA,Samples=1,Usage=3,Cpu=0x20000};
                Check(Method<MakeTexture>(dev,5)(dev,ref d,IntPtr.Zero,out Staging));
                TestPixels=new byte[checked(Width*Height*4)];
            }
        }

        // 不需要宿主、窗口或 DirectComposition 目标，直接验证默认为何种显卡和高性能请求的实际结果。
        WallpaperSurface(bool fast) {
            IntPtr adapter=IntPtr.Zero,dx=IntPtr.Zero;
            try {
                if(fast)adapter=PreferredAdapter();
                uint level;
                Check(D3D11CreateDevice(adapter,fast?0u:1u,IntPtr.Zero,32,IntPtr.Zero,0,7,out device,out level,out context));
                dx=Query(device,DeviceId);IdentifyDevice(dx);
            } catch {Dispose();throw;}
            finally{Free(ref dx);Free(ref adapter);}
        }
        static byte[] Pixels(Bitmap image) {
            byte[] data=new byte[image.Width*image.Height*4];
            var ptr=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try{
                for(int y=0;y<image.Height;y++)Marshal.Copy(IntPtr.Add(ptr.Scan0,ptr.Stride*y),data,y*image.Width*4,image.Width*4);
            }finally{image.UnlockBits(ptr);}
            return data;
        }
        // 预览只合成到固定的模拟底色上。绝不会取实际主题或聊天内容。
        static void Preview(string path,int w,int h,byte[] frame,bool dark) {
            using(var layer=new Bitmap(w,h,PixelFormat.Format32bppPArgb))
            using(var screen=new Bitmap(w,h,PixelFormat.Format32bppRgb)){
                var data=layer.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                try{for(int y=0;y<h;y++)Marshal.Copy(frame,y*w*4,IntPtr.Add(data.Scan0,y*data.Stride),w*4);}
                finally{layer.UnlockBits(data);}
                using(var g=Graphics.FromImage(screen)){
                    g.Clear(dark?Color.FromArgb(24,27,33):Color.White);
                    g.DrawImageUnscaled(layer,0,0);
                }
                screen.Save(path,ImageFormat.Png);
            }
        }

        // 逐像素验证零强度等价、动态帧变化、预乘合法、深浅主题和分屏后的透明度一致。
        void VerifyScene(int w,int h,int index,int effect,bool dark,string path,bool export) {
            using(var art=new Art(index,""))
            using(var image=Clarity.Render(art,w,h,100,0,0,false,dark,2,true))
            using(var pipe=new MotionPipeline(this,w,h)) {
                byte[] data=Pixels(image);
                var p=new MotionProfile{Enabled=true,Fast=true,Picture=index,Dark=dark,Style=effect,Amount=0,Rate=24,Aspect=art.Ratio};
                pipe.Prepare(device);
                try {
                    pipe.UploadPaper(image);
                    pipe.Draw(p,0);
                    for(int i=0;i<data.Length;i++)if(pipe.TestPixels[i]!=data[i])throw new Exception("Zero gain changed pixel "+i);
                    p.Amount=76;
                    pipe.Draw(p,.5);
                    byte[] start=(byte[])pipe.TestPixels.Clone();
                    pipe.Draw(p,6.2);
                    int changes=0,peak=0;
                    for(int i=0;i<data.Length;i+=4){
                        int alpha=data[i+3],difference=0;
                        if(start[i+3]!=alpha||pipe.TestPixels[i+3]!=alpha)throw new Exception("Alpha changed");
                        for(int c=0;c<3;c++){
                            if(start[i+c]>alpha||pipe.TestPixels[i+c]>alpha)throw new Exception("Invalid premultiplication");
                            difference+=Math.Abs((int)start[i+c]-pipe.TestPixels[i+c]);
                        }
                        if(difference>=4)changes++;
                        peak=Math.Max(peak,difference);
                    }
                    if(changes<Math.Max(10,w*h/2500)||peak<8)throw new Exception("Effect too faint");
                    Console.WriteLine("Image={0} scene={1} dark={2} {3}x{4} changed={5:P2} maxRGBdelta={6}",index,p.Scene,dark,w,h,(double)changes/(w*h),peak);
                    if(export) {
                        string stem=Path.Combine(path,index+"-"+p.Scene+"-"+w+"-"+(dark?"night":"day"));
                        Preview(stem+"-a.png",w,h,start,dark);
                        Preview(stem+"-b.png",w,h,pipe.TestPixels,dark);
                    }
                }finally{Free(ref pipe.Staging);}
            }
        }

        [STAThread] static int Main(string[] args) {
            try {
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"motion-test");
                Directory.CreateDirectory(folder);
                foreach(bool fast in new[]{false,true}){
                    using(var d=new WallpaperSurface(fast)){
                        Console.WriteLine("Fast={0} adapter={1} LUID={2}",fast,d.AdapterName,d.AdapterLuid);
                        d.VerifyScene(1280,720,12,0,true,folder,fast);
                        d.VerifyScene(640,840,12,0,true,folder,fast);
                        d.VerifyScene(960,540,10,0,true,folder,fast);
                        d.VerifyScene(960,540,12,1,false,folder,fast);
                        d.VerifyScene(960,540,12,2,true,folder,fast);
                        d.VerifyScene(960,540,12,3,true,folder,fast);
                    }
                }
                Console.WriteLine("Motion pixel checks passed.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
