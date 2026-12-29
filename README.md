# 花境 · Huajing

让极光掠过冰湖，让雪落在山脊上。花境为 Windows 版 Codex 提供全窗口壁纸，在独立的中文面板里点一下，就能更换当前窗口的风景。

**2.8.0** · Windows x64 · .NET Framework 4.8 · C# / WPF

[下载 Windows 便携包](https://github.com/Waldeinsamk/huajing-codex/releases/download/v2.8.0/Huajing-2.8.0-windows-x64.zip) · [观看 26 秒高清演示](https://github.com/Waldeinsamk/huajing-codex/releases/download/v2.8.0/Huajing-2.8.0-demo.mp4) · [版本说明](https://github.com/Waldeinsamk/huajing-codex/releases/tag/v2.8.0) · [SHA-256 校验文件](https://github.com/Waldeinsamk/huajing-codex/releases/download/v2.8.0/Huajing-2.8.0-windows-x64.zip.sha256)

[![花境动态演示，静夜冰湖的极光与倒影、晨曦冰川的飘雪和梵高《星月夜》的星光](demo/huajing-motion.gif)](https://github.com/Waldeinsamk/huajing-codex/releases/download/v2.8.0/Huajing-2.8.0-demo.mp4)

动图使用花境的内置壁纸、实际着色器和固定工作区示例生成。高清演示的后半段展示了如何在设置面板切换模式。

## 让壁纸动起来

普通启动 Codex，打开花境，在预览上方选择 **动态模式**。试试「静夜冰湖」，天空的极光和水中倒影会一起变化。想安静阅读时，点 **性能模式** 即可恢复静态壁纸。也可以在托盘右键菜单里切换。

| 动效设置 | 可选内容 |
| --- | --- |
| 画面效果 | 随壁纸、极光、飘雪、星光。静夜冰湖和极光雪山带水面倒影 |
| 动效强度 | 单独调节光线和粒子，保留原有壁纸浓度与文字保护 |
| 帧率上限 | 默认 15 FPS，可选 24 或 30 FPS。切到其他应用时降至最多 8 FPS，最小化后停止动画 |
| 渲染显卡 | 优先使用高性能显卡，也可以选系统默认。状态栏显示实际设备，不修改系统图形偏好 |

<details>
<summary>查看动效设置面板</summary>

![花境动效设置面板，右侧可调整效果、强度、帧率和显卡](动态模式设置.png)

</details>

## 下载与使用

完整解压 Windows x64 便携包后运行 `花境.exe`。请把 `花境一键切换.exe` 和主程序留在同一目录。升级普通模式只需先退出旧版花境，当前 Codex 窗口可以保持打开。

| 入口 | 使用方式 |
| --- | --- |
| 普通叠加 | 在已打开的 Codex 窗口上显示壁纸。可以打开「全区清晰」来增强文字对比度 |
| 透明启动 | 保存工作并完全退出 Codex，再点花境右下角的「透明启动」。正文显示经过明暗保护的完整静态壁纸，关闭「全幅优化」可切换到透明阅读衬底 |
| 一键切换 | 点击缩略图、使用托盘菜单，或给配套切换器的桌面快捷方式设置 **Ctrl + Alt + J** |
| 暂停与恢复 | 使用花境右上角的开关，或重新选择壁纸 |

极简分层移除了毛玻璃、渐变和逐条消息的装饰层，保留阅读衬底、输入框、选中文字和「查看变更」按钮的对比度。内置 13 幅壁纸，包括极光雪山、星月夜、盛开的杏花等，也可以选用本地图片。

![透明分层中的正文和选区示意](静夜冰湖-阅读预览.png)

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

下载后可在浏览器中打开 `文字与按钮预览.html`，直接切换两种显示方式，对比同一段离线长对话、代码和选区样例。
