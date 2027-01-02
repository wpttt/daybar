import SwiftUI

// 共享的按钮样式（唯一一处）。
//
// 以前 LoginView / QuickAddView / SettingsView / TaskEditorView 各写了一份
// plainButton，结构完全一样，只有字号、内边距、圆角这几个数字不同
//（11.5/12 号字、14/16/18 横向内边距、7/8 圆角）。
// 现在统一到这里，参数默认值保留各页面原来的观感。

/// 无系统背景的按钮（SwiftUI 的 default 按钮样式带蓝色圆角底，这里要去掉）。
struct FlatButton: View {
    let label: String
    /// 非 primary 时的文字色。
    var tint: Color = Palette.text2
    /// 主按钮：强调色底 + 白字。
    var primary: Bool = false
    var fontSize: CGFloat = 12
    var horizontalPadding: CGFloat = 16
    var verticalPadding: CGFloat = 6
    var cornerRadius: CGFloat = 8
    /// 禁用时的整体透明度（0 表示不禁用）。
    var disabledOpacity: Double = 0
    /// 悬停提示：非空时整颗按钮自己就是提示区（不用再在旁边摆一个小 i 图标）。
    var help: String?
    var action: () -> Void

    var body: some View {
        Button(action: action) {
            Text(label)
                .font(Palette.font(fontSize, weight: primary ? .semibold : .regular))
                .foregroundStyle(primary ? Palette.onScheme : tint)
                .padding(.horizontal, horizontalPadding)
                .padding(.vertical, verticalPadding)
                .background(
                    RoundedRectangle(cornerRadius: cornerRadius)
                        .fill(primary ? Palette.scheme : Palette.card)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: cornerRadius)
                        .stroke(primary ? Color.clear : Palette.line, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
        .opacity(disabledOpacity > 0 ? disabledOpacity : 1)
        .helpIfPresent(help)
    }
}

extension View {
    /// 悬停提示；`nil` 或空串等于不提示。
    ///
    /// 不能直接写 `.help(help ?? "")`：空串在 AppKit 上会弹出一个空的提示框，
    /// 悬停时凭空多一个小白块。
    @ViewBuilder
    func helpIfPresent(_ text: String?) -> some View {
        if let text, !text.isEmpty {
            help(text)
        } else {
            self
        }
    }
}

/// 任务行的水平度量（「全部任务」与「已完成」共用）。
///
/// 两个页面的行都是「左内边距 → 勾选圈 → 间距 → 标题」，但以前各写各的数
/// （全部任务 10、已完成 16），勾选圈落在两条不同的竖线上——来回切换视图时
/// 勾选圈会左右跳 6pt。集中到一处后两边永远对齐。
///
/// 取 16（原来「已完成」的值）：用户 2027-01-02 明确要「已完成不动、全部任务右移」，
/// 所以以已完成为基准，把全部任务的行整体右移 6pt。
enum RowMetrics {
    /// 勾选圈到标题的间距（两个列表共用同一个数）。
    ///
    /// 页面左右的留白不再由它承担：2027-01-02 第四轮复核后，列表行
    /// 左右两侧统一用 `PageMetrics.listInset`，圆圈不再兼作左内边距。
    static let checkGap: CGFloat = 16
    /// 勾选圆圈自身的宽度（`DoneCheckbox` 用 13pt 字号画 systemName 圆圈）。
    static let checkboxSize: CGFloat = 13
}

/// 六个视图统一的页面边距。
///
/// 以前各页随手写：概览 / 日历 16、设置 20、甘特图 10/9、全部任务 12/8、
/// 已完成 16/10——左右上三个方向的留白各不相同，切页时内容会左右跳。
/// 统一成 `inset = 16`（与概览页原有留白一致），任务行也以它作为左右基准。
enum PageMetrics {
    /// 页面内容距窗口内容区左 / 右 / 上（下也沿用）的边距。
    static let inset: CGFloat = 16
    /// 列表页（全部任务 / 已完成）左右两侧统一的留白。
    ///
    /// 右侧：macOS 的覆盖式滚动条浮在内容之上、紧贴窗口右缘，所以要比
    /// 普通页面边距多留 14pt（16 + 14 = 30），文字与分隔线才不压滚动条。
    /// 左侧 2027-01-02 第四轮复核后同步取 30：勾选框、工具行与行分隔线
    /// 两端留白一致；行 hover 背景也按这个留白收在 30…宽−30 之间。
    static let listInset: CGFloat = 30
}

/// 「今天」按钮样式（日历与甘特图共用一份，外观以日历为准）。
///
/// 两处原来各写各的：日历是「方案色文字 + 同色 10% 淡底胶囊」，甘特图是
/// 「实心方案色胶囊 + target 图标」，并排一比就是两种按钮。
/// 现在统一走日历那一套（文字用方案色、淡底胶囊、不带图标）。
///
/// 按下效果是这次补的：`.buttonStyle(.plain)` 不画按下态，点了像没点着。
/// 按下时底色从 10% 淡底变成实心方案色、字色翻成 `onScheme`、整体缩到 94%，
/// 松手 80ms 内弹回——不用动画的话按下/抬起是硬切，看着像闪。
struct TodayButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(Palette.font(11.5, weight: .medium))
            .foregroundStyle(configuration.isPressed ? Palette.onScheme : Palette.scheme)
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .background(
                Capsule(style: .continuous)
                    .fill(configuration.isPressed ? Palette.scheme : Palette.scheme.opacity(0.10))
            )
            .scaleEffect(configuration.isPressed ? 0.94 : 1)
            .animation(.easeOut(duration: 0.08), value: configuration.isPressed)
            .contentShape(Capsule())
    }
}

/// 小号灰底按钮（任务编辑器里「加子任务」那类）。
struct SmallButton: View {
    let label: String
    var action: () -> Void

    var body: some View {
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
}
