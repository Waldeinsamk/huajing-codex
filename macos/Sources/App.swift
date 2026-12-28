import SwiftUI
import AppKit

// 独立的设置窗口与菜单栏工具，不负责启动、重启或结束官方客户端。
#if !QA
@main @MainActor struct Huajing {
    static func main() {
        let app = NSApplication.shared
        let delegate = Controller()
        app.delegate = delegate
        app.setActivationPolicy(.regular)
        withExtendedLifetime(delegate) { app.run() }
    }
}
#endif

@MainActor final class Controller: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let tracker = Tracker()
    private var model: Model!
    private var window: NSWindow!
    private var statusItem: NSStatusItem!
    private let overlay = NSHostingView(rootView: AnyView(EmptyView()))

    func applicationDidFinishLaunching(_ note: Notification) {
        do { model = try Model() }
        catch { NSAlert(error: error).runModal(); NSApp.terminate(nil); return }
        makeMenus()
        buildWindow()
        overlay.sizingOptions = []
        tracker.panel.contentView = overlay
        model.onUpdate = { [weak self] in self?.update() }
        update()
        tracker.start()
        #if !QA
        show()
        #endif
    }

    // 实际壁纸只在参数更改时刷新，不轮询图片文件。
    private func update() {
        let s = model.settings
        tracker.enabled = s.enabled
        overlay.rootView = AnyView(Wallpaper(image: model.image, settings: s).clipShape(RoundedRectangle(cornerRadius: 15)))
        statusItem.button?.toolTip = s.enabled ? (s.linked ? "花境 · 共用" : "花境 · \(s.page.rawValue)") : "花境 · 已关闭"
    }

    private func buildWindow() {
        let view = NSHostingView(rootView: SettingsView(model: model))
        window = NSWindow(contentRect: NSRect(origin: .zero, size: view.fittingSize),
                          styleMask: [.titled, .closable, .miniaturizable], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.title = "花境"
        window.titlebarAppearsTransparent = true
        window.titleVisibility = .hidden
        window.contentView = view
        window.center()
        window.setFrameAutosaveName("HuajingSettings")
    }

    // 关闭窗口保留菜单栏。退出整个应用立即撤去叠加层，无后台助手。
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        show()
        return true
    }
    @objc private func show() {
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }
    @objc private func toggle() { model.settings.enabled.toggle() }
    @objc private func useHome() { model.select(.home) }
    @objc private func useChat() { model.select(.chat) }

    private func makeMenus() {
        let main = NSMenu()
        let menu = NSMenu()
        menu.delegate = self
        main.addItem(withTitle: "花境", action: nil, keyEquivalent: "").submenu = menu
        menuNeedsUpdate(menu)
        NSApp.mainMenu = main
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        statusItem.button?.image = NSImage(systemSymbolName: "camera.macro", accessibilityDescription: "花境")
        let tray = NSMenu()
        tray.delegate = self
        statusItem.menu = tray
    }

    // 菜单在显示时读取最新配置。切换预设不需要抢占当前编辑窗口的焦点。
    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func item(_ title: String, _ action: Selector, _ key: String = "") -> NSMenuItem {
            let item = menu.addItem(withTitle: title, action: action, keyEquivalent: key)
            item.target = self
            return item
        }
        _ = item("壁纸设置…", #selector(show), ",")
        item("启用壁纸", #selector(toggle)).state = model.settings.enabled ? .on : .off
        if !model.settings.linked {
            menu.addItem(.separator())
            item("首页", #selector(useHome)).state = model.settings.page == .home ? .on : .off
            item("对话", #selector(useChat)).state = model.settings.page == .chat ? .on : .off
        }
        menu.addItem(.separator())
        menu.addItem(withTitle: "关闭设置窗口", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w").target = window
        menu.addItem(withTitle: "退出 花境", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q").target = NSApp
    }
}
