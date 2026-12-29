# 在测试目录里生成示例程序。它与花境共用着色器，不会启动实际客户端或读取桌面。
[CmdletBinding()]
param([switch]$Render)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $root 'Build.ps1')
Push-Location $root
try{
    # 独立的演示入口使用无窗口的测试交换链。只有此工具包含读回固定样例纹理的代码。
    & $compiler /nologo /codepage:65001 /optimize+ /unsafe /langversion:5 /platform:x64 /t:exe /main:Huajing.Showcase /out:build\Showcase.exe @refs @assets @source MotionCheck.cs demo\Showcase.cs
    if($LASTEXITCODE){throw 'Showcase compilation failed'}
    & .\build\Showcase.exe
    if($LASTEXITCODE){throw 'Fixed scene validation failed'}
    if($Render){
        # 仅生成视频与动图时需要 FFmpeg 和支持二进制原生管道的 PowerShell 7.4 以上版本。
        if($PSVersionTable.PSVersion -lt [version]'7.4'){throw 'Use PowerShell 7.4 or later'}
        $ffmpeg=(Get-Command ffmpeg.exe -CommandType Application -ErrorAction Stop).Source
        # 不覆盖已有成品。无损原始帧直接传给编码器，不生成桌面录像或大体积中间文件。
        & .\build\Showcase.exe --video | & $ffmpeg -hide_banner -v error -n -f rawvideo -pix_fmt bgra -s 1920x1080 -r 30 -i pipe:0 -an -c:v libx264 -preset medium -threads 4 -crf 15 -pix_fmt yuv420p -movflags +faststart .\build\Huajing-2.9.1-demo.mp4
        if($LASTEXITCODE){throw 'Video export failed'}
        # 单独生成八秒启动页演示，裁切至花境自己的内存画布，固定示例不包含桌面截图。
        & .\build\Showcase.exe --gallery | & $ffmpeg -hide_banner -v error -n -f rawvideo -pix_fmt bgra -s 1920x1080 -r 12 -i pipe:0 -an -vf 'crop=1346:966:287:57,scale=898:644:flags=lanczos,format=bgr0' -c:v ffv1 -threads 3 .\build\gallery-lossless.mkv
        if($LASTEXITCODE){throw 'Gallery rendering failed'}
        & $ffmpeg -hide_banner -v error -n -i .\build\gallery-lossless.mkv -vf 'palettegen=stats_mode=full' -frames:v 1 -update 1 .\build\gallery-palette.png
        if($LASTEXITCODE){throw 'Gallery palette failed'}
        & $ffmpeg -hide_banner -v error -n -i .\build\gallery-lossless.mkv -i .\build\gallery-palette.png -filter_complex '[0:v][1:v]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle' -gifflags +transdiff+offsetting -loop 0 .\build\huajing-gallery.gif
        if($LASTEXITCODE){throw 'Gallery export failed'}
        # 从同一着色器获取三段风景，先无损缩小，再各取四秒，避免全画面转场影响 GIF 体积。
        & .\build\Showcase.exe --loop | & $ffmpeg -hide_banner -v error -n -f rawvideo -pix_fmt bgra -s 1920x1080 -r 15 -i pipe:0 -an -vf 'scale=960:540:flags=lanczos,format=bgr0' -c:v ffv1 -threads 3 .\build\loop-lossless.mkv
        if($LASTEXITCODE){throw 'Loop rendering failed'}
        $filter='select=lte(mod(t\,5)\,3.95),setpts=N/15/TB,fps=10,scale=832:468:flags=lanczos'
        & $ffmpeg -hide_banner -v error -n -i .\build\loop-lossless.mkv -vf "$filter,palettegen=max_colors=160:reserve_transparent=1:stats_mode=full" -frames:v 1 -update 1 .\build\loop-palette.png
        if($LASTEXITCODE){throw 'Palette generation failed'}
        & $ffmpeg -hide_banner -v error -n -i .\build\loop-lossless.mkv -i .\build\loop-palette.png -filter_complex "[0:v]$filter[rgb];[rgb][1:v]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle" -gifflags +transdiff+offsetting -loop 0 .\build\huajing-motion.gif
        if($LASTEXITCODE){throw 'GIF export failed'}
    }
}finally{Pop-Location}
