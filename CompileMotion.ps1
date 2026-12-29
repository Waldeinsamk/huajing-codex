# 把固定的图形程序编译到本地构建目录。可独立为帧间隔测试编译，无需安装 SDK。
$ErrorActionPreference='Stop'
$motionCompiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
[void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'build'))
Push-Location $PSScriptRoot
try {
    & $motionCompiler /nologo /optimize+ /codepage:65001 /platform:x64 /t:exe /out:build\CompileMotion.exe src\CompileMotion.cs
    if($LASTEXITCODE){throw 'Unable to build the shader compiler'}
    & .\build\CompileMotion.exe
    if($LASTEXITCODE){throw 'HLSL compilation failed'}
} finally { Pop-Location }
