import SwiftUI
import AppKit

// 外观设置的离线渲染验证（开发用，不进 .app）。
//
// 目的：证明设置页的「字体大小」「配色方案」确实作用到了界面——
// 用 App 真实的 Palette 渲染同一段文字，在不同 fontScale / textColorIndex 下出图对比。
//
// 注意：配色方案**只驱动强调色**，正文不再跟着变色，
// 所以样例里必须同时放一个强调色元素（胶囊），否则看不出方案色有没有生效。

// 用法（仓库根目录执行）：
//   swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 \
//     -o /tmp/appearancepreview \
//     macos/Sources/Shared/Palette.swift \
//     macos/Sources/Shared/ThemeRuntime.swift \
//     macos/Tools/AppearancePreview.swift \
//     -framework SwiftUI -framework AppKit
//   /tmp/appearancepreview /tmp/appearance-out

struct Sample: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("评审会：新版本交互稿")
                .font(Palette.font(12, weight: .medium))
                .foregroundStyle(Palette.text)
            Text("今日到期 · 19:00")
                .font(Palette.font(10))
                .foregroundStyle(Palette.text3)
            Text("配色方案")
                .font(Palette.font(10, weight: .medium))
                .foregroundStyle(Palette.onScheme)
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(Capsule().fill(Palette.scheme))
            Text("整理本周工作小结")
                .font(Palette.font(11.5))
                .foregroundStyle(Palette.text)
        }
        .padding(12)
        .frame(width: 220, alignment: .leading)
        .background(Palette.card)
    }
}

@main
struct AppearancePreviewTool {

    @MainActor
    static func main() {
        let outDir = CommandLine.arguments.count > 1
            ? CommandLine.arguments[1]
            : FileManager.default.currentDirectoryPath

        // 四个组合：默认 / 放大 / 换配色方案 / 放大+换配色方案
        let cases: [(String, Double, Int, String)] = [
            ("default", 1.0, 0, "默认（1.0× / 墨黑）"),
            ("scale150", 1.5, 0, "字体放大到 1.5×"),
            ("color", 1.0, 2, "配色方案=朱红"),
            ("both", 1.5, 2, "1.5× + 朱红"),
        ]

        let app = NSApplication.shared
        app.setActivationPolicy(.prohibited)

        for (name, scale, colorIndex, label) in cases {
            ThemeRuntime.apply(fontScale: scale, textColorIndex: colorIndex, themeMode: "light")

            let hosting = NSHostingView(rootView: Sample())
            hosting.frame = CGRect(x: 0, y: 0, width: 244, height: 96)
            hosting.appearance = NSAppearance(named: .aqua)

            let window = NSWindow(
                contentRect: hosting.frame,
                styleMask: [.borderless],
                backing: .buffered,
                defer: false)
            window.contentView = hosting
            window.orderFront(nil)
            hosting.layoutSubtreeIfNeeded()
            RunLoop.current.run(until: Date().addingTimeInterval(0.35))

            guard let rep = hosting.bitmapImageRepForCachingDisplay(in: hosting.bounds) else {
                print("渲染失败：\(name)")
                continue
            }
            hosting.cacheDisplay(in: hosting.bounds, to: rep)
            guard let png = rep.representation(using: .png, properties: [:]) else {
                print("渲染失败：\(name)")
                continue
            }
            let path = (outDir as NSString).appendingPathComponent("appearance-\(name).png")
            do {
                try png.write(to: URL(fileURLWithPath: path))
                print("已输出 \(path)  —— \(label)")
            } catch {
                print("写文件失败 \(path)：\(error.localizedDescription)")
            }
            window.orderOut(nil)
        }
    }
}
