# 单独编译一键切换器。仅在同目录的花境主程序通过文件核对后，才可以从未运行状态启动主程序。
param([string]$ManagerPath=(Join-Path $PSScriptRoot 'build\Huajing.exe'))
$ErrorActionPreference='Stop'
$build=Join-Path $PSScriptRoot 'build'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$manager=(Resolve-Path -LiteralPath $ManagerPath).Path
$hash=(Get-FileHash -LiteralPath $manager -Algorithm SHA256).Hash
if($hash -notmatch '^[0-9A-F]{64}$'){throw 'Missing Huajing application.'}
# 构建时写入可信主程序指纹，不需要运行时联网获取或下载文件。
[IO.File]::WriteAllText((Join-Path $build 'Trusted.cs'),"// 仅匹配本次构建的花境主程序。"+[Environment]::NewLine+'namespace Huajing { internal static class Trusted {internal const string Manager="'+$hash+'";} }',[Text.Encoding]::UTF8)
$common=@('/nologo','/codepage:65001','/optimize+','/platform:x64','/langversion:5',"/win32manifest:$PSScriptRoot\src\App.manifest",'/r:System.Windows.Forms.dll','/r:System.Drawing.dll',"$PSScriptRoot\src\QuickSwitch.cs","$build\Trusted.cs")
& $compiler /target:winexe "/win32icon:$build\Flower.ico" "/out:$build\QuickSwitch.exe" @common
if($LASTEXITCODE -ne 0){throw 'Unable to compile switcher.'}
# 用本地临时计数信号验证快捷入口，不操作实际窗口。
if(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'SwitchCheck.cs')) {
    & $compiler /define:HJ_SWITCH_FIXTURE /target:exe /main:Huajing.WindowTest "/out:$build\SwitchCheck.exe" @common "$PSScriptRoot\SwitchCheck.cs"
    if($LASTEXITCODE -ne 0){throw 'Unable to compile switch test.'}
}
# 将本次构建的一对可执行文件复制到可携带文件夹，不更改桌面或已运行的程序。
$pair=Join-Path $build 'portable'
[void][IO.Directory]::CreateDirectory($pair)
Copy-Item -LiteralPath $manager -Destination (Join-Path $pair '花境.exe') -Force
Copy-Item -LiteralPath (Join-Path $build 'QuickSwitch.exe') -Destination (Join-Path $pair '花境一键切换.exe') -Force
Get-ChildItem -LiteralPath $pair | Select-Object Name,Length
