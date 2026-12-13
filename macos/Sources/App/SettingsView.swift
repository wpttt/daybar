import SwiftUI
import Combine

// 设置页 —— 对应 Windows 端 Views/SettingsView.cs。
//
// 分组：外观 / 常驻条 / 提醒与日历共享 / 云同步 / 冲突归档。
// 改动走「本地 @State 副本 + onChange 同步」：拖动时只动本地值，停下来才落盘，
// 避免每个 tick 一次 IPC 把后台刷爆（也避免回灌把正在拖的滑块拽回去）。

struct SettingsView: View {
    @ObservedObject var client: DayBarClient

    @State private var darkTheme = false
    @State private var fontScale = 1.0
    @State private var textColorIndex = 0
    @State private var sidebarOpacity = 0.72
    @State private var sidebarBlur = 0.0
    @State private var sidebarRowGap = 6.0
    @State private var sidebarLocked = true
    @State private var remindEnabled = true

    @State private var showLogin = false
    @State private var icsHint = ""
    @State private var backupHint = ""
    @State private var commitTask: Task<Void, Never>?

    /// 字体颜色候选：全部取自 Palette，不另造色值。
    private static let textChoices: [(String, Color)] = [
        ("墨黑", Palette.text),
        ("藏蓝", Palette.accent),
        ("朱红", Palette.red),
        ("暖橙", Palette.orange),
        ("松绿", Palette.green),
        ("黛紫", Palette.purple),
        ("中灰", Palette.text2),
        ("浅灰", Palette.text3),
    ]

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("设置")
                    .font(.system(size: 22, weight: .bold))
                    .foregroundStyle(Palette.text)
                Text("个性化外观与常驻条行为，修改后自动保存。")
                    .font(.system(size: 11.5))
                    .foregroundStyle(Palette.text3)

                appearanceCard
                sidebarCard
                reminderCard
                syncCard
                if !client.conflicts.isEmpty {
                    conflictCard
                }

                Text("DayBar 4.1.0 (macOS)")
                    .font(.system(size: 10.5))
                    .foregroundStyle(Palette.text3)
                    .frame(maxWidth: .infinity, alignment: .center)
                    .padding(.top, 4)
            }
            .padding(20)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .frame(minWidth: 560, idealWidth: 640)
        .background(Palette.bg)
        .onAppear(perform: syncFromClient)
        .onReceive(client.$settings) { _ in syncFromClient() }
        .onChange(of: darkTheme) { _, _ in pushSettings() }
        .onChange(of: fontScale) { _, _ in scheduleCommit() }
        .onChange(of: textColorIndex) { _, _ in pushSettings() }
        .onChange(of: sidebarOpacity) { _, _ in scheduleCommit() }
        .onChange(of: sidebarBlur) { _, _ in scheduleCommit() }
        .onChange(of: sidebarRowGap) { _, _ in scheduleCommit() }
        .onChange(of: sidebarLocked) { _, _ in pushSettings() }
        .onChange(of: remindEnabled) { _, _ in pushSettings() }
        .task {
            await client.reloadSync()
            await client.reloadConflicts()
        }
        .sheet(isPresented: $showLogin) {
            LoginView(client: client, onDone: { showLogin = false })
                .frame(minWidth: 460, minHeight: 440)
        }
    }

    // MARK: 外观

    private var appearanceCard: some View {
        SettingsCard("外观", "深色主题会同时切换工作台与常驻条的底色。") {
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 8) {
                    Text("主题")
                        .font(.system(size: 11))
                        .foregroundStyle(Palette.text3)
                        .frame(width: 72, alignment: .leading)
                    themeButton("浅色", active: !darkTheme) { darkTheme = false }
                    themeButton("深色", active: darkTheme) { darkTheme = true }
                }
                sliderRow("字体大小", value: $fontScale, range: 0.85...1.5,
                          display: String(format: "%.2f×", fontScale))
                HStack(spacing: 10) {
                    Text("字体颜色")
                        .font(.system(size: 11))
                        .foregroundStyle(Palette.text3)
                        .frame(width: 72, alignment: .leading)
                    ForEach(Self.textChoices.indices, id: \.self) { i in
                        let choice = Self.textChoices[i]
                        Button {
                            textColorIndex = i
                        } label: {
                            Circle()
                                .fill(choice.1)
                                .frame(width: 26, height: 26)
                                .overlay(
                                    Circle().stroke(
                                        textColorIndex == i ? Palette.accent : Palette.line,
                                        lineWidth: textColorIndex == i ? 3 : 1
                                    )
                                )
                        }
                        .buttonStyle(.plain)
                        .help(choice.0)
                    }
                    Spacer(minLength: 0)
                }
            }
        }
    }

    // MARK: 常驻条

    private var sidebarCard: some View {
        SettingsCard("常驻条", "常驻条的外观与本机桌面融合；0 = 不糊的纯色半透明，越大越像磨砂玻璃。") {
            VStack(alignment: .leading, spacing: 12) {
                sliderRow("不透明度", value: $sidebarOpacity, range: 0.35...1.0,
                          display: String(format: "%.0f%%", sidebarOpacity * 100))
                sliderRow("模糊度", value: $sidebarBlur, range: 0...100,
                          display: String(format: "%.0f", sidebarBlur))
                sliderRow("行间距", value: $sidebarRowGap, range: 0...12,
                          display: String(format: "%.0f", sidebarRowGap))
                Toggle("锁定常驻条位置（锁定后不可拖动 / 缩放）", isOn: $sidebarLocked)
                    .toggleStyle(.switch)
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.text2)
            }
        }
    }

    // MARK: 提醒与日历共享

    private var reminderCard: some View {
        SettingsCard("提醒与日历共享", "本地提醒默认开启；和 Outlook / 手机日历共享时导出 .ics 导入或订阅即可。") {
            VStack(alignment: .leading, spacing: 10) {
                Toggle("任务到期时弹提醒", isOn: $remindEnabled)
                    .toggleStyle(.switch)
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.text2)

                HStack(spacing: 8) {
                    plainButton("导出日历 .ics") {
                        Task {
                            icsHint = "正在导出…"
                            if let path = await client.exportICS() {
                                icsHint = "已导出：\(path)"
                            } else {
                                icsHint = "导出失败，请确认后台服务已启动。"
                            }
                        }
                    }
                    plainButton("备份数据") {
                        Task {
                            backupHint = "正在备份…"
                            if let path = await client.backup() {
                                backupHint = "已备份：\(path)"
                            } else {
                                backupHint = "备份失败，请确认后台服务已启动。"
                            }
                        }
                    }
                    plainButton("打开数据目录") {
                        Task { await client.openDataDir() }
                    }
                    Spacer(minLength: 0)
                }

                if !icsHint.isEmpty {
                    Text(icsHint)
                        .font(.system(size: 10.5))
                        .foregroundStyle(icsHint.hasPrefix("已导出") ? Palette.green : Palette.text3)
                        .fixedSize(horizontal: false, vertical: true)
                }
                if !backupHint.isEmpty {
                    Text(backupHint)
                        .font(.system(size: 10.5))
                        .foregroundStyle(backupHint.hasPrefix("已备份") ? Palette.green : Palette.text3)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Text("数据目录：~/Library/Application Support/DayBar")
                    .font(.system(size: 10.5))
                    .foregroundStyle(Palette.text3)
            }
        }
    }

    // MARK: 云同步

    private var syncCard: some View {
        SettingsCard("云同步", "任务与账号级偏好在多台电脑间同步；不登录则完全本地使用，数据不上传。") {
            VStack(alignment: .leading, spacing: 10) {
                kvRow("状态", statusLabel, tint: statusTint)
                kvRow("服务器", client.syncStatus.serverUrl ?? "—")
                kvRow("账号", client.syncStatus.account ?? "—")
                kvRow("待推送", "\(client.syncStatus.pendingOps ?? 0) 条")
                if client.syncStatus.lastSyncAt != nil {
                    kvRow("上次同步", lastSyncText)
                }
                if let err = client.syncStatus.lastError, !err.isEmpty {
                    Text(err)
                        .font(.system(size: 10.5))
                        .foregroundStyle(Palette.red)
                        .fixedSize(horizontal: false, vertical: true)
                }

                HStack(spacing: 8) {
                    if isLoggedIn {
                        plainButton("立即同步") {
                            Task { await client.forceSync() }
                        }
                        plainButton("退出登录", tint: Palette.red) {
                            Task {
                                await client.logout()
                                await client.reloadSync()
                            }
                        }
                    } else {
                        plainButton("登录", primary: true) { showLogin = true }
                    }
                    Spacer(minLength: 0)
                }

                if !isLoggedIn {
                    Text("多台电脑同步：登录你自己部署的 DayBar 服务器；凭据只保存在本机。")
                        .font(.system(size: 10.5))
                        .foregroundStyle(Palette.text3)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }

    // MARK: 冲突归档

    private var conflictCard: some View {
        SettingsCard("冲突归档", "冲突时以服务器版本为准，你的本地修改进归档（共 \(client.conflicts.count) 条）。") {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(client.conflicts) { c in
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "exclamationmark.triangle")
                            .font(.system(size: 11))
                            .foregroundStyle(Palette.orange)
                        VStack(alignment: .leading, spacing: 2) {
                            Text("\(c.entity) · \(c.reason)")
                                .font(.system(size: 11.5))
                                .foregroundStyle(Palette.text)
                            Text(conflictTime(c))
                                .font(.system(size: 10))
                                .foregroundStyle(Palette.text3)
                        }
                        Spacer(minLength: 0)
                        Text(c.entityId)
                            .font(.system(size: 10, design: .monospaced))
                            .foregroundStyle(Palette.text3)
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                }
            }
        }
    }

    // MARK: 同步状态映射

    private var isLoggedIn: Bool {
        let s = client.syncStatus
        if let account = s.account, !account.isEmpty { return true }
        return s.state != "disabled"
    }

    private var statusLabel: String {
        switch client.syncStatus.state {
        case "idle": return "已同步"
        case "syncing": return "同步中"
        case "offline": return "离线"
        case "error": return "出错"
        default: return "未登录"
        }
    }

    private var statusTint: Color {
        switch client.syncStatus.state {
        case "idle": return Palette.green
        case "syncing": return Palette.accent
        case "offline": return Palette.orange
        case "error": return Palette.red
        default: return Palette.text3
        }
    }

    private var lastSyncText: String {
        guard let d = Epoch.date(client.syncStatus.lastSyncAt) else { return "—" }
        return d.formatted(date: .abbreviated, time: .shortened)
    }

    private func conflictTime(_ c: ConflictDTO) -> String {
        guard let d = Epoch.date(c.at) else { return "时间未知" }
        return d.formatted(date: .abbreviated, time: .shortened)
    }

    // MARK: 复用的小组件

    private func themeButton(_ label: String, active: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(.system(size: 12, weight: active ? .semibold : .regular))
                .foregroundStyle(active ? Color.white : Palette.text2)
                .padding(.horizontal, 18)
                .padding(.vertical, 6)
                .background(
                    RoundedRectangle(cornerRadius: 8)
                        .fill(active ? Palette.accent : Palette.grayLight)
                )
        }
        .buttonStyle(.plain)
    }

    private func sliderRow(_ label: String, value: Binding<Double>, range: ClosedRange<Double>, display: String) -> some View {
        HStack(spacing: 12) {
            Text(label)
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
                .frame(width: 72, alignment: .leading)
            Slider(value: value, in: range)
                .frame(width: 260)
            Text(display)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(Palette.accent)
                .frame(width: 56, alignment: .leading)
            Spacer(minLength: 0)
        }
    }

    private func kvRow(_ key: String, _ value: String, tint: Color = Palette.text2) -> some View {
        HStack(spacing: 8) {
            Text(key)
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
                .frame(width: 72, alignment: .leading)
            Text(value)
                .font(.system(size: 12))
                .foregroundStyle(tint)
                .lineLimit(1)
                .truncationMode(.middle)
            Spacer(minLength: 0)
        }
    }

    private func plainButton(_ label: String, tint: Color = Palette.text2, primary: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(.system(size: 11.5, weight: primary ? .semibold : .regular))
                .foregroundStyle(primary ? Color.white : tint)
                .padding(.horizontal, 14)
                .padding(.vertical, 5)
                .background(
                    RoundedRectangle(cornerRadius: 7)
                        .fill(primary ? Palette.accent : Palette.card)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 7)
                        .stroke(primary ? Color.clear : Palette.line, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
    }

    // MARK: 设置回写

    /// 后台推来的设置（含自己刚存的回灌）同步进本地副本；值相同则不会触发 onChange。
    private func syncFromClient() {
        let s = client.settings
        if abs(fontScale - s.fontScale) > 0.0001 { fontScale = s.fontScale }
        if darkTheme != s.darkTheme { darkTheme = s.darkTheme }
        if textColorIndex != s.textColorIndex { textColorIndex = s.textColorIndex }
        if abs(sidebarOpacity - s.sidebarOpacity) > 0.0001 { sidebarOpacity = s.sidebarOpacity }
        if abs(sidebarBlur - s.sidebarBlur) > 0.0001 { sidebarBlur = s.sidebarBlur }
        if abs(sidebarRowGap - s.sidebarRowGap) > 0.0001 { sidebarRowGap = s.sidebarRowGap }
        if sidebarLocked != s.sidebarLocked { sidebarLocked = s.sidebarLocked }
        if remindEnabled != s.remindEnabled { remindEnabled = s.remindEnabled }
    }

    /// 滑块拖动期间合并写入：停手 250ms 后落盘一次。
    private func scheduleCommit() {
        commitTask?.cancel()
        commitTask = Task {
            try? await Task.sleep(nanoseconds: 250_000_000)
            guard !Task.isCancelled else { return }
            pushSettings()
        }
    }

    private func pushSettings() {
        var s = client.settings
        s.darkTheme = darkTheme
        s.fontScale = (fontScale * 100).rounded() / 100
        s.textColorIndex = textColorIndex
        s.sidebarOpacity = (sidebarOpacity * 100).rounded() / 100
        s.sidebarBlur = sidebarBlur.rounded()
        s.sidebarRowGap = sidebarRowGap.rounded()
        s.sidebarLocked = sidebarLocked
        s.remindEnabled = remindEnabled
        guard differs(s) else { return }
        Task { await client.saveSettings(s) }
    }

    private func differs(_ s: SettingsDTO) -> Bool {
        let old = client.settings
        return abs(s.fontScale - old.fontScale) > 0.0001
            || s.darkTheme != old.darkTheme
            || s.textColorIndex != old.textColorIndex
            || abs(s.sidebarOpacity - old.sidebarOpacity) > 0.0001
            || abs(s.sidebarBlur - old.sidebarBlur) > 0.0001
            || abs(s.sidebarRowGap - old.sidebarRowGap) > 0.0001
            || s.sidebarLocked != old.sidebarLocked
            || s.remindEnabled != old.remindEnabled
    }
}

// MARK: - 设置卡片

private struct SettingsCard<Content: View>: View {
    private let title: String
    private let subtitle: String
    private let content: Content

    init(_ title: String, _ subtitle: String, @ViewBuilder content: () -> Content) {
        self.title = title
        self.subtitle = subtitle
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title)
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(Palette.text)
            Text(subtitle)
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
                .fixedSize(horizontal: false, vertical: true)
            content
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 12).fill(Palette.card))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Palette.line, lineWidth: 1))
    }
}
