# 从相同源码编译测试版，在独立临时文件里验证面板和图像资源。
$ErrorActionPreference="Stop"
. "$PSScriptRoot\Build.ps1"
Push-Location $PSScriptRoot
try {
    & $compiler /nologo /codepage:65001 /optimize+ /unsafe /langversion:5 /platform:x64 /t:exe /main:Huajing.Verify /out:build\Verify.exe /r:System.Web.Extensions.dll @refs @assets @source Verify.cs
    if ($LASTEXITCODE -ne 0) { throw "Test build failed." }
    & .\build\Verify.exe
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
} finally {
    # 保护调用方当前目录。
    Pop-Location
}
