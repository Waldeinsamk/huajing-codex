import AppKit

// 正式版只识别官方应用的 bundle id。测试版只能匹配独立的模拟窗口。
#if QA
let clientID = "local.huajing.fixture"
#else
let clientID = "com.openai.codex"
#endif

// WindowServer 使用主屏左上角，AppKit 使用主屏左下角。保留副屏的负坐标。
struct Target: Equatable {
    let number: Int
    let frame: NSRect

    static func appFrame(_ rect: CGRect, primaryTop: CGFloat) -> NSRect {
        NSRect(x: rect.minX, y: primaryTop - rect.maxY, width: rect.width, height: rect.height)
    }

    // 只用窗口元数据，不读取标题、屏幕像素或页面内容。前面出现其他普通窗口时暂停。
    static func front(_ list: [[String: Any]], pid: pid_t, panel: Int, top: CGFloat) -> Target? {
        for row in list {
            guard (row[kCGWindowLayer as String] as? Int) == 0,
                  let number = row[kCGWindowNumber as String] as? Int, number != panel,
                  (row[kCGWindowAlpha as String] as? Double ?? 1) > 0,
                  let bounds = row[kCGWindowBounds as String] as? NSDictionary,
                  let rect = CGRect(dictionaryRepresentation: bounds), rect.width > 1, rect.height > 1
            else { continue }
            guard row[kCGWindowOwnerPID as String] as? pid_t == pid, rect.width >= 460, rect.height >= 330
            else { return nil }
            return Target(number: number, frame: appFrame(rect, primaryTop: top))
        }
        return nil
    }
}

// 可点穿且不获取焦点。普通窗口重新置前时，壁纸仍在其上方、浮动面板下方。
final class WallpaperPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
    init() {
        super.init(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel],
                   backing: .buffered, defer: false)
        backgroundColor = .clear
        isOpaque = false
        isReleasedWhenClosed = false
        hasShadow = false
        ignoresMouseEvents = true
        hidesOnDeactivate = false
        animationBehavior = .none
        level = NSWindow.Level(rawValue: NSWindow.Level.normal.rawValue + 1)
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle, .transient]
    }
}

// 在前台复用同一块壁纸。切换目标窗口或调整尺寸时直接更新位置。
@MainActor final class Tracker {
    let panel = WallpaperPanel()
    private var timer: Timer?
    var enabled = false { didSet { if enabled != oldValue { activityChanged() } } }

    func start() {
        let center = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didActivateApplicationNotification, NSWorkspace.activeSpaceDidChangeNotification] {
            center.addObserver(self, selector: #selector(activityChanged), name: name, object: nil)
        }
        center.addObserver(self, selector: #selector(deactivated(_:)),
                           name: NSWorkspace.didDeactivateApplicationNotification, object: nil)
        let timer = Timer(timeInterval: 0.08, target: self, selector: #selector(refresh), userInfo: nil, repeats: true)
        timer.tolerance = 0.01
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        activityChanged()
    }

    // 失去前台时立即撤层，避免覆盖新应用。重复激活时不先隐藏。
    @objc private func deactivated(_ note: Notification) {
        let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
        if app?.bundleIdentifier == clientID {
            timer?.fireDate = .distantFuture
            hide()
        }
    }

    @objc private func activityChanged() {
        guard let timer else { return }
        let active = NSWorkspace.shared.frontmostApplication?.bundleIdentifier == clientID
        timer.fireDate = enabled && active ? Date().addingTimeInterval(timer.timeInterval) : .distantFuture
        refresh()
    }

    private func hide() {
        if panel.isVisible { panel.orderOut(nil) }
    }

    // 只有窗口消失、遮挡、前台变化或停用时才撤层。相同位置无需重绘或调整层级。
    @objc private func refresh() {
        guard enabled,
              let app = NSWorkspace.shared.frontmostApplication, app.bundleIdentifier == clientID,
              let top = NSScreen.screens.first?.frame.maxY,
              let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]],
              let target = Target.front(list, pid: app.processIdentifier, panel: panel.windowNumber, top: top)
        else { hide(); return }
        if panel.frame != target.frame {
            panel.setFrame(target.frame, display: true, animate: false)
        }
        if !panel.isVisible { panel.orderFrontRegardless() }
    }
}
