import AppKit
import SwiftUI

// 用与正式版相同的沙盒和窗口代码运行，校验真实的异进程窗口顺序及前台焦点。
@main @MainActor struct Follow {
    static func main() throws {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let tracker = Tracker()
        let image = try Artwork.read(Artwork.bundled)
        let layer = NSHostingView(rootView: AnyView(Wallpaper(image: image, settings: Settings()).clipShape(RoundedRectangle(cornerRadius: 15))))
        layer.sizingOptions = []
        tracker.panel.contentView = layer
        precondition(tracker.panel.ignoresMouseEvents && !tracker.panel.canBecomeKey && !tracker.panel.canBecomeMain)
        tracker.enabled = true
        tracker.start()
        let start = Date()
        var initial: NSRect?
        var moved = false, resized = false
        var hidden = false, restored = false, inactive = false
        var lastTarget: Int?
        var switches = 0, gaps = 0, behind = 0, samples = 0
        var keptVisible = false
        Timer.scheduledTimer(withTimeInterval: 0.02, repeats: true) { _ in
            MainActor.assumeIsolated {
                let fixture = NSRunningApplication.runningApplications(withBundleIdentifier: clientID).first
                let active = NSWorkspace.shared.frontmostApplication?.bundleIdentifier == clientID
                let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
                let num = tracker.panel.windowNumber
                let target = fixture.flatMap { Target.front(windows, pid: $0.processIdentifier, panel: num, top: NSScreen.screens.first!.frame.maxY) }
                let numbers = windows.compactMap { $0[kCGWindowNumber as String] as? Int }
                let above = target.map { (numbers.firstIndex(of: num) ?? Int.max) < (numbers.firstIndex(of: $0.number) ?? 0) } ?? false
                let visible = tracker.panel.isVisible
                // 从首次贴合到最小化，连续检查可见性与真实层级，避免仅检查最终位置。
                if active, let target, let previous = lastTarget, !hidden {
                    samples += 1
                    if previous != target.number { switches += 1 }
                    lastTarget = target.number
                    if !visible { gaps += 1 }
                    else if !above { behind += 1 }
                }
                if active, let target, visible, above, tracker.panel.frame == target.frame, layer.bounds.size == target.frame.size {
                    if let initial {
                        // 核对具体的移动量和缩放尺寸，排除最小化动画的中间帧。
                        if target.frame == initial.offsetBy(dx: 40, dy: -35) { moved = true }
                        if target.frame.size == NSSize(width: 685, height: initial.height - 55) {
                            resized = true
                            if hidden { restored = true }
                        }
                    } else {
                        // 模拟同一前台应用的重复通知，必须保持已贴合的叠加层。
                        initial = target.frame
                        lastTarget = target.number
                        NSWorkspace.shared.notificationCenter.post(name: NSWorkspace.didActivateApplicationNotification, object: nil)
                        keptVisible = tracker.panel.isVisible
                    }
                }
                // 最小化后应当恢复，随后隐藏整个测试应用时必须撤层。
                if fixture != nil && resized && target == nil && !visible { hidden = true }
                if restored && fixture?.isHidden == true && !active && !visible { inactive = true }
                if (initial != nil && fixture == nil && !visible) || Date().timeIntervalSince(start) > 25 {
                    let ok = moved && resized && restored && inactive && !visible && fixture == nil
                        && keptVisible && switches == 8 && gaps == 0 && behind == 0
                    print("switches=\(switches) samples=\(samples) gaps=\(gaps) behind=\(behind) keptVisible=\(keptVisible)")
                    print("moved=\(moved) resized=\(resized) minimized=\(hidden) restored=\(restored) inactive=\(inactive) closed=\(!visible && fixture == nil)")
                    exit(ok ? 0 : 1)
                }
            }
        }
        app.run()
    }
}
