import SwiftUI

// 任务编辑器 —— 与 Windows 端 Views/TaskEditorWindow.cs 对齐：
// 标题/备注/分类/优先级/项目 + 「设定结束时间 / 最近完成即可」两种模式 + 子任务。
//
// 只负责把表单值组装成 TaskDTO 交给外层（新建时 id = 0、uid = ""），
// 真正的 add/update 由调用方决定，便于复用同一个编辑器。

struct TaskEditorView: View {
    @ObservedObject var client: DayBarClient
    /// nil 表示新建
    var task: TaskDTO?
    /// 双击日历某格带入的日期（仅新建时生效）
    var initialDate: Date?
    /// 保存回调（新建时 id 为 0，由外层决定 add 还是 update）
    var onSave: (TaskDTO) -> Void
    var onCancel: () -> Void
    /// 删除回调，仅编辑已有任务时提供
    var onDelete: ((TaskDTO) -> Void)? = nil

    // MARK: 表单状态

    @State private var title = ""
    @State private var notes = ""
    @State private var category = "工作"
    @State private var priority = 1
    @State private var project = ""
    /// true = 设定结束时间；false = 最近完成即可（无期限）
    @State private var hasDeadline = false
    @State private var start = Date()
    @State private var due = Date()
    @State private var softOn = false
    @State private var softDate = Date()
    @State private var subtasks: [SubtaskDTO] = []
    @State private var newSubtask = ""
    @State private var errorText = ""
    @State private var seeded = false
    @FocusState private var titleFocused: Bool

    private static let categories = ["工作", "学习", "生活", "个人"]

    /// 标签列宽度：够放「优先级」「软期限」「子任务」三个字（11pt × 3 ≈ 33pt），
    /// 字体放大到 1.1 也不会被截断。
    private let labelColumnWidth: CGFloat = 44

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Divider().overlay(Palette.line)
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    row("标题") {
                        TextField("任务标题（必填）", text: $title)
                            .textFieldStyle(.roundedBorder)
                            .font(Palette.font(13))
                            .focused($titleFocused)
                    }
                    row("备注") { notesEditor }
                    // 分类单独占一行：四个带色点的按钮挤在一行里放不下。
                    row("分类") { categoryPicker }
                    // 优先级、项目各自独占一行：跟其它字段共用同一条标签列，
                    // 内容才会从同一条竖线开始（原来是两列并排，左边空白比别的字段小得多）。
                    row("优先级") { priorityPicker }
                    row("项目") {
                        TextField("项目标签（可选）", text: $project)
                            .textFieldStyle(.roundedBorder)
                            .font(Palette.font(12))
                    }
                    deadlineSection
                    subtaskSection
                    if !errorText.isEmpty {
                        Text(errorText)
                            .font(Palette.font(11.5))
                            .foregroundStyle(Palette.red)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .padding(20)
            }
            Divider().overlay(Palette.line)
            footer
        }
        .frame(minWidth: 520, idealWidth: 560, minHeight: 460)
        .background(Palette.bg)
        .onAppear(perform: seed)
    }

    // MARK: 头部 / 底部

    private var header: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(task == nil ? "新建任务" : "编辑任务")
                .font(Palette.font(18, weight: .bold))
                .foregroundStyle(Palette.text)
            Text("任务会进入日历，并在常驻条上实时显示。")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 20)
        .padding(.vertical, 14)
    }

    private var footer: some View {
        HStack(spacing: 8) {
            if let onDelete, let task {
                plainButton("删除", tint: Palette.red) { onDelete(task) }
            }
            Spacer(minLength: 8)
            plainButton("取消", tint: Palette.text2) { onCancel() }
            plainButton(task == nil ? "创建任务" : "保存修改", primary: true) { save() }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 12)
    }

    // MARK: 表单片段

    private var notesEditor: some View {
        ZStack(alignment: .topLeading) {
            TextEditor(text: $notes)
                .font(Palette.font(12))
                .scrollContentBackground(.hidden)
                .padding(4)
            if notes.isEmpty {
                Text("备注（可选）")
                    .font(Palette.font(12))
                    .foregroundStyle(Palette.text3)
                    .padding(.horizontal, 9)
                    .padding(.vertical, 8)
                    .allowsHitTesting(false)
            }
        }
        .frame(height: 64)
        .background(RoundedRectangle(cornerRadius: 8).fill(Palette.card))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(Palette.line, lineWidth: 1))
    }

    /// 分类选择。
    ///
    /// 原来用 `Picker(pickerStyle: .menu)` + `Label { Text } icon: { Image }`，
    /// 但 macOS 的菜单型 Picker **只渲染文字**，icon 被丢掉；
    /// 就算换成 `Circle` 形状，菜单控件也会把图形压成单色模板图——
    /// 四个分类前面的小圆点全是同一个颜色，分不出是哪个分类。
    /// 所以这里改成自绘的按钮组：圆点自己画，颜色一定是分类色。
    private var categoryPicker: some View {
        HStack(spacing: 6) {
            ForEach(Self.categories, id: \.self) { name in
                dotButton(name: name, color: Palette.category(name),
                          active: category == name) { category = name }
            }
            Spacer(minLength: 0)
        }
    }

    /// 优先级选择（同样用带色圆点的按钮组，理由见上）。
    private var priorityPicker: some View {
        HStack(spacing: 6) {
            ForEach(0..<3, id: \.self) { p in
                dotButton(name: priorityName(p), color: Palette.priority(p),
                          active: priority == p) { priority = p }
            }
            Spacer(minLength: 0)
        }
    }

    /// 一个「色点 + 文字」的分类/优先级按钮。
    private func dotButton(name: String, color: Color, active: Bool,
                           action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 5) {
                Circle()
                    .fill(color)
                    .frame(width: 9, height: 9)
                Text(name)
                    .font(Palette.font(12, weight: active ? .semibold : .regular))
                    .foregroundStyle(active ? Palette.text : Palette.text2)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .background(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(active ? color.opacity(0.14) : Palette.card)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .stroke(active ? color.opacity(0.55) : Palette.line, lineWidth: 1)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .focusEffectDisabled()
    }

    private var deadlineSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            row("期限") {
                Picker("", selection: $hasDeadline) {
                    Text("设定结束时间").tag(true)
                    Text("最近完成即可（无期限）").tag(false)
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 320)
            }

            if hasDeadline {
                row("起始") {
                    DatePicker("", selection: $start, displayedComponents: [.date, .hourAndMinute])
                        .datePickerStyle(.compact)
                        .labelsHidden()
                }
                row("结束") {
                    HStack(spacing: 8) {
                        DatePicker("", selection: $due, displayedComponents: [.date, .hourAndMinute])
                            .datePickerStyle(.compact)
                            .labelsHidden()
                        Spacer(minLength: 0)
                        // 一天 / 一周 = 起始 +1 / +7 天，并带 18:00
                        smallButton("一天") { applyQuickDue(days: 1) }
                        smallButton("一周") { applyQuickDue(days: 7) }
                    }
                }
            } else {
                row("软期限") {
                    HStack(spacing: 10) {
                        Toggle("设软期限（仅轻提示）", isOn: $softOn)
                            .toggleStyle(.switch)
                            .font(Palette.font(11.5))
                            .foregroundStyle(Palette.text2)
                        DatePicker("", selection: $softDate, displayedComponents: [.date])
                            .datePickerStyle(.compact)
                            .labelsHidden()
                            .disabled(!softOn)
                            .opacity(softOn ? 1 : 0.45)
                        Spacer(minLength: 0)
                    }
                }
            }
        }
    }

    private var subtaskSection: some View {
        row("子任务") {
            VStack(alignment: .leading, spacing: 6) {
                if !subtasks.isEmpty {
                    VStack(spacing: 4) {
                        ForEach(Array(subtasks.indices), id: \.self) { i in
                            HStack(spacing: 8) {
                                DoneCheckbox(isDone: subtasks[i].isDone) { toggleSubtask(at: i) }
                                TextField("子任务", text: $subtasks[i].title)
                                    .textFieldStyle(.plain)
                                    .font(Palette.font(12))
                                    .foregroundStyle(subtasks[i].isDone ? Palette.text3 : Palette.text)
                                Button {
                                    removeSubtask(at: i)
                                } label: {
                                    Image(systemName: "xmark")
                                        .font(Palette.font(10))
                                        .foregroundStyle(Palette.text3)
                                }
                                .buttonStyle(.plain)
                                .help("删除这条子任务")
                            }
                        }
                    }
                    .padding(8)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(RoundedRectangle(cornerRadius: 8).fill(Palette.card))
                    .overlay(RoundedRectangle(cornerRadius: 8).stroke(Palette.line, lineWidth: 1))
                }

                HStack(spacing: 8) {
                    TextField("输入子任务后回车（或点 + 添加）", text: $newSubtask)
                        .textFieldStyle(.roundedBorder)
                        .font(Palette.font(12))
                        .onSubmit { addSubtask() }
                    smallButton("+ 添加") { addSubtask() }
                }
            }
        }
    }

    // MARK: 复用的小组件

    /// 表单的一行：左边标签、右边内容。
    ///
    /// 标签列宽度固定且**左对齐**，所有字段的内容都从同一条竖线开始。
    /// 原来标题/备注/分类用这个 row（标签右对齐、列宽 52），
    /// 而优先级/项目是「标签在上、内容在下」的两列布局，
    /// 于是前者的内容起点在 82pt、后者在 20pt——差了一倍多，看着就是没对齐。
    private func row<C: View>(_ label: String, @ViewBuilder content: () -> C) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Text(label)
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .frame(width: labelColumnWidth, alignment: .leading)
                .padding(.top, 4)
            content()
                .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func plainButton(_ label: String, tint: Color = Palette.text2, primary: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(Palette.font(12, weight: primary ? .semibold : .regular))
                .foregroundStyle(primary ? Color.white : tint)
                .padding(.horizontal, 16)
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

    private func smallButton(_ label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(Palette.font(11))
                .foregroundStyle(Palette.text2)
                .padding(.horizontal, 10)
                .padding(.vertical, 4)
                .background(RoundedRectangle(cornerRadius: 6).fill(Palette.grayLight))
        }
        .buttonStyle(.plain)
    }

    private func priorityName(_ p: Int) -> String {
        switch p {
        case 0: return "高"
        case 1: return "中"
        default: return "低"
        }
    }

    // MARK: 初始化表单

    private func seed() {
        guard !seeded else { return }
        seeded = true

        if let t = task {
            title = t.title
            notes = t.notes
            category = Self.categories.contains(t.category) ? t.category : "工作"
            priority = min(max(t.priority, 0), 2)
            project = t.project ?? ""
            hasDeadline = t.hasDeadline
            if let s = t.start { start = s }
            due = t.deadline ?? nextDayAt18(start)
            if let sf = t.soft {
                softOn = true
                softDate = sf
            } else {
                softDate = dayAt(18, 0, of: defaultSoftDay)
            }
            subtasks = t.subtasks
        } else {
            let s = defaultStart()
            start = s
            due = nextDayAt18(s)
            hasDeadline = false
            softDate = dayAt(18, 0, of: defaultSoftDay)
        }
    }

    /// 新建默认起始：当天 09:00；若已过去则取「现在往后取整到下一个 15 分钟」。
    private func defaultStart() -> Date {
        let cal = Calendar.current
        let base = initialDate ?? Date()
        let nine = dayAt(9, 0, of: base)
        guard initialDate == nil, nine < Date() else { return nine }

        let now = Date()
        var comps = cal.dateComponents([.year, .month, .day, .hour, .minute], from: now)
        let minute = comps.minute ?? 0
        comps.minute = ((minute / 15) + 1) * 15
        comps.second = 0
        if (comps.minute ?? 0) >= 60 {
            comps.minute = 0
            comps.hour = (comps.hour ?? 0) + 1
        }
        return cal.date(from: comps) ?? now
    }

    private var defaultSoftDay: Date {
        Calendar.current.date(byAdding: .day, value: 3, to: Date()) ?? Date()
    }

    private func nextDayAt18(_ base: Date) -> Date {
        let next = Calendar.current.date(byAdding: .day, value: 1, to: base) ?? base.addingTimeInterval(86_400)
        return dayAt(18, 0, of: next)
    }

    private func dayAt(_ hour: Int, _ minute: Int, of date: Date) -> Date {
        let cal = Calendar.current
        var comps = cal.dateComponents([.year, .month, .day], from: date)
        comps.hour = hour
        comps.minute = minute
        comps.second = 0
        return cal.date(from: comps) ?? date
    }

    // MARK: 交互

    private func applyQuickDue(days: Int) {
        let base = Calendar.current.date(byAdding: .day, value: days, to: start) ?? start
        due = dayAt(18, 0, of: base)
        hasDeadline = true
    }

    private func addSubtask() {
        let text = newSubtask.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        subtasks.append(SubtaskDTO(id: 0, uid: "", title: text, isDone: false, doneAt: nil))
        newSubtask = ""
    }

    private func removeSubtask(at index: Int) {
        guard subtasks.indices.contains(index) else { return }
        subtasks.remove(at: index)
    }

    private func toggleSubtask(at index: Int) {
        guard subtasks.indices.contains(index) else { return }
        let wasDone = subtasks[index].isDone
        let subtaskId = subtasks[index].id
        subtasks[index].isDone = !wasDone
        subtasks[index].doneAt = wasDone ? nil : Epoch.ms(Date())
        // 只有已落库的任务/子任务才有 id；新建时的草稿只在本地勾选，等保存时一并提交。
        if let task, task.id != 0, subtaskId != 0 {
            Task { await client.toggleSubtask(taskId: task.id, subtaskId: subtaskId) }
        }
    }

    // MARK: 校验与保存

    private func save() {
        let trimmedTitle = title.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedTitle.isEmpty else {
            errorText = "任务标题不能为空。"
            titleFocused = true
            return
        }

        var t = task ?? TaskDTO(
            id: 0, uid: "", title: "", notes: "",
            category: "工作", priority: 1, project: nil,
            hasDeadline: true, startAt: nil, dueAt: nil, softDue: nil,
            isDone: false, doneAt: nil, createdAt: nil, subtasks: []
        )
        t.title = trimmedTitle
        t.notes = notes
        t.category = category
        t.priority = priority
        let trimmedProject = project.trimmingCharacters(in: .whitespacesAndNewlines)
        t.project = trimmedProject.isEmpty ? nil : trimmedProject
        t.hasDeadline = hasDeadline
        t.startAt = Epoch.ms(start)

        if hasDeadline {
            guard due >= start else {
                errorText = "结束时间不能早于起始时间（起始 \(stamp(start))）。"
                return
            }
            t.dueAt = Epoch.ms(due)
            t.softDue = nil
        } else {
            t.dueAt = nil
            if softOn {
                let startDay = Calendar.current.startOfDay(for: start)
                guard softDate >= startDay else {
                    errorText = "软期限不能早于起始日期。"
                    return
                }
                t.softDue = Epoch.ms(softDate)
            } else {
                t.softDue = nil
            }
        }

        t.subtasks = subtasks.compactMap { s in
            let text = s.title.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !text.isEmpty else { return nil }
            var copy = s
            copy.title = text
            return copy
        }

        errorText = ""
        onSave(t)
    }

    private func stamp(_ d: Date) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "zh_CN")
        f.dateFormat = "M月d日 HH:mm"
        return f.string(from: d)
    }
}
