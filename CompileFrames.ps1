# 编译独立帧间隔测试。先生成仅可指向测试窗口的 Overlay 副本，正式程序不带计时代码。
$ErrorActionPreference='Stop'
& "$PSScriptRoot\CompileCheck.ps1"
$build=Join-Path $PSScriptRoot 'build'
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $framework 'csc.exe'
$src=Join-Path $PSScriptRoot 'src'
$isolated=Join-Path $build 'Overlay.Test.cs'
$code=Get-Content -LiteralPath $isolated -Encoding UTF8 -Raw
if(!$code.Contains('hwnd == LayerCheck.Host') -or $code.Contains('Process.GetProcessesByName(')){throw 'Testing guard missing'}
# 只嵌入固定的冰湖样图，测试支持同一张纹理的三组对照。
& $compiler /nologo /optimize+ /codepage:65001 /platform:x64 /unsafe /langversion:5 /target:exe "/out:$build\FrameCheck.exe" "/win32manifest:$src\App.manifest" /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll "/r:$framework\WPF\WindowsBase.dll" "/r:$framework\WPF\PresentationCore.dll" "/resource:$PSScriptRoot\art\IceLake.png,IceLake.png" $isolated "$src\Art.cs" "$src\Clarity.cs" "$src\WallpaperSurface.cs" "$PSScriptRoot\FlipSample.cs" "$PSScriptRoot\FrameCheck.cs" "$src\GraphicsAdapter.cs" "$src\MotionSurface.cs" "/resource:$build\Motion.vs,Motion.vs" "/resource:$build\Motion.ps,Motion.ps"
if($LASTEXITCODE){throw 'Frame check compilation failed'}
