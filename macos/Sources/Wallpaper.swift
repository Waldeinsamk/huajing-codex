import SwiftUI

// 模拟预览和实际叠加共用同一幅图、取景与透明度。模糊仅作用于壁纸本身。
struct Wallpaper: View {
    let image: CGImage
    let settings: Settings
    var scale: CGFloat = 1
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width, h = geo.size.height
            let fx = w / CGFloat(image.width), fy = h / CGFloat(image.height)
            let ratio = settings.fit ? min(fx, fy) : max(fx, fy)
            let iw = CGFloat(image.width) * ratio, ih = CGFloat(image.height) * ratio
            let p = settings.current
            Image(decorative: image, scale: 1)
                .resizable().interpolation(.high).frame(width: iw, height: ih)
                .blur(radius: p.blur * scale)
                .offset(x: (w - iw) * settings.x / 100, y: (h - ih) * settings.y / 100)
                .frame(width: w, height: h, alignment: .topLeading)
                .clipped()
                .mask(readingMask(p.protection / 100))
                .opacity(p.opacity / 100)
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }

    // 正文所在的中部区域平滑减淡，两侧保留图案。无需读取屏幕或消息位置。
    private func readingMask(_ amount: Double) -> LinearGradient {
        let middle = Color.white.opacity(1 - amount)
        return LinearGradient(stops: [
            .init(color: .white, location: 0.10), .init(color: middle, location: 0.35),
            .init(color: middle, location: 0.76), .init(color: .white, location: 0.98)
        ], startPoint: .leading, endPoint: .trailing)
    }
}
