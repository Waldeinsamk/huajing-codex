# 花境 · Huajing

为 Windows 版 Codex 提供静态壁纸和独立的中文设置面板。切换壁纸时，当前窗口、对话和输入位置保持不变。

**2.5.1** · Windows x64 · .NET Framework 4.8 · C# / WPF

[下载 Windows 便携版](https://github.com/Waldeinsamk/huajing-codex/releases/download/v2.5.1/Huajing-2.5.1-windows-x64.zip) · [版本说明](https://github.com/Waldeinsamk/huajing-codex/releases/tag/v2.5.1) · [SHA-256 校验文件](https://github.com/Waldeinsamk/huajing-codex/releases/download/v2.5.1/Huajing-2.5.1-windows-x64.zip.sha256)

**本次更新**　上下文已用量显示为绿色进度弧，剩余额度显示为蓝色进度弧。两种主题都强化了底环和进度的对比，保留原生低额度提醒、分段显示及悬停提示。

![极简壁纸设置面板，示例内容来自离线测试](极简壁纸设置.png)

## 下载与使用

在本仓库的 **Releases** 中下载 `Huajing-2.5.1-windows-x64.zip`，解压后运行 `花境.exe`。请把 `花境一键切换.exe` 和主程序留在同一目录。

| 入口 | 使用方式 |
| --- | --- |
| 普通叠加 | 在已打开的 Codex 窗口上显示壁纸。可以打开「全区清晰」来增强文字对比度 |
| 透明启动 | 保存工作并完全退出 Codex，再点花境右下角的「透明启动」。每个工作区只显示一张底图，正文共用半透明底色 |
| 一键切换 | 点击缩略图、使用托盘菜单，或给配套切换器的桌面快捷方式设置 **Ctrl + Alt + J** |
| 暂停与恢复 | 使用花境右上角的开关，或重新选择壁纸 |

极简分层移除了毛玻璃、渐变和逐条消息的装饰层，保留阅读衬底、输入框、选中文字和「查看变更」按钮的对比度。内置 13 幅壁纸，包括极光雪山、星月夜、盛开的杏花等，也可以选用本地图片。

## 运行方式与隐私

这是独立的本地工具，适配 Microsoft Store 版 Codex。分层功能通过新启动进程继承的高权限匿名调试管道写入内嵌样式并核对加载状态。它使用独立的客户端配置，首次使用可能需要登录。普通叠加不需要此通道。

花境不开放网络调试端口，不截屏，不请求聊天正文或登录凭据。请通过菜单正常退出 Codex，避免强制结束维持管道的辅助进程。客户端版本变化可能影响部分样式。

## 从源码构建

macOS 用户可参考 [macOS 普通叠加模式（实验性）](macos/README.md)，用 Swift 在本机构建独立的壁纸工具。

在 Windows x64 的 PowerShell 7 中，从仓库根目录运行以下命令。编译使用本机的 .NET Framework 工具，主程序与切换器会一起输出到 `build/portable`。

```powershell
# 编译主程序，运行本地测试并导出固定样例。
.\Verify.ps1
# 按本次主程序的校验值生成配套切换器。
.\BuildSwitch.ps1
# 在独立的测试信号上验证快捷换图，不操作运行中的 Codex。
.\build\SwitchCheck.exe
```

[使用与升级说明](花境使用说明.md) · [开发与验证说明](开发说明.md) · [壁纸来源与生成记录](Artwork.md)

下载后可在浏览器中打开 `文字与按钮预览.html`，查看完全离线的长对话、代码和选区样例。
