// 仅在构建时运行。用 Windows 自带的 HLSL 编译器处理仓库中的固定着色器，运行时只读内嵌字节码。
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

namespace Huajing {
    internal static class CompileMotion {
        [DllImport("d3dcompiler_47.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int D3DCompile(byte[] source,UIntPtr length,string name,IntPtr macros,IntPtr include,
            string entry,string target,uint flags,uint flags2,out IntPtr compiled,out IntPtr diagnostics);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobData(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate UIntPtr BlobLength(IntPtr self);

        // ID3DBlob 的缓冲区在 COM 对象释放前复制完毕。源文件不接受外部 include。
        static byte[] Copy(IntPtr blob) {
            var vt=Marshal.ReadIntPtr(blob);
            var data=(BlobData)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt,3*IntPtr.Size),typeof(BlobData));
            var length=(BlobLength)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt,4*IntPtr.Size),typeof(BlobLength));
            byte[] result=new byte[checked((int)length(blob).ToUInt64())];
            Marshal.Copy(data(blob),result,0,result.Length);
            return result;
        }
        static void Build(byte[] source,string entry,string profile,string file) {
            IntPtr bytes=IntPtr.Zero,log=IntPtr.Zero;
            try {
                // WPF 的旧式采样器要求 Shader Model 3 语法。Direct3D 11 部分始终启用严格检查。
                uint flags=(1u<<15)|(1u<<18);
                if(profile!="ps_3_0")flags|=1u<<11;
                int result=D3DCompile(source,(UIntPtr)source.Length,"Motion.hlsl",IntPtr.Zero,IntPtr.Zero,entry,profile,
                    flags,0,out bytes,out log);
                if(log!=IntPtr.Zero)Console.Error.WriteLine(Encoding.UTF8.GetString(Copy(log)).TrimEnd('\0'));
                Marshal.ThrowExceptionForHR(result);
                File.WriteAllBytes(file,Copy(bytes));
            }finally{
                if(bytes!=IntPtr.Zero)Marshal.Release(bytes);
                if(log!=IntPtr.Zero)Marshal.Release(log);
            }
        }
        // 主程序和独立测帧程序内嵌同一对字节码。
        static void Main() {
            byte[] source=Encoding.UTF8.GetBytes(File.ReadAllText(@"src\Motion.hlsl",Encoding.UTF8));
            Build(source,"Screen","vs_4_0",@"build\Motion.vs");
            Build(source,"Weather","ps_4_0",@"build\Motion.ps");
            // WPF 面板按场景单独编译轻量预览，收起时不运行。
            for(int effect=1;effect<=3;effect++) {
                string preset="#define PREVIEW_FX "+effect+"\n"+Encoding.UTF8.GetString(source);
                Build(Encoding.UTF8.GetBytes(preset),"Weather","ps_3_0",@"build\Preview"+effect+".ps");
            }
        }
    }
}
