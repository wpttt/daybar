import SwiftUI

// 自然语言快速录入 —— 对应 Windows 端 Views/QuickAddWindow.cs。
//
// 解析在后台（.NET 的 QuickParse）完成，这里只做输入、实时预览与保存。
// 输入变化 200ms 后才请求解析，避免每敲一个字就过一次 IPC。

struct QuickAddView: View {
    @ObservedObject var client: DayBarClient
    var onClose: () -> Void

    @State private var text = ""
    @State private var parsed: QuickParseDTO?
    @State private var errorText = ""
    @FocusState private var inputFocused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("快速录入")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(Palette.text)
            Text("一句话就能建任务，回车保存，Esc 取消。")
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)

            TextField("例：明天 10:00 预算评审 90分钟 工作 高", text: $text)
                .textFieldStyle(.roundedBorder)
                .font(.system(size: 14))
                .focused($inputFocused)
                .onSubmit { save() }

            preview
                .frame(maxWidth: .infinity, minHeight: 34, alignment: .topLeading)

            Text("可用写法：今天/明天/周三/12月20日 · 10:00 / 10点半 · 30分钟 / 1小时 · 工作 学习 生活 个人 · 高 中 低 · #项目")
                .font(.system(size: 10))
                .foregroundStyle(Palette.text3)
                .fixedSize(horizontal: false, vertical: true)

            HStack(spacing: 8) {
                Spacer(minLength: 8)
                plainButton("取消", primary: false) { onClose() }
                plainButton("保存", primary: true) { save() }
            }
        }
        .padding(18)
        .frame(width: 470)
        .background(Palette.bg)
        .task(id: text) { await refreshPreview() }
        .onAppear { inputFocused = true }
        .onExitCommand { onClose() }
    }

    // MARK: 预览

    @ViewBuilder
    private var preview: some View {
        if !errorText.isEmpty {
            Text(errorText)
                .font(.system(size: 11))
                .foregroundStyle(Palette.red)
                .fixedSize(horizontal: false, vertical: true)
        } else if let p = parsed, !p.title.isEmpty {
            summary(p)
                .font(.system(size: 11.5))
                .fixedSize(horizontal: false, vertical: true)
        } else {
            Text("输入后可实时看到解析结果")
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
        }
    }

    /// 摘要行：标题=… · 开始=… · 结束=… · 分类=… · 优先级=…
    private func summary(_ p: QuickParseDTO) -> Text {
        var line = Text("标题=\(p.title)").foregroundStyle(Palette.text)
        line = line + Text("  ·  开始=\(startText(p.startAt))").foregroundStyle(Palette.text2)
        if p.hasDeadline {
            line = line + Text("  ·  结束=\(dueText(p.dueAt, startAt: p.startAt))").foregroundStyle(Palette.text2)
        } else {
            line = line + Text("  ·  无期限").foregroundStyle(Palette.text3)
        }
        line = line + Text("  ·  分类=\(p.category)").foregroundStyle(Palette.category(p.category))
        line = line + Text("  ·  优先级=\(priorityName(p.priority))").foregroundStyle(Palette.priority(p.priority))
        if let project = p.project, !project.isEmpty {
            line = line + Text("  ·  #\(project)").foregroundStyle(Palette.text2)
        }
        return line
    }

    private func startText(_ ms: Int64?) -> String {
        guard let d = Epoch.date(ms) else { return "—" }
        return "\(dayText(d)) \(clockText(d))"
    }

    private func dueText(_ ms: Int64?, startAt: Int64?) -> String {
        guard let d = Epoch.date(ms) else { return "—" }
        if let s = Epoch.date(startAt), Calendar.current.isDate(d, inSameDayAs: s) {
            return clockText(d)
        }
        return "\(dayText(d)) \(clockText(d))"
    }

    private func dayText(_ d: Date) -> String {
        let cal = Calendar.current
        if cal.isDateInToday(d) { return "今天" }
        if cal.isDateInTomorrow(d) { return "明天" }
        if cal.isDateInYesterday(d) { return "昨天" }
        return d.formatted(.dateTime.month().day())
    }

    private func clockText(_ d: Date) -> String {
        d.formatted(.dateTime.hour().minute())
    }

    private func priorityName(_ p: Int) -> String {
        switch p {
        case 0: return "高"
        case 1: return "中"
        default: return "低"
        }
    }

    private func plainButton(_ label: String, primary: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(.system(size: 12, weight: primary ? .semibold : .regular))
                .foregroundStyle(primary ? Color.white : Palette.text2)
                .padding(.horizontal, 18)
                .padding(.vertical, 6)
                .background(
                    RoundedRectangle(cornerRadius: 8)
                        .fill(primary ? Palette.accent : Palette.card)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 8)
                        .stroke(primary ? Color.clear : Palette.line, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
    }

    // MARK: 解析与保存

    private func refreshPreview() async {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            parsed = nil
            errorText = ""
            return
        }
        // 防抖：连打时上一条任务会被 .task(id:) 取消，sleep 抛错即退出。
        try? await Task.sleep(nanoseconds: 200_000_000)
        guard !Task.isCancelled else { return }
        let result = await client.quickParse(trimmed)
        guard !Task.isCancelled else { return }
        parsed = result
        errorText = ""
    }

    private func save() {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            errorText = "请先输入一句话，例如「明天 10:00 预算评审 90分钟 工作 高」。"
            inputFocused = true
            return
        }

        errorText = ""
        Task {
            // 回车可能落在 200ms 防抖窗口里，缓存结果会对应上一个字；这里按当前输入重新解析一次。
            let latest = await client.quickParse(trimmed) ?? parsed
            guard let p = latest,
                  !p.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                errorText = "还没解析出标题，请补充任务内容后回车。"
                inputFocused = true
                return
            }

            let task = TaskDTO(
                id: 0,
                uid: "",
                title: p.title.trimmingCharacters(in: .whitespacesAndNewlines),
                notes: "",
                category: p.category,
                priority: p.priority,
                project: p.project,
                hasDeadline: p.hasDeadline,
                startAt: p.startAt,
                dueAt: p.hasDeadline ? (p.dueAt ?? p.startAt) : nil,
                softDue: nil,
                isDone: false,
                doneAt: nil,
                createdAt: Epoch.ms(Date()),
                subtasks: []
            )
            await client.addTask(task)
            onClose()
        }
    }
}
