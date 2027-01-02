import SwiftUI
import AppKit
import Combine

// 设置页 —— 对应 Windows 端 Views/SettingsView.cs。
//
// 分组：外观 / 提醒与共享 / 云同步 / 冲突归档。
// 改动走「本地 @State 副本 + onChange 同步」：拖动时只动本地值，停下来才落盘，
// 避免每个 tick 一次 IPC 把后台刷爆（也避免回灌把正在拖的滑块拽回去）。
//
// ⚠️ Windows 端的「常驻条」设置（不透明度/模糊度/行间距/锁定）在 macOS **不适用**——
// 常驻形态是 WidgetKit 桌面小组件 + 菜单栏，没有贴边悬浮窗，所以这里不再提供。
//
// 面板上只留能操作的东西：分组说明直接展开在板块标题下方（不用小 i 悬停提示），
// 行内的细节解释（如「到期提醒」的档位规则）才收进小 i 图标。

struct SettingsView: View {
    @ObservedObject var client: DayBarClient

    @State private var themeMode = "system"
    @State private var fontScale = 1.0
    @State private var textColorIndex = 0
    @State private var remindEnabled = true
    /// 系统通知有没有被授权（没授权的话提醒一条都不会响）
    @State private var notifyAuthorized = true

    /// 刚推给服务端、还没被服务端确认的那几项。
    /// 服务端回灌时若值对不上，就以本地为准（见 syncFromClient）。
    @State private var inflightThemeMode: String?
    @State private var inflightFontScale: Double?
    @State private var inflightTextColorIndex: Int?
    @State private var inflightRemindEnabled: Bool?

    @State private var showLogin = false
    @State private var icsHint = ""
    @State private var backupHint = ""
    /// 「打开数据目录」失败原因（成功时保持空，不占位置）。
    @State private var dataDirHint = ""
    @State private var commitTask: Task<Void, Never>?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("设置")
                    .font(Palette.font(22, weight: .bold))
                    .foregroundStyle(Palette.title)
                Text("所有修改将自动保存。")
                    .font(Palette.font(11.5))
                    .foregroundStyle(Palette.text3)

                appearanceCard
                reminderCard
                syncCard
                if !client.conflicts.isEmpty {
                    conflictCard
                }

                Text("DayBar \(appVersion) (macOS)")
                    .font(Palette.font(10.5))
                    .foregroundStyle(Palette.text3)
                    .frame(maxWidth: .infinity, alignment: .center)
                    .padding(.top, 4)
            }
            .padding(PageMetrics.inset)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .frame(minWidth: 560, idealWidth: 640)
        .background(Palette.bg)
        .onAppear(perform: syncFromClient)
        .onReceive(client.$settings) { _ in syncFromClient() }
        // 改主题 / 字号 / 颜色都**立即**落到运行时，再落盘。
        // 以前是等服务端回声才生效，中间隔了一次 IPC 往返，
        // 表现就是「点了没反应、或者闪一下才变」。
        .onChange(of: themeMode) { _, new in
            ThemeRuntime.applyThemeMode(new)
            pushSettings()
        }
        .onChange(of: fontScale) { _, new in
            ThemeRuntime.applyFontScale(new)     // 拖动过程中即时预览
            scheduleCommit()
        }
        .onChange(of: textColorIndex) { _, new in
            ThemeRuntime.applyTextColorIndex(new)
            pushSettings()
        }
        .onChange(of: remindEnabled) { _, _ in pushSettings() }
        .task {
            await client.reloadSync()
            await client.reloadConflicts()
            await refreshNotifyAuthorization()
        }
        .sheet(isPresented: $showLogin) {
            LoginView(client: client, onDone: { showLogin = false })
                .frame(minWidth: 460, minHeight: 440)
        }
    }

    // MARK: 外观

    /// 版本号从 Info.plist 读，不写死在代码里。
    ///
    /// 之前这里硬编码 "DayBar 0.1.0 (macOS)"，每次发版都得记得改，
    /// 漏改就出现「已经是 0.1.2 了，设置页还写着 0.1.0」——不报错，只是信息是错的。
    /// 打包脚本（build.sh）会把版本号写进 CFBundleShortVersionString，直接读它即可。
    private var appVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
    }

    private var appearanceCard: some View {
        // 说明文字直接展开在标题下方（不再是标题旁的小 i 悬停提示）。
        SettingsCard("外观",
                     info: "外观设置只保存于本地，不进行云同步。主题、字号和配色方案修改后立即生效。配色方案只改变强调色，正文颜色跟随主题。") {
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 8) {
                    Text("主题")
                        .font(Palette.font(12, weight: .medium))
                        .foregroundStyle(Palette.text)
                        .frame(width: 72, alignment: .leading)
                    themeButton("跟随系统", active: themeMode == "system") { themeMode = "system" }
                    themeButton("浅色", active: themeMode == "light") { themeMode = "light" }
                    themeButton("深色", active: themeMode == "dark") { themeMode = "dark" }
                }
                // macOS 没有常驻条，原来那条悬停说明（含常驻条放大）不适用，按用户要求去掉小 i。
                sliderRow("字体大小", value: $fontScale, range: ThemeRuntime.fontScaleRange,
                          display: String(format: "%.2f×", fontScale))
                HStack(spacing: 6) {
                    Text("配色方案")
                        .font(Palette.font(12, weight: .medium))
                        .foregroundStyle(Palette.text)
                        .frame(width: 72, alignment: .leading)
                    ForEach(Palette.textChoicesDisplayOrder, id: \.self) { i in
                        let choice = Palette.textChoices[i]
                        Button {
                            textColorIndex = i
                        } label: {
                            Circle()
                                .fill(choice.color)
                                .frame(width: 22, height: 22)
                                .overlay(
                                    Circle().stroke(
                                        textColorIndex == i ? Palette.scheme : Palette.line,
                                        lineWidth: textColorIndex == i ? 3 : 1
                                    )
                                )
                        }
                        .buttonStyle(.plain)
                        .help(choice.name)
                    }
                    Spacer(minLength: 0)
                }
            }
        }
    }

    // MARK: 提醒与共享

    private var reminderCard: some View {
        // 板块名按用户确认改回「提醒与共享」；标题下方的说明只留一句定位，
        // 详细规则在各设置项里（不再写一大段）。
        SettingsCard("提醒与共享",
                     info: "任务提醒与数据共享。") {
            VStack(alignment: .leading, spacing: 10) {
                // 「到期提醒」一行：标题 → 悬停小 i → 间隔 → 开关。
                //
                // 标题与开关之间的空隙由 Spacer 撑开；小 i 紧跟标题、离开关有一段距离，
                // 免得鼠标在小 i 上悬停时手一抖就压到开关。
                HStack(spacing: 4) {
                    Text("到期提醒")
                        .font(Palette.font(12, weight: .medium))
                        .foregroundStyle(Palette.text)
                    InfoTip(text: "未设定结束时间的任务：每日09:00提醒，直至完成。设定结束时间的任务：提前 1 天、1 小时、15 分钟、到期各提醒一次，逾期后每日06:00-21:00期间每3小时提醒一次。")
                    Spacer(minLength: 0)
                    Toggle("", isOn: $remindEnabled)
                        .toggleStyle(.switch)
                        .labelsHidden()
                        .accessibilityLabel("到期提醒")
                }

                // 系统通知没授权的话，提醒一条都不会响——必须让用户看见。
                if !notifyAuthorized {
                    HStack(spacing: 8) {
                        Image(systemName: "bell.slash")
                            .font(Palette.font(11, weight: .medium))
                            .foregroundStyle(Palette.red)
                        Text("系统通知未授权，DayBar 到期时不会弹提醒。")
                            .font(Palette.font(11))
                            .foregroundStyle(Palette.text2)
                        Spacer(minLength: 0)
                        plainButton("去开启") { NotificationPresenter.openNotificationSettings() }
                    }
                    .padding(.vertical, 6)
                    .padding(.horizontal, 10)
                    .background(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .fill(Palette.red.opacity(0.08))
                    )
                }

                // 四个按钮自己就是提示区（按钮上悬停即出说明），旁边不再摆小 i 图标。
                HStack(spacing: 10) {
                    plainButton("发送测试通知",
                                help: "先确认系统通知已授权，否则到期时不会响。") {
                        NotificationPresenter.postTest()
                        Task {
                            try? await Task.sleep(nanoseconds: 600_000_000)
                            await refreshNotifyAuthorization()
                        }
                    }
                    plainButton("导出日历 .ics",
                                help: "Outlook：文件 → 打开 → 导入 .ics。想双向同步就订阅这个文件，之后重新导出覆盖即可。") {
                        Task {
                            icsHint = "正在导出…"
                            if let path = await client.exportICS() {
                                icsHint = "已导出：\(path)"
                            } else {
                                icsHint = "导出失败，请确认后台服务已启动。"
                            }
                        }
                    }
                    plainButton("备份数据",
                                help: "备份写在数据目录里。恢复时先退出 DayBar，用备份文件覆盖 daybar.db 再打开。") {
                        Task {
                            backupHint = "正在备份…"
                            if let path = await client.backup() {
                                backupHint = "已备份：\(path)"
                            } else {
                                backupHint = "备份失败，请确认后台服务已启动。"
                            }
                        }
                    }
                    plainButton("打开数据目录",
                                help: "在访达中打开数据目录（数据库、备份、导出的 .ics 都在这里）。") {
                        openDataDir()
                    }
                    Spacer(minLength: 0)
                }

                if !icsHint.isEmpty {
                    Text(icsHint)
                        .font(Palette.font(10.5))
                        .foregroundStyle(icsHint.hasPrefix("已导出") ? Palette.green : Palette.text3)
                        .fixedSize(horizontal: false, vertical: true)
                }
                if !backupHint.isEmpty {
                    Text(backupHint)
                        .font(Palette.font(10.5))
                        .foregroundStyle(backupHint.hasPrefix("已备份") ? Palette.green : Palette.text3)
                        .fixedSize(horizontal: false, vertical: true)
                }
                if !dataDirHint.isEmpty {
                    Text(dataDirHint)
                        .font(Palette.font(10.5))
                        .foregroundStyle(Palette.red)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }

    // MARK: 云同步

    private var syncCard: some View {
        // 说明文字直接展开在标题下方（不再是标题旁的小 i 悬停提示）。
        SettingsCard("云同步",
                     info: "登录自部署的 DayBar 服务器，实现任务数据多端同步。仅本地使用，则无需登录。") {
            VStack(alignment: .leading, spacing: 10) {
                kvRow("状态", statusLabel, tint: statusTint)
                kvRow("服务器", client.syncStatus.serverUrl ?? "—")
                kvRow("账号", client.syncStatus.account ?? "—")
                kvRow("待推送", "\(client.syncStatus.pendingOps ?? 0) 条")
                if client.syncStatus.lastSyncAt != nil {
                    kvRow("上次同步", lastSyncText)
                }
                if let err = statusErrorText {
                    Text(err)
                        .font(Palette.font(10.5))
                        .foregroundStyle(Palette.red)
                        .fixedSize(horizontal: false, vertical: true)
                }

                HStack(spacing: 8) {
                    if authExpired {
                        // 登录过期：给「重新登录」。让用户去点「立即同步」只会再失败一次，
                        // 而「退出登录」会把账号行也清掉，下次还得从头填。
                        plainButton("重新登录", primary: true) { showLogin = true }
                    } else if isLoggedIn {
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
            }
        }
    }

    // MARK: 冲突归档

    private var conflictCard: some View {
        SettingsCard("冲突归档",
                     subtitle: "冲突时以服务器为准，本地改动留在这里，共 \(client.conflicts.count) 条。",
                     info: "归档里的内容不会自动合并；确认不需要了可以清空。") {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(client.conflicts) { c in
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "exclamationmark.triangle")
                            .font(Palette.font(11))
                            .foregroundStyle(Palette.orange)
                        VStack(alignment: .leading, spacing: 2) {
                            Text("\(c.entity) · \(c.reason)")
                                .font(Palette.font(11.5))
                                .foregroundStyle(Palette.text)
                            Text(conflictTime(c))
                                .font(Palette.font(10))
                                .foregroundStyle(Palette.text3)
                        }
                        Spacer(minLength: 0)
                        Text(c.entityId)
                            .font(Palette.font(10, design: .monospaced))
                            .foregroundStyle(Palette.text3)
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                }
            }
        }
    }

    // MARK: 同步状态映射

    /// 登录已过期：token 被服务器拒了，必须重新登录才能继续同步。
    ///
    /// 这跟一般错误不一样：一般错误等一会儿自己会好，
    /// 界面只写「出错」会让人以为是程序坏了。
    private var authExpired: Bool { client.syncStatus.authExpired }

    /// 是否处于「已登录且会话可用」状态。
    ///
    /// 以同步状态为准，不要只看账号名：token 过期时账号行还在
    /// （好让界面显示是谁），但会话已经不能用了——这时必须给「登录」按钮，
    /// 否则用户看到「登录已过期」却没法重新登录。
    private var isLoggedIn: Bool {
        client.syncStatus.state != "disabled"
    }

    private var statusLabel: String {
        if authExpired { return "登录已过期" }
        switch client.syncStatus.state {
        case "idle": return "已同步"
        case "syncing": return "同步中"
        case "offline": return "离线"
        case "error": return "出错"
        default: return "未登录"
        }
    }

    private var statusTint: Color {
        if authExpired { return Palette.orange }
        switch client.syncStatus.state {
        case "idle": return Palette.green
        case "syncing": return Palette.accent
        case "offline": return Palette.orange
        case "error": return Palette.red
        default: return Palette.text3
        }
    }

    /// 状态下面那行红字：登录过期说人话，其余显示后台给的原文。
    private var statusErrorText: String? {
        if authExpired { return "登录已过期，请重新登录后继续同步。" }
        guard let err = client.syncStatus.lastError, !err.isEmpty else { return nil }
        return err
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
                .font(Palette.font(12, weight: active ? .semibold : .regular))
                .foregroundStyle(active ? Palette.onScheme : Palette.text2)
                .padding(.horizontal, 18)
                .padding(.vertical, 6)
                .background(
                    RoundedRectangle(cornerRadius: 8)
                        .fill(active ? Palette.scheme : Palette.grayLight)
                )
        }
        .buttonStyle(.plain)
    }

    private func sliderRow(_ label: String, value: Binding<Double>, range: ClosedRange<Double>,
                           display: String, info: String? = nil) -> some View {
        HStack(spacing: 12) {
            HStack(spacing: 4) {
                Text(label)
                    .font(Palette.font(12, weight: .medium))
                    .foregroundStyle(Palette.text)
                if let info {
                    InfoTip(text: info)
                }
            }
            .frame(width: 72, alignment: .leading)
            Slider(value: value, in: range)
                .frame(width: 260)
            Text(display)
                .font(Palette.font(12, weight: .semibold))
                .foregroundStyle(Palette.scheme)
                .frame(width: 56, alignment: .leading)
            Spacer(minLength: 0)
        }
    }

    private func kvRow(_ key: String, _ value: String, tint: Color = Palette.text2) -> some View {
        HStack(spacing: 8) {
            Text(key)
                .font(Palette.font(12, weight: .medium))
                .foregroundStyle(Palette.text)
                .frame(width: 72, alignment: .leading)
            Text(value)
                .font(Palette.font(12))
                .foregroundStyle(tint)
                .lineLimit(1)
                .truncationMode(.middle)
            Spacer(minLength: 0)
        }
    }

    /// 设置页的小按钮（共享样式见 DayBarStyle）。
    ///
    /// - Parameter help: 悬停提示，非空时按钮本身就是提示区。
    private func plainButton(_ label: String, tint: Color = Palette.text2, primary: Bool = false,
                             help: String? = nil, action: @escaping () -> Void) -> some View {
        FlatButton(label: label,
                   tint: tint,
                   primary: primary,
                   fontSize: 11.5,
                   horizontalPadding: 14,
                   verticalPadding: 5,
                   cornerRadius: 7,
                   help: help) {
            action()
        }
    }

    /// 在访达里打开数据目录。
    ///
    /// ⚠️ 以前这里只向 agent 要了一下 `dataDir` 的路径就把结果丢了，
    /// 没有任何打开动作——按钮「点了没反应」就是这个原因。
    ///
    /// 路径必须问 agent（`--data-dir` 可以把数据目录指到别处），不能写死
    /// `~/Library/Application Support/DayBar`；拿不到路径、或目录不存在时给一行红字，
    /// 不再静默失败。
    private func openDataDir() {
        Task {
            guard let path = await client.dataDirPath() else {
                dataDirHint = "拿不到数据目录路径，请确认后台服务已启动。"
                return
            }
            let url = URL(fileURLWithPath: path)
            var isDir: ObjCBool = false
            guard FileManager.default.fileExists(atPath: path, isDirectory: &isDir), isDir.boolValue else {
                dataDirHint = "数据目录不存在：\(path)"
                return
            }
            // activateFileViewerSelecting 会把访达窗口拿到最前并选中该目录
            // （用户刚点了按钮，期望看到窗口弹出来，而不是在后台悄悄打开）。
            NSWorkspace.shared.activateFileViewerSelecting([url])
            dataDirHint = ""
        }
    }

    // MARK: 设置回写

    /// 后台推来的设置（含自己刚存的回灌）同步进本地副本；值相同则不会触发 onChange。
    ///
    /// 注意：这里**不**无条件采纳服务端的值。服务端可能还没收到我们刚推的那一份
    /// （同步有延迟、或另一台设备改了同一项），无条件采纳会让界面在
    /// 「本地值 / 服务端旧值」之间来回跳——就是用户看到的「点一下闪个不停」。
    /// 所以刚推上去、还没被确认的那几项，以本地为准。
    private func syncFromClient() {
        let s = client.settings
        // 服务端已经是我们推的那个值 → 确认完毕，解除保护，
        // 之后别的设备改设置也能正常同步进来。
        if let inf = inflightThemeMode, inf == s.themeMode { inflightThemeMode = nil }
        if let inf = inflightFontScale, inf == s.fontScale { inflightFontScale = nil }
        if let inf = inflightTextColorIndex, inf == s.textColorIndex { inflightTextColorIndex = nil }
        if let inf = inflightRemindEnabled, inf == s.remindEnabled { inflightRemindEnabled = nil }

        themeMode = prefer(inflightThemeMode, server: s.themeMode, local: themeMode)
        fontScale = prefer(inflightFontScale, server: s.fontScale, local: fontScale)
        textColorIndex = prefer(inflightTextColorIndex, server: s.textColorIndex, local: textColorIndex)
        remindEnabled = prefer(inflightRemindEnabled, server: s.remindEnabled, local: remindEnabled)
    }

    /// 在途值还在、且服务端还没追上 → 保留本地；否则采纳服务端。
    private func prefer<T: Equatable>(_ inflight: T?, server: T, local: T) -> T {
        guard let inflight, inflight != server else { return server }
        return local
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
        s.themeMode = themeMode
        s.fontScale = (fontScale * 100).rounded() / 100
        s.textColorIndex = textColorIndex
        s.remindEnabled = remindEnabled
        // 常驻条相关字段（sidebar*）macOS 不用，但原样带回：
        // 它们和外观一样是「设备级」设置（0.1.2 起只存本机、不进云同步），
        // 回带上只是保持 agent 本地库里那份值不被默认值覆盖。
        guard differs(s) else { return }
        // 记录「在途」值：服务端回灌时用它挡掉旧值。
        inflightThemeMode = s.themeMode
        inflightFontScale = s.fontScale
        inflightTextColorIndex = s.textColorIndex
        inflightRemindEnabled = s.remindEnabled
        Task { await client.saveSettings(s) }
    }

    private func differs(_ s: SettingsDTO) -> Bool {
        let old = client.settings
        return abs(s.fontScale - old.fontScale) > 0.0001
            || s.themeMode != old.themeMode
            || s.textColorIndex != old.textColorIndex
            || s.remindEnabled != old.remindEnabled
    }

    /// 读系统通知授权状态：被拒了要在设置页明确告诉用户，
    /// 否则「到期没反应」会变成一件查不出原因的事。
    private func refreshNotifyAuthorization() async {
        let status = await NotificationPresenter.authorizationStatus()
        notifyAuthorized = (status == .authorized || status == .provisional)
    }
}

// MARK: - 说明小图标

/// 小 i 图标：解释性文字收进悬停提示，面板上只留操作项。
struct InfoTip: View {
    let text: String

    var body: some View {
        Image(systemName: "info.circle")
            .font(Palette.font(10))
            .foregroundStyle(Palette.text3)
            .help(text)
    }
}

// MARK: - 设置卡片

/// 设置页的分组卡片。
///
/// `info` 不再挂在标题旁的小 i 图标上，而是**直接展开在标题下方**：
/// 解释性文字藏着不写，用户根本不知道「配色方案只改强调色」这类前提；
/// 展开占一行，换来的是不用悬停就能读到。
private struct SettingsCard<Content: View>: View {
    private let title: String
    private let subtitle: String?
    private let info: String?
    private let content: Content

    init(_ title: String, subtitle: String? = nil, info: String? = nil,
         @ViewBuilder content: () -> Content) {
        self.title = title
        self.subtitle = subtitle
        self.info = info
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title)
                .font(Palette.font(14, weight: .semibold))
                .foregroundStyle(Palette.title)
            if let info {
                Text(info)
                    .font(Palette.font(11))
                    .foregroundStyle(Palette.text3)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if let subtitle {
                Text(subtitle)
                    .font(Palette.font(11))
                    .foregroundStyle(Palette.text3)
                    .fixedSize(horizontal: false, vertical: true)
            }
            content
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 12).fill(Palette.card))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Palette.line, lineWidth: 1))
    }
}
