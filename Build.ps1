# 使用 Windows 自带的 .NET Framework 工具离线编译，无须下载任何模块。
$ErrorActionPreference = "Stop"
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$output = Join-Path $PSScriptRoot 'build'
[void][System.IO.Directory]::CreateDirectory($output)
Push-Location $PSScriptRoot
try {
    # 独立生成花朵图标，图标工具本身不会打包到发行版。
    & $compiler /nologo /codepage:65001 /t:exe /r:System.Drawing.dll /out:build\MakeIcon.exe src\MakeIcon.cs
    if ($LASTEXITCODE -ne 0) { throw 'Icon compiler failed.' }
    & .\build\MakeIcon.exe 'build\Flower.ico'
    if ($LASTEXITCODE -ne 0) { throw 'Icon build failed.' }

    # 本地编译并内嵌动效，用户无需安装着色器工具。
    & .\CompileMotion.ps1
    # 编译正式应用，所有资源包括画作、界面与图标均嵌入同一个可执行文件。
    $refs = @("/r:$framework\WPF\WindowsBase.dll","/r:$framework\WPF\PresentationCore.dll",
       "/r:$framework\WPF\PresentationFramework.dll","/r:System.Drawing.dll","/r:System.Xaml.dll",
       "/r:System.Runtime.Serialization.dll","/r:System.Windows.Forms.dll","/r:System.Xml.dll")
    # 将只读样式资源内嵌，不加载本地任意脚本或外部主题文件。
    $assets = @('/resource:src\Panel.xaml,Panel.xaml','/resource:src\Launcher.xaml,Launcher.xaml','/resource:src\Workspace.css,Workspace.css','/resource:build\Flower.ico,Flower.ico')
    $assets += @('/resource:build\Motion.vs,Motion.vs','/resource:build\Motion.ps,Motion.ps')
    foreach($scene in 1,2,3){$assets+="/resource:build\Preview$scene.ps,Preview$scene.ps"}
    foreach ($item in @('Blossom','Ink','Cosmos','Jade','Aurora','Glacier','IceLake','Alpenglow')) {
        $assets += "/resource:art\$item.png,$item.png"
    }
    # 嵌入馆藏作品的公开 JPEG。花境运行时无需访问互联网。
    foreach ($item in @('Almond','Starry','Wheat','Irises','Rhone')) {
        $assets += "/resource:art\$item.jpg,$item.jpg"
    }
    $source = @('src\App.cs','src\Options.cs','src\Art.cs','src\Clarity.cs','src\Overlay.cs','src\WallpaperSurface.cs','src\Palette.cs',
        'src\GraphicsAdapter.cs','src\MotionSurface.cs','src\MotionPanel.cs','src\MotionPreview.cs','src\Launcher.cs','src\LaunchGallery.cs',
        'src\Studio.cs','src\CurrentWindow.cs','src\LayerTheme.cs','src\LayerSession.cs','src\StyleChannel.cs','src\ThemeLaunch.cs')
    & $compiler /nologo /codepage:65001 /optimize+ /unsafe /langversion:5 /platform:x64 /t:winexe /out:build\Huajing.exe /win32manifest:src\App.manifest /win32icon:build\Flower.ico @refs @assets @source
    if ($LASTEXITCODE -ne 0) { throw 'Panel compilation failed.' }
    Get-Item -LiteralPath 'build\Huajing.exe' | Select-Object Name,Length,LastWriteTime
} finally {
    # 恢复调用方的目录，防止后续命令误写。
    Pop-Location
}
