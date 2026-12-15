import SwiftUI
import AppKit

// 界面离屏快照（开发用，不进 .app）。
//
// 目的：把工作台各个视图用**真实数据**渲染成 PNG，用来肉眼核对
//   · 日历视图的星期头和格子有没有对齐、选中日有没有任务；
//   · 甘特图的「今天」标记和日期标注有没有压字、任务条对不对；
//   · 全部任务的分类按钮有没有带颜色、分类色对不对；
//   · 菜单栏待办列表的宽度/高度/半透明效果。
//
// 用法（仓库根目录执行）：
//   swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 \
//     -o /tmp/uisnapshot \
//     macos/Sources/Shared/*.swift macos/Sources/App/*.swift macos/Tools/UiSnapshot.swift \
//     -framework SwiftUI -framework AppKit
//   /tmp/uisnapshot /tmp/ui-out
//
// 需要 agent 在跑（工具只连 socket，不会去动 LaunchAgent）。

@MainActor
func render<V: View>(_ view: V, size: CGSize, name: String, outDir: String) {
    let hosting = NSHostingView(rootView: view.frame(width: size.width, height: size.height))
    hosting.frame = CGRect(origin: .zero, size: size)

    let window = NSWindow(contentRect: hosting.frame,
                          styleMask: [.borderless],
                          backing: .buffered,
                          defer: false)
    window.contentView = hosting
    window.orderFront(nil)
    hosting.layoutSubtreeIfNeeded()
    // 让 SwiftUI 把布局算完
    RunLoop.current.run(until: Date().addingTimeInterval(0.6))

    guard let rep = hosting.bitmapImageRepForCachingDisplay(in: hosting.bounds) else {
        print("渲染失败：\(name)")
        return
    }
    hosting.cacheDisplay(in: hosting.bounds, to: rep)
    guard let png = rep.representation(using: .png, properties: [:]) else {
        print("渲染失败：\(name)")
        return
    }
    let path = (outDir as NSString).appendingPathComponent("ui-\(name).png")
    do {
        try png.write(to: URL(fileURLWithPath: path))
        print("已输出 \(path)")
    } catch {
        print("写文件失败 \(path)：\(error.localizedDescription)")
    }
    window.orderOut(nil)
}

@main
struct UiSnapshotTool {
    @MainActor
    static func main() async {
        let outDir = CommandLine.arguments.count > 1
            ? CommandLine.arguments[1]
            : FileManager.default.currentDirectoryPath
        try? FileManager.default.createDirectory(atPath: outDir, withIntermediateDirectories: true)

        let app = NSApplication.shared
        app.setActivationPolicy(.prohibited)

        let client = DayBarClient()
        client.connectOnly()
        for _ in 0..<60 {
            if client.connected { break }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
        await client.reloadAll()
        print("已连接=\(client.connected) 任务数=\(client.tasks.count)")

        let cal = Calendar.current
        let today = cal.startOfDay(for: Date())

        // 日历视图
        render(CalendarMonthView(client: client,
                                  selectedDate: .constant(today),
                                  onCreateTask: { _ in },
                                  onEditTask: { _ in }),
               size: CGSize(width: 900, height: 560),
               name: "calendar",
               outDir: outDir)

        // 甘特图（双周、今天在黄金分割位）
        render(GanttChartView(client: client,
                              rangeStart: .constant(cal.date(byAdding: .day, value: -5, to: today) ?? today),
                              onEditTask: { _ in }),
               size: CGSize(width: 900, height: 420),
               name: "gantt",
               outDir: outDir)

        // 全部任务
        render(AllTasksView(client: client,
                            filterCategory: .constant("全部"),
                            showDone: .constant(true),
                            onEditTask: { _ in }),
               size: CGSize(width: 760, height: 460),
               name: "alltasks",
               outDir: outDir)

        // 菜单栏待办列表
        render(MenuTaskList(client: client),
               size: CGSize(width: 225, height: 300),
               name: "menulist",
               outDir: outDir)

        // 任务编辑器（分类菜单的圆点颜色在展开菜单里，这里只能看按钮本体）
        render(TaskEditorView(client: client,
                              task: nil,
                              initialDate: today,
                              onSave: { _ in },
                              onCancel: { }),
               size: CGSize(width: 560, height: 470),
               name: "editor",
               outDir: outDir)

        // 设置页（提醒卡片：授权提示、规则说明、测试通知按钮）
        render(SettingsView(client: client),
               size: CGSize(width: 720, height: 520),
               name: "settings",
               outDir: outDir)
    }
}
