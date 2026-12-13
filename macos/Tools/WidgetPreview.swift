import SwiftUI
import WidgetKit
import AppKit

// 小组件离线渲染工具（开发用，不进 .app）。
//
// 目的：在不往桌面拖小组件的前提下，验证小组件视图能真正画出东西来——
// 它读的是 agent 写出的真实快照 widget-snapshot.json，
// 渲染结果能直接看出分组、标题、截止时间、逾期标红是否正常。
//
// 用 ImageRenderer 不行：Link 在 ImageRenderer 里会被渲染成「不支持」的占位块。
// 这里改用 NSHostingView + cacheDisplay，走真实 AppKit 渲染路径。
//
// 用法（仓库根目录执行）：
//   swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 \
//     -o /tmp/widgetpreview \
//     macos/Sources/Widget/WidgetShared.swift \
//     macos/Sources/Widget/ToggleDoneIntent.swift \
//     macos/Sources/Widget/DayBarWidget.swift \
//     macos/Tools/WidgetPreview.swift \
//     -framework SwiftUI -framework WidgetKit -framework AppIntents
//   DAYBAR_WIDGET_DIR=... /tmp/widgetpreview /tmp/widget-out

@main
struct WidgetPreviewTool {

    @MainActor
    static func main() {
        let outDir = CommandLine.arguments.count > 1
            ? CommandLine.arguments[1]
            : FileManager.default.currentDirectoryPath

        let snapshot = WidgetShared.loadSnapshot()
        if snapshot == nil {
            FileHandle.standardError.write(Data("读不到快照：\(WidgetShared.snapshotURL.path)\n".utf8))
        }
        let entry = DayBarEntry(date: .now, snapshot: snapshot)

        // 尺寸按 macOS 上小组件的实际点值（1x）
        let sizes: [(WidgetFamily, CGFloat, CGFloat, String)] = [
            (.systemSmall, 155, 155, "small"),
            (.systemMedium, 345, 155, "medium"),
            (.systemLarge, 345, 345, "large"),
        ]

        let app = NSApplication.shared
        app.setActivationPolicy(.prohibited)

        for (family, w, h, name) in sizes {
            let view = DayBarWidgetView(entry: entry, familyOverride: family)
                .frame(width: w, height: h)

            let hosting = NSHostingView(rootView: view)
            hosting.frame = CGRect(x: 0, y: 0, width: w, height: h)
            hosting.appearance = NSAppearance(named: .aqua)

            // 放进一个不可见的窗口，SwiftUI 才会真正完成布局与绘制
            let window = NSWindow(
                contentRect: hosting.frame,
                styleMask: [.borderless],
                backing: .buffered,
                defer: false)
            window.contentView = hosting
            window.orderFront(nil)
            hosting.layoutSubtreeIfNeeded()
            // 跑一轮事件循环，让 SwiftUI 把 pending 的布局与绘制做完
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
            let path = (outDir as NSString).appendingPathComponent("widget-\(name).png")
            do {
                try png.write(to: URL(fileURLWithPath: path))
                print("已输出 \(path)  (\(Int(w))x\(Int(h)))")
            } catch {
                print("写文件失败 \(path)：\(error.localizedDescription)")
            }
            window.orderOut(nil)
        }
    }
}
