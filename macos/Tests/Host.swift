import AppKit

// 模拟官方客户端的普通窗口。测试只操作这个临时应用，按固定时间表自动退出。
@main @MainActor struct Host {
    static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        let window = NSWindow(contentRect: NSRect(x: 160, y: 170, width: 760, height: 485),
                              styleMask: [.titled, .resizable, .closable, .miniaturizable],
                              backing: .buffered, defer: false)
        window.title = "花境 · 独立窗口测试"
        window.backgroundColor = .white
        let text = NSTextField(labelWithString: "花境正在验证窗口跟随，测试结束后自动关闭。")
        text.frame = NSRect(x: 38, y: 200, width: 600, height: 30)
        window.contentView?.addSubview(text)
        app.finishLaunching()
        window.center()
        window.makeKeyAndOrderFront(nil)
        app.activate(ignoringOtherApps: true)
        // 交替置前两个同位置的窗口，覆盖切换会话及点击引起的重新排序。
        func after(_ t: Double, _ block: @escaping @Sendable @MainActor () -> Void) {
            DispatchQueue.main.asyncAfter(deadline: .now() + t, execute: block)
        }
        let second = NSWindow(contentRect: window.contentRect(forFrameRect: window.frame),
                              styleMask: window.styleMask, backing: .buffered, defer: false)
        second.title = "花境 · 第二个测试窗口"
        second.backgroundColor = .white
        for i in 0..<8 {
            after(1.0 + Double(i) * 0.24) {
                (i.isMultiple(of: 2) ? second : window).makeKeyAndOrderFront(nil)
            }
        }
        // 回到单窗口后验证移动、缩放、最小化和恢复。
        let origin = window.frame.origin
        after(3.0) { second.orderOut(nil) }
        after(3.2) { window.setFrameOrigin(NSPoint(x: origin.x + 40, y: origin.y - 35)) }
        after(3.9) { window.setContentSize(NSSize(width: 685, height: 430)) }
        after(4.6) { window.miniaturize(nil) }
        after(5.8) { window.deminiaturize(nil); window.makeKeyAndOrderFront(nil); app.activate(ignoringOtherApps: true) }
        after(6.7) { app.hide(nil) }
        after(7.4) { app.terminate(nil) }
        app.run()
    }
}
