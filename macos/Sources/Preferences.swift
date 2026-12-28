import AppKit
import SwiftUI
import ImageIO
import UniformTypeIdentifiers

// 首页和对话是手动预设，绝不根据窗口标题或聊天内容判断页面。
enum Page: String, Codable, CaseIterable {
    case home = "首页", chat = "对话"
}
struct Look: Codable, Equatable {
    var opacity = 18.0
    var blur = 5.0
    var protection = 55.0
}
struct Settings: Codable, Equatable {
    var enabled = true
    var linked = true
    var page: Page = .home
    var home = Look()
    var chat = Look()
    var x = 50.0
    var y = 44.0
    var fit = false
    var imageName = ""

    // 开启共用时沿用当前页面的参数。再次分开时，从相同数值开始独立编辑。
    var current: Look {
        get { page == .home ? home : chat }
        set {
            if linked || page == .home { home = newValue }
            if linked || page == .chat { chat = newValue }
        }
    }
    mutating func link(_ on: Bool) {
        let look = current
        linked = on
        if on { current = look }
    }
}

// 导入后仅保留一张缩放过的本地副本，不记录源文件路径，不保存长期访问凭据。
enum Artwork {
    static let bundled = Bundle.main.url(forResource: "Default", withExtension: "png")!
    static let local = URL.applicationSupportDirectory.appending(path: "Wallpaper.png")

    static func read(_ url: URL) throws -> CGImage {
        let options: [CFString: Any] = [kCGImageSourceCreateThumbnailFromImageAlways: true,
                                        kCGImageSourceThumbnailMaxPixelSize: 3840,
                                        kCGImageSourceCreateThumbnailWithTransform: true,
                                        kCGImageSourceShouldCacheImmediately: true]
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary)
        else { throw CocoaError(.fileReadCorruptFile) }
        return image
    }

    static func save(_ image: CGImage, to url: URL) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard let data = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
        else { throw CocoaError(.fileWriteUnknown) }
        try data.write(to: url, options: .atomic)
    }
}

@MainActor final class Model: ObservableObject {
    @Published var settings: Settings {
        didSet {
            if let data = try? JSONEncoder().encode(settings) { defaults.set(data, forKey: "settings") }
            onUpdate?()
        }
    }
    @Published var image: CGImage
    @Published var original = false
    private let defaults: UserDefaults
    var onUpdate: (() -> Void)?

    // 所有偏好来自本应用的沙盒，首次启动使用极光雪山。
    init(defaults: UserDefaults = .standard) throws {
        self.defaults = defaults
        var s = defaults.data(forKey: "settings").flatMap { try? JSONDecoder().decode(Settings.self, from: $0) } ?? Settings()
        if !s.imageName.isEmpty, let selected = try? Artwork.read(Artwork.local) {
            image = selected
        } else {
            image = try Artwork.read(Artwork.bundled)
            s.imageName = ""
        }
        settings = s
    }

    // 切换原图只影响设置窗口。调整任意参数都保留选中的页面。
    func select(_ page: Page) {
        original = false
        settings.page = page
    }

    func choose() {
        let picker = NSOpenPanel()
        picker.allowedContentTypes = [.jpeg, .png, .heic, .webP, .tiff]
        picker.prompt = "选作壁纸"
        picker.message = "花境会在应用沙盒里保存一张图片副本。"
        guard picker.runModal() == .OK, let url = picker.url else { return }
        do {
            let bitmap = try Artwork.read(url)
            try Artwork.save(bitmap, to: Artwork.local)
            image = bitmap
            settings.imageName = url.deletingPathExtension().lastPathComponent
            original = false
        } catch { NSAlert(error: error).runModal() }
    }

    // 恢复默认时仅清理本应用保存的壁纸副本。
    func resetImage() {
        do {
            let bitmap = try Artwork.read(Artwork.bundled)
            if FileManager.default.fileExists(atPath: Artwork.local.path) {
                try FileManager.default.removeItem(at: Artwork.local)
            }
            image = bitmap
            settings.imageName = ""
            original = false
        } catch { NSAlert(error: error).runModal() }
    }
}
