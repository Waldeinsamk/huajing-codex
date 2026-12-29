import SwiftUI

// 设置界面独立于被装饰的应用。本地控件使用系统强调色。
struct SettingsView: View {
    @ObservedObject var model: Model
    private var linked: Bool { model.settings.linked }
    private var page: Page { model.settings.page }
    private let surface = Color(nsColor: .controlBackgroundColor)
    private let edge = Color.primary.opacity(0.09)

    var body: some View {
        VStack(spacing: 19) {
            HStack(spacing: 11) {
                Image(systemName: "camera.macro").font(.system(size: 36)).foregroundStyle(Color.accentColor)
                VStack(alignment: .leading, spacing: 2) {
                    Text("花境").font(.system(size: 21, weight: .semibold))
                    Text("Codex 独立壁纸").font(.callout).foregroundStyle(.secondary)
                }
                Spacer()
                Toggle("启用壁纸", isOn: $model.settings.enabled).toggleStyle(.switch)
            }
            HStack(alignment: .top, spacing: 22) {
                VStack(spacing: 14) {
                    HStack {
                        Text("效果预览").font(.headline)
                        Spacer()
                        Picker("", selection: Binding(
                            get: { model.original ? "原图" : page.rawValue },
                            set: { if let p = Page(rawValue: $0) { model.select(p) } else { model.original = true } }
                        )) {
                            ForEach(["首页", "对话", "原图"], id: \.self) { Text($0) }
                        }.pickerStyle(.segmented).labelsHidden().frame(width: 194)
                    }.frame(height: 26)
                    Preview(model: model).frame(height: 353)
                    artworkRow.frame(height: 61)
                }.frame(width: 574)
                editor.frame(width: 290, height: 468)
            }
            Divider()
            HStack(spacing: 7) {
                Image(systemName: "macwindow.on.rectangle")
                Text(status).lineLimit(1)
                Spacer()
                Button("收起到菜单栏") { NSApp.keyWindow?.orderOut(nil) }.buttonStyle(.plain).foregroundStyle(Color.accentColor)
            }.font(.callout).foregroundStyle(.secondary)
        }
        .padding(.horizontal, 25).padding(.top, 10).padding(.bottom, 17)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private var status: String {
        if !model.settings.enabled { return "壁纸已关闭，Codex 继续独立运行。" }
        return "切回官方 Codex 窗口即可显示壁纸，切换到其他应用时自动隐藏。"
    }

    private var artworkRow: some View {
        HStack(spacing: 11) {
            Image(decorative: model.image, scale: 1).resizable().scaledToFill()
                .frame(width: 72, height: 42).clipShape(RoundedRectangle(cornerRadius: 7))
            VStack(alignment: .leading, spacing: 3) {
                Text(model.settings.imageName.isEmpty ? "极光雪山" : model.settings.imageName)
                    .lineLimit(1).truncationMode(.middle).fontWeight(.medium)
                Text("\(String(model.image.width)) × \(String(model.image.height))").foregroundStyle(.secondary).font(.caption)
            }
            Spacer()
            if !model.settings.imageName.isEmpty { Button("恢复默认", action: model.resetImage).buttonStyle(.plain) }
            Button("选择图片…", action: model.choose).controlSize(.large)
        }
        .padding(.horizontal, 11).frame(maxHeight: .infinity)
        .background(surface.opacity(0.67), in: RoundedRectangle(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(edge))
    }

    // 联动和分开的编辑器绑定同一份状态，拖动时不重置页面。
    private var editor: some View {
        VStack(alignment: .leading, spacing: 11) {
            HStack {
                Text("首页与对话共用").font(.headline)
                Spacer()
                Toggle("", isOn: Binding(get: { linked }, set: { model.settings.link($0) }))
                    .toggleStyle(.switch).labelsHidden().controlSize(.small).accessibilityLabel("首页与对话共用")
            }
            Text(linked ? "切换预览时，两页使用同一组参数。" : "当前使用「\(page.rawValue)」。请在预览或菜单栏手动切换，取景始终共用。")
                .font(.callout).foregroundStyle(.secondary).lineSpacing(2).frame(height: 36, alignment: .topLeading)
            Divider()
            control("壁纸浓度", $model.settings.current.opacity, 35, "%")
            control("壁纸模糊", $model.settings.current.blur, 24, " pt")
            control("正文区域减淡", $model.settings.current.protection, 100, "%")
            Divider()
            HStack {
                Text("图片取景").font(.headline)
                Spacer()
                Picker("", selection: $model.settings.fit) {
                    Text("铺满").tag(false)
                    Text("完整").tag(true)
                }.pickerStyle(.segmented).labelsHidden().frame(width: 115)
            }
            control("水平位置", $model.settings.x, 100, "%")
            control("垂直位置", $model.settings.y, 100, "%")
            Spacer(minLength: 0)
            HStack {
                Text("壁纸覆盖在窗口上方").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("重置参数") {
                    model.settings.current = Look()
                    model.settings.x = 50
                    model.settings.y = 44
                    model.settings.fit = false
                    model.original = false
                }.buttonStyle(.plain).font(.callout).foregroundStyle(Color.accentColor)
            }
        }
        .padding(18).background(surface.opacity(0.67), in: RoundedRectangle(cornerRadius: 15))
        .overlay(RoundedRectangle(cornerRadius: 15).stroke(edge))
    }

    private func control(_ label: String, _ value: Binding<Double>, _ maximum: Double, _ unit: String) -> some View {
        VStack(spacing: 4) {
            HStack {
                Text(label)
                Spacer()
                Text("\(Int(value.wrappedValue))\(unit)").monospacedDigit().foregroundStyle(.secondary)
            }
            Slider(value: Binding(get: { value.wrappedValue }, set: {
                model.original = false
                value.wrappedValue = $0.rounded()
            }), in: 0...maximum)
                .controlSize(.small).accessibilityLabel(label)
        }
    }
}
