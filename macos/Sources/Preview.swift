import SwiftUI

// 预览仅绘制本地的示例对话。任何时候都不截取真实窗口的内容。
struct Preview: View {
    @ObservedObject var model: Model
    private var home: Bool { model.settings.page == .home }
    private let items = ["整理阅读笔记", "对比两种方案", "周末出行计划", "图表与配色"]

    var body: some View {
        ZStack {
            if model.original {
                Color.black.opacity(0.85)
                Image(decorative: model.image, scale: 1).resizable().scaledToFit()
            } else {
                HStack(spacing: 0) {
                    sidebar.frame(width: 119)
                    Divider()
                    conversation
                }
                .font(.system(size: 10))
                .background(Color(nsColor: .textBackgroundColor))
                if model.settings.enabled {
                    Wallpaper(image: model.image, settings: model.settings, scale: 0.40)
                }
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 15))
        .overlay(RoundedRectangle(cornerRadius: 15).stroke(.primary.opacity(0.09), lineWidth: 1))
    }

    // 侧栏模拟 macOS 的窗口控制和选中会话。
    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 4) {
                ForEach([Color.red, .yellow, .green], id: \.self) { $0.opacity(0.83).frame(width: 7, height: 7).clipShape(Circle()) }
                Spacer()
                Image(systemName: "sidebar.left").foregroundStyle(.secondary)
            }
            Text("Codex").font(.system(size: 15, weight: .semibold))
            Label("新聊天", systemImage: "square.and.pencil").frame(maxWidth: .infinity, alignment: .leading)
                .padding(6).background(.primary.opacity(home ? 0.06 : 0), in: RoundedRectangle(cornerRadius: 6))
            Text("最近").font(.system(size: 9)).foregroundStyle(.secondary).padding(.top, 8)
            VStack(alignment: .leading, spacing: 3) {
                ForEach(items, id: \.self) { item in
                    Text(item).frame(maxWidth: .infinity, alignment: .leading)
                        .padding(6).background(.primary.opacity(!home && item == items.first ? 0.06 : 0), in: RoundedRectangle(cornerRadius: 6))
                }
            }
            Spacer()
        }.padding(12).background(.primary.opacity(0.025))
    }

    // 两种预览分别呈现空白首页和有正文的会话，便于比较文字清晰度。
    private var conversation: some View {
        VStack(spacing: 0) {
            HStack {
                if !home { Text(items.first!).fontWeight(.medium) }
                Spacer()
                Image(systemName: "sidebar.right")
            }.padding(12)
            Spacer()
            if home {
                Image(systemName: "terminal").font(.system(size: 25, weight: .medium)).foregroundStyle(.secondary)
                Text("我们要构建什么？").font(.system(size: 18, weight: .medium)).padding(.top, 12)
            } else {
                VStack(alignment: .leading, spacing: 13) {
                    Text("帮我整理一下这份阅读笔记。")
                        .padding(.vertical, 8).padding(.horizontal, 11)
                        .background(Color.accentColor.opacity(0.14), in: Capsule())
                        .frame(maxWidth: .infinity, alignment: .trailing)
                    Text("极光观测笔记").font(.system(size: 13, weight: .semibold))
                    Text("按时间记录天空颜色的变化，在地图上标出观测方向，便于比较不同地点的照片。").lineSpacing(4).fixedSize(horizontal: false, vertical: true)
                    Divider()
                    HStack { Text("黄昏").bold(); Spacer(); Text("湖边的雪山倒影") }
                    HStack { Text("夜晚").bold(); Spacer(); Text("山脊上方的极光") }
                }.frame(maxWidth: 304)
            }
            Spacer()
            VStack(alignment: .leading, spacing: 12) {
                Text(home ? "随心输入" : "和 Codex 一起工作").foregroundStyle(.tertiary)
                HStack {
                    Image(systemName: "plus")
                    Spacer()
                    Image(systemName: "mic")
                    Image(systemName: "arrow.up.circle.fill").font(.system(size: 17)).foregroundStyle(Color.accentColor)
                }
            }.padding(10).frame(width: 308).background(Color(nsColor: .textBackgroundColor), in: RoundedRectangle(cornerRadius: 13))
                .overlay(RoundedRectangle(cornerRadius: 13).stroke(.primary.opacity(0.1)))
                .shadow(color: .black.opacity(0.05), radius: 8, y: 2).padding(.bottom, 14)
        }
    }
}
