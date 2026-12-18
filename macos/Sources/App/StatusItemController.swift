import AppKit
import SwiftUI

// 菜单栏图标：左键弹出待办列表，右键弹出操作菜单。
//
// 为什么不用 SwiftUI 的 MenuBarExtra：它只支持左键弹菜单，拿不到右键事件，
// 而这里要的正是「左键看列表、右键做操作」。
//
// 实现要点：
//   · NSStatusItem 的按钮默认只响应左键，要靠 sendAction(on:) 放开右键；
//   · 右键时用 NSMenu.popUp 在按钮位置弹出菜单（不要给 button.menu，
//     那会让左键也变成弹菜单）；
//   · 左键用 NSPopover 承载 SwiftUI 列表，behavior = .transient 让点击别处自动关。

@MainActor
final class StatusItemController: NSObject {
    private var statusItem: NSStatusItem?
    private var popover: NSPopover?
    private weak var client: DayBarClient?
    private var rightClickMonitor: Any?

    /// 由主程序注入：把工作台窗口叫到前面。
    var onRevealMain: (() -> Void)?

    /// 由主程序注入：打开某个任务（工作台窗口由列表那边叫出来，这里只交任务）。
    var onOpenTask: ((String) -> Void)?

    func install(client: DayBarClient) {
        // onAppear 可能被 openWindow 再次触发，装过就别再装（否则菜单栏多出图标）
        guard statusItem == nil else { return }
        self.client = client

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.image = NSImage(systemSymbolName: "calendar", accessibilityDescription: "DayBar")
        item.button?.image?.isTemplate = true
        item.button?.target = self
        item.button?.action = #selector(statusItemClicked(_:))
        // 只让左键走 action；右键交给下面的事件监视器——
        // 状态栏按钮自身的右键处理在不同 macOS 版本上表现不一致。
        item.button?.sendAction(on: [.leftMouseUp])
        statusItem = item

        // 右键 → 操作菜单。用本地监视器而不是 sendAction(on: [.rightMouseUp])：
        // 状态栏按钮属于本进程，本地监视器一定收得到。
        rightClickMonitor = NSEvent.addLocalMonitorForEvents(matching: [.rightMouseDown]) { [weak self] event in
            guard let self else { return event }
            guard self.isOnStatusButton(event) else { return event }
            self.showActionMenu()
            return nil        // 吞掉这次右键，免得系统再弹默认菜单
        }
    }

    /// 事件是否落在状态栏按钮上。
    ///
    /// 优先按窗口判断；但有些事件（定向投送的合成事件）不带 window，
    /// 这时退回按屏幕坐标判断，否则会漏掉右键。
    private func isOnStatusButton(_ event: NSEvent) -> Bool {
        guard let button = statusItem?.button else { return false }
        if let w = event.window, w === button.window { return true }

        let loc = event.window?.convertPoint(toScreen: event.locationInWindow) ?? event.locationInWindow
        let inWindow = button.convert(button.bounds, to: nil)
        let inScreen = button.window?.convertToScreen(inWindow) ?? inWindow
        return inScreen.contains(loc)
    }

    deinit {
        if let rightClickMonitor {
            NSEvent.removeMonitor(rightClickMonitor)
        }
    }

    @objc private func statusItemClicked(_ sender: NSStatusBarButton) {
        toggleTaskList()
    }

    // MARK: - 左键：待办列表

    private func toggleTaskList() {
        if let popover, popover.isShown {
            popover.close()
            return
        }
        guard let button = statusItem?.button else { return }
        let p = makePopover()
        p.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
    }

    private func makePopover() -> NSPopover {
        if let popover { return popover }
        let p = NSPopover()
        p.behavior = .transient
        p.animates = true
        // 弹层要跟工作台同一个外观（浅色/深色），否则系统深色时
        // 工作台是浅色、弹层却是深色。
        p.appearance = NSApp.appearance
        if let client {
            // 弹层是独立的 SwiftUI 层级，onRevealMain 得显式传进去
            let host = NSHostingController(
                rootView: MenuTaskList(client: client,
                                       onRevealMain: { [weak self] in
                                           self?.onRevealMain?()
                                       },
                                       onOpenTask: { [weak self] uid in
                                           self?.onOpenTask?(uid)
                                       }))
            // 背景透明，让 SwiftUI 里的材质透出来（macOS 菜单那种毛玻璃）。
            // 不清掉的话 hosting view 自带的白底会把弹层的半透明盖死。
            host.view.wantsLayer = true
            host.view.layer?.backgroundColor = NSColor.clear.cgColor
            host.view.layer?.isOpaque = false
            p.contentViewController = host
        }
        popover = p
        return p
    }

    // MARK: - 右键：操作菜单

    /// 弹出操作菜单。右键（事件监视器）和 Cmd+Shift+M 都走这里。
    func showActionMenu() {
        let menu = NSMenu()
        menu.addItem(withTitle: "打开工作台", action: #selector(openWorkbench), keyEquivalent: "")
        menu.addItem(withTitle: "快速录入…", action: #selector(quickAdd), keyEquivalent: "")
        let sync = menu.addItem(withTitle: "立即同步", action: #selector(syncNow), keyEquivalent: "")
        sync.isEnabled = client?.connected ?? false
        menu.addItem(.separator())
        menu.addItem(withTitle: "退出 DayBar", action: #selector(quitApp), keyEquivalent: "q")
        for item in menu.items {
            item.target = self
        }
        // 菜单配色跟随工作台的主题（跟随系统 / 浅色 / 深色）。
        // 不设的话，NSMenu 用系统外观，在系统深色 + 工作台浅色时会打架。
        menu.appearance = NSApp.appearance
        guard let button = statusItem?.button else { return }
        menu.popUp(positioning: nil, at: menuOrigin(for: button), in: nil)
    }

    /// 菜单的落点：**屏幕坐标**，左上角对齐状态栏图标左边缘，
    /// 并且压在菜单栏下沿之外，不会盖住菜单栏。
    ///
    /// 之前用的是 `at: NSPoint(x: 0, y: 0), in: button`——那是按钮自身坐标，
    /// 菜单会从菜单栏里往外长，视觉上一直贴着菜单栏、甚至压住菜单栏。
    private func menuOrigin(for button: NSStatusBarButton) -> NSPoint {
        let rect = button.window?.convertToScreen(button.convert(button.bounds, to: nil))
            ?? button.convert(button.bounds, to: nil)
        // 菜单栏厚度：菜单顶边要落在菜单栏下沿再往下 4pt。
        let thickness = NSStatusBar.system.thickness
        let screenTop = (NSScreen.main ?? NSScreen.screens.first)?.frame.maxY ?? rect.maxY
        return NSPoint(x: rect.minX, y: screenTop - thickness - 4)
    }

    @objc private func openWorkbench() {
        onRevealMain?()
    }

    @objc private func quickAdd() {
        NotificationCenter.default.post(name: .dayBarQuickAdd, object: nil)
        onRevealMain?()
    }

    @objc private func syncNow() {
        guard let client else { return }
        Task { await client.forceSync() }
    }

    @objc private func quitApp() {
        NSApp.terminate(nil)
    }
}
