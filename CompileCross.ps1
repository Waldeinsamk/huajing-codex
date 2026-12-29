# 跨进程回归测试只编译现有的隔离副本，不启动任何窗口或修改正式程序。
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot 'build'
$testCopy = Join-Path $build 'Overlay.Test.cs'
if (!(Test-Path -LiteralPath $testCopy)) { throw 'Run CompileCheck.ps1 first.' }

# 仅允许测试宿主句柄，防止误用实际的程序查找逻辑。
$source = Get-Content -Raw -Encoding UTF8 -LiteralPath $testCopy
if (!$source.Contains('hwnd == LayerCheck.Host') -or !$source.Contains('return LayerCheck.Host;') -or $source.Contains('Process.GetProcessesByName(')) {
    throw 'CrossCheck requires the isolated Overlay.Test.cs from CompileCheck.ps1.'
}
if ((Get-Item -LiteralPath $testCopy).LastWriteTimeUtc -lt (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'src\Overlay.cs')).LastWriteTimeUtc) {
    throw 'Rebuild the isolated copy with CompileCheck.ps1 after modifying Overlay.cs.'
}

# 采用与正式版相同的清单、框架位数与语言版本，测试程序不包含任何用户数据。
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src=Join-Path $PSScriptRoot 'src'
& $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /langversion:5 "/win32manifest:$PSScriptRoot\src\App.manifest" /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$build\CrossCheck.exe" $testCopy "$PSScriptRoot\src\WallpaperSurface.cs" "$PSScriptRoot\CrossCheck.cs" "$src\GraphicsAdapter.cs" "$src\MotionSurface.cs" "/resource:$build\Motion.vs,Motion.vs" "/resource:$build\Motion.ps,Motion.ps"
if ($LASTEXITCODE -ne 0) { throw 'CrossCheck compilation failed.' }
