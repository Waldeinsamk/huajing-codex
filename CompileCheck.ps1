# 仅编译测试程序。使用 Windows 自带的 .NET Framework 编译器，不启动任何界面。
$ErrorActionPreference = 'Stop'
# 在测试副本中将目标限制为本进程的窗体，不读取其他进程的身份或窗口内容。
$source = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot 'src\Overlay.cs')
$entry = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot 'LayerCheck.cs')
$match = [regex]'(?ms)^        private static bool IsDesktopClient\(IntPtr hwnd,uint pid\)\s*\{.*?^        private static IntPtr FindDesktopClient\(\)\s*\{.*?^        \}'
if ($match.Matches($source).Count -ne 1) {
    throw 'Overlay source changed. Review the test isolation guard before rebuilding.'
}
$source = $match.Replace($source, @'
        private static bool IsDesktopClient(IntPtr hwnd,uint pid)
        {
            return hwnd != IntPtr.Zero && hwnd == LayerCheck.Host;
        }
        private static IntPtr FindDesktopClient() { return LayerCheck.Host; }
        internal IntPtr TestLayer { get { return layer; } }
'@)
# 测试身份限定到本进程，不替换生产版的层级、位置、焦点、图层代码。
if ($source.Contains('OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION') -or $source.Contains('Process.GetProcessesByName(') -or !$source.Contains('hwnd == LayerCheck.Host')) {
    throw 'Missing test guard.'
}

# 用于模拟 DWM 将测试窗切到其他虚拟桌面的状态，避免切换用户实际桌面。
$probe = 'DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, 4)'
if (!$source.Contains($probe)) { throw 'Missing cloaking check.' }
$source = $source.Replace($probe, '(hwnd == LayerCheck.Host && LayerCheck.OtherDesktop ? LayerCheck.Clipped(out cloaked) : ' + $probe + ')')

# 将隔离测试副本仅写入临时构建目录，避开不同 PowerShell 版本的脚本编码差异。
$build = Join-Path $PSScriptRoot 'build'
[void][System.IO.Directory]::CreateDirectory($build)
$testCopy = Join-Path $build 'Overlay.Test.cs'
[System.IO.File]::WriteAllText($testCopy, $source, [System.Text.Encoding]::UTF8)
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
# 编译测试所需的内嵌动效，避免加载程序目录下的任意图形文件。
& "$PSScriptRoot\CompileMotion.ps1"
$src=Join-Path $PSScriptRoot 'src'
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /langversion:5 "/win32manifest:$PSScriptRoot\src\App.manifest" /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$build\LayerCheck.exe" $testCopy "$PSScriptRoot\src\WallpaperSurface.cs" "$PSScriptRoot\LayerCheck.cs" "$src\GraphicsAdapter.cs" "$src\MotionSurface.cs" "/resource:$build\Motion.vs,Motion.vs" "/resource:$build\Motion.ps,Motion.ps"
if ($LASTEXITCODE -ne 0) { throw 'LayerCheck compilation failed.' }
