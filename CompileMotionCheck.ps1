# 构建无窗口的显卡像素测试。仅使用内置的冰湖和雪山，无网络、无宿主应用。
$ErrorActionPreference='Stop'
& "$PSScriptRoot\CompileMotion.ps1"
Push-Location $PSScriptRoot
try {
    $fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $inputs=@('src\WallpaperSurface.cs','src\GraphicsAdapter.cs','src\MotionSurface.cs','src\Art.cs','src\Clarity.cs','MotionCheck.cs')
    $refs=@('/r:System.Drawing.dll','/r:System.Xaml.dll',"/r:$fw\WPF\WindowsBase.dll","/r:$fw\WPF\PresentationCore.dll")
    $embedded=@('/resource:build\Motion.vs,Motion.vs','/resource:build\Motion.ps,Motion.ps','/resource:art\IceLake.png,IceLake.png','/resource:art\Aurora.png,Aurora.png')
    & "$fw\csc.exe" /nologo /optimize+ /codepage:65001 /platform:x64 /langversion:5 /unsafe /target:exe /out:build\MotionCheck.exe @refs @embedded @inputs
    if($LASTEXITCODE){throw 'Motion check compilation failed'}
}finally{Pop-Location}
