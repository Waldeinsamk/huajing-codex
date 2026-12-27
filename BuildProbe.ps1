# 只编译空白配置的隔离测试工具，不启动应用，也不复制身份数据。
[void][System.IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'theme\test'))
# 编译隔离测试版本。它不会复制真实配置，不会读取真实窗口内容。
$ErrorActionPreference='Stop'
. "$PSScriptRoot\Build.ps1"
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /codepage:65001 /optimize+ /unsafe /langversion:5 /platform:x64 /t:exe /define:HJ_SANDBOX_TEST /main:Huajing.LayerProbe /out:theme\test\LayerProbe.exe @refs @assets @source theme\LayerProbe.cs
    if ($LASTEXITCODE -ne 0) { throw 'Theme check compilation failed.' }
} finally { Pop-Location }
