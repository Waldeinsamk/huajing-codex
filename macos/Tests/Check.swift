import AppKit
import SwiftUI

// 只渲染本进程创建的示例面板，不读取屏幕。PNG 通过标准输出交给测试脚本。
@main @MainActor struct Check {
    // 检查不通过时返回非零状态，避免弹出系统崩溃报告。
    static func check(_ ok: Bool, line: Int = #line) {
        if !ok { fputs("Check.swift line \(line) failed\n", stderr); exit(1) }
    }
    static func main() throws {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        app.finishLaunching()
        // 测试标识与正式应用不同，清空测试偏好便于重复验证。
        let defaults = UserDefaults.standard
        defaults.removeObject(forKey: "settings")
        let model = try Model(defaults: defaults)
        check(model.settings.linked && model.settings.enabled)
        model.settings.current.opacity = 24
        check(model.settings.home == model.settings.chat)
        model.settings.link(false)
        model.select(.chat)
        model.settings.current.opacity = 15
        model.settings.current.blur = 7
        model.settings.current.protection = 75
        model.original = true
        check(model.settings.page == .chat && model.settings.home.opacity == 24)
        model.select(.chat)
        let restored = try Model(defaults: defaults)
        check(!model.original && restored.settings == model.settings)
        model.settings.link(true)
        check(model.settings.home == model.settings.chat && model.settings.chat.opacity == 15)
        model.settings = Settings()
        // 验证存储的是可解码的副本，文件只写入测试应用自己的临时目录。
        let copy = FileManager.default.temporaryDirectory.appending(path: "test.png")
        try Artwork.save(model.image, to: copy)
        let image = try Artwork.read(copy)
        check(image.width == model.image.width && image.height == model.image.height)
        try FileManager.default.removeItem(at: copy)
        try windows()
        // 走一次真实控制器的启动、菜单开关和预设切换，测试时不激活窗口。
        let controller = Controller()
        app.delegate = controller
        controller.applicationDidFinishLaunching(Notification(name: NSApplication.didFinishLaunchingNotification))
        guard let menu = app.mainMenu?.items.first?.submenu,
              let toggle = menu.item(withTitle: "启用壁纸") else { throw CocoaError(.coderInvalidValue) }
        check(toggle.state == .on && menu.item(withTitle: "退出 花境")?.keyEquivalent == "q")
        menu.performActionForItem(at: menu.index(of: toggle))
        controller.menuNeedsUpdate(menu)
        check(menu.item(withTitle: "启用壁纸")?.state == .off)
        check(app.windows.contains { $0.title == "花境" && $0.frame.width > 900 })
        fputs("controller and menu passed\n", stderr)
        // 在独立窗口上检查渲染透明度，防止整张不透明视图挡住用户窗口。
        let layer = NSHostingView(rootView: AnyView(Wallpaper(image: image, settings: model.settings)))
        let panel = WallpaperPanel()
        panel.setFrame(NSRect(x: 0, y: 0, width: 860, height: 500), display: false)
        layer.sizingOptions = []
        panel.contentView = layer
        let rep = capture(layer, window: panel)
        let side = rep.colorAt(x: rep.pixelsWide / 16, y: rep.pixelsHigh / 2)!.alphaComponent
        let center = rep.colorAt(x: rep.pixelsWide / 2, y: rep.pixelsHigh / 2)!.alphaComponent
        fputs("side=\(side) center=\(center)\n", stderr)
        check(abs(side - 0.18) < 0.02 && abs(center - 0.081) < 0.02)
        // 检查独立预设和模拟对话的布局。
        let view = NSHostingView(rootView: SettingsView(model: restored))
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: view.fittingSize),
                              styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = view
        let png = capture(view, window: window).representation(using: .png, properties: [:])!
        FileHandle.standardOutput.write(png)
        fputs("settings, cache, geometry, transparency, UI passed\n", stderr)
    }

    static func capture(_ view: NSView, window: NSWindow) -> NSBitmapImageRep {
        window.alphaValue = 0
        window.orderFront(nil)
        window.display()
        RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.35))
        view.layoutSubtreeIfNeeded()
        let bitmap = view.bitmapImageRepForCachingDisplay(in: view.bounds)!
        view.cacheDisplay(in: view.bounds, to: bitmap)
        window.orderOut(nil)
        return bitmap
    }

    // 用脱敏的固定矩形测试副屏、其他应用遮挡、小浮窗和可见性判定。
    static func windows() throws {
        func row(_ id: Int, _ pid: pid_t, _ bounds: CGRect) -> [String: Any] {
            [kCGWindowOwnerPID as String: pid, kCGWindowNumber as String: id, kCGWindowLayer as String: 0,
             kCGWindowBounds as String: bounds.dictionaryRepresentation]
        }
        let r = CGRect(x: -900, y: -110, width: 800, height: 400)
        let client = row(7, 99, r)
        func front(_ rows: [[String: Any]]) -> Target? { Target.front(rows, pid: 99, panel: 4, top: 900) }
        check(front([row(4, 23, r), client]) == Target(number: 7, frame: NSRect(x: -900, y: 610, width: 800, height: 400)))
        check(front([row(11, 30, r), client]) == nil)
        check(front([row(8, 99, CGRect(x: 10, y: 10, width: 290, height: 170)), client]) == nil)
        check(front([]) == nil)
    }
}
