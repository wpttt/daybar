import SwiftUI

// DayBar 的调色板。
//
// 色值与 Windows 端 Services/Palette.cs 基本一致，两端观感统一。
// SwiftUI 没有「自动适配深浅」的 Color 构造，这里显式给深色变体。
//
// 外观设置（字体大小 / 字体颜色）是**运行时全局状态**：
// 设置页改完写进 DayBarClient，DayBarClient 再调 ThemeRuntime.apply 落到这里，
// 所有用 Palette.font(...) / Palette.text 的视图自动跟着变。
// 视图里不要再写死 `.font(.system(size:))`，统一走 Palette.font。
//
// ⚠️ 所有颜色都必须是 `static let`（一次创建、永久复用）：
// `static var text: Color { ... }` 这种计算属性每次访问都会 new 一个新的
// Color/NSColor，SwiftUI 会认为颜色「变了」而重绘整个视图树——
// 表现就是窗口无意义地闪动、颜色看着在跳。改颜色请走 ThemeRuntime。

enum Palette {
    // 主题色
    static let accent = dynamic(light: 0x4365F0, dark: 0x6E8BFF)
    static let red = dynamic(light: 0xE24A4A, dark: 0xFF6B6B)
    static let orange = dynamic(light: 0xF08A3C, dark: 0xFFA45C)
    static let green = dynamic(light: 0x2FA36B, dark: 0x4FC98C)
    static let purple = dynamic(light: 0x7A5AF8, dark: 0x9B83FF)

    // 背景与描边
    static let bg = dynamic(light: 0xF6F7FA, dark: 0x1A1D24)
    static let card = dynamic(light: 0xFFFFFF, dark: 0x232830)
    static let line = dynamic(light: 0xE4E7EE, dark: 0x333845)
    static let grayLight = dynamic(light: 0xEFF1F6, dark: 0x2A2F3A)
    static let hover = dynamic(light: 0xF0F2F7, dark: 0x2E3440)

    // 文字
    static let text2 = dynamic(light: 0x4A5163, dark: 0xA8AFC0)
    static let text3 = dynamic(light: 0x8B92A4, dark: 0x767D91)

    /// 默认正文字色（字体颜色选「墨黑」时用它）。
    static let defaultText = dynamic(light: 0x1C1F27, dark: 0xF2F4FA)

    // MARK: 运行时外观状态（由 ThemeRuntime.apply 写入）

    /// 全局字体缩放（设置页「字体大小」）。
    static var fontScale: CGFloat = 1.0

    /// 字体颜色覆盖（设置页「字体颜色」）。nil = 用默认墨黑。
    static var textColorOverride: Color?

    /// 当前生效的字体颜色下标（-1 = 未选，走默认墨黑）。
    static var textColorIndex: Int = -1

    /// 正文字色：被设置里的「字体颜色」覆盖。
    /// 必须是存储属性：计算属性每次访问都会新建 Color，导致 SwiftUI 反复重绘。
    static var text: Color = defaultText

    /// 按当前缩放比例取字体。视图里一律用它，别再写死 `.system(size:)`。
    static func font(_ size: CGFloat,
                     weight: Font.Weight = .regular,
                     design: Font.Design = .default) -> Font {
        .system(size: size * fontScale, weight: weight, design: design)
    }

    /// 字体颜色候选（与 Windows 端一致）：索引 → 名称与颜色。
    /// 设置页的色板和运行时的覆盖都从这里取，避免两处各写一份。
    // 存储索引与 Windows 端、历史版本一致（旧配置不会因为重排换色）：
    // 0墨黑 1藏蓝 2朱红 3暖橙 4松绿 5黛紫 6中灰 7浅灰；新增颜色追加在末尾。
    // 设置页里的显示顺序按色相排列，见 textChoicesDisplayOrder。
    static let textChoices: [(name: String, color: Color)] = [
        ("墨黑", dynamic(light: 0x1C1F27, dark: 0xF2F4FA)),
        ("藏蓝", dynamic(light: 0x4365F0, dark: 0x6E8BFF)),
        ("朱红", dynamic(light: 0xE24A4A, dark: 0xFF6B6B)),
        ("暖橙", dynamic(light: 0xF08A3C, dark: 0xFFA45C)),
        ("松绿", dynamic(light: 0x2FA36B, dark: 0x4FC98C)),
        ("黛紫", dynamic(light: 0x7A5AF8, dark: 0x9B83FF)),
        ("中灰", dynamic(light: 0x4A5163, dark: 0xA8AFC0)),
        ("浅灰", dynamic(light: 0x8B92A4, dark: 0x767D91)),
        ("黄", dynamic(light: 0xEAB308, dark: 0xFACC15)),
        ("青", dynamic(light: 0x14B8A6, dark: 0x2DD4BF)),
        ("粉", dynamic(light: 0xEC4899, dark: 0xF472B6)),
        ("棕", dynamic(light: 0x92400E, dark: 0xC08552)),
    ]

    // 设置页圆饼的显示顺序：墨黑 / 红 / 橙 / 黄 / 绿 / 青 / 蓝 / 紫 / 粉 / 棕 / 中灰 / 浅灰。
    static let textChoicesDisplayOrder: [Int] = [0, 2, 3, 8, 4, 9, 1, 5, 10, 11, 6, 7]
    /// 分类色（与 Windows 端 CategoryColor 一致）。
    ///
    /// 下标对应全局分类表的顺序（Core 的 DayBarMeta，经 meta.get 下发）：
    /// 0 工作 / 1 学习 / 2 生活 / 3 个人。
    ///
    /// 「学习」在 macOS 上单独调浅了一档：原来的 #B02724 太深，
    /// 小圆点几乎看不清，也不好和红色的「逾期」标记区分。
    /// （Windows 端仍用深色，两端这一项暂不一致。）
    ///
    /// 这里按**下标**取色而不是按分类名匹配：分类名只有一份来源（meta.get），
    /// Swift 侧不再写死「工作/学习/生活/个人」这些字面量。
    private static let categoryColors: [(light: UInt32, dark: UInt32)] = [
        (0x2563EB, 0x5B8DEF),   // 工作
        (0xD9534F, 0xF07A72),   // 学习
        (0x0E9F6E, 0x3FC192),   // 生活
        (0xF08A3C, 0xFFA45C),   // 个人
    ]

    /// 浅底填充（分类色块背景），下标同上。
    private static let categoryLightColors: [(light: UInt32, dark: UInt32)] = [
        (0xC6D9FF, 0x2A3450),   // 工作
        (0xF5CAC6, 0x4A2A2A),   // 学习
        (0xD3F0E4, 0x1E4237),   // 生活
        (0xFBE7CE, 0x4A3722),   // 个人
    ]

    static func category(_ name: String) -> Color {
        guard let idx = DayBarMeta.shared.index(of: name), categoryColors.indices.contains(idx) else {
            return text3
        }
        let c = categoryColors[idx]
        return dynamic(light: c.light, dark: c.dark)
    }

    /// 四个分类的固定顺序：全局分类表（Core 的 DayBarMeta，经 meta.get 下发）。
    static var categoryNames: [String] { DayBarMeta.shared.categories }

    /// 优先级色：0 高（红）/ 1 中（琥珀）/ 2 低（灰）。
    static func priority(_ p: Int) -> Color {
        switch p {
        case 0: return red
        case 1: return dynamic(light: 0xD69A2D, dark: 0xE8B45A)
        default: return text3
        }
    }

    /// 浅底填充（分类色块背景）。
    static func categoryLight(_ name: String) -> Color {
        guard let idx = DayBarMeta.shared.index(of: name), categoryLightColors.indices.contains(idx) else {
            return grayLight
        }
        let c = categoryLightColors[idx]
        return dynamic(light: c.light, dark: c.dark)
    }

    /// 按深浅模式给一个基础色。
    static func dynamic(light: UInt32, dark: UInt32) -> Color {
        Color(nsColor: NSColor(name: nil) { appearance in
            let isDark = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            return NSColor(rgb: isDark ? dark : light)
        })
    }
}

private extension NSColor {
    convenience init(rgb: UInt32) {
        self.init(
            srgbRed: Double((rgb >> 16) & 0xFF) / 255.0,
            green: Double((rgb >> 8) & 0xFF) / 255.0,
            blue: Double(rgb & 0xFF) / 255.0,
            alpha: 1.0
        )
    }
}

// MARK: - 复用的小控件

/// 分类色点。
struct CategoryDot: View {
    let category: String
    var size: CGFloat = 8

    var body: some View {
        Circle()
            .fill(Palette.category(category))
            .frame(width: size, height: size)
    }
}

/// 优先级标签（高/中/低，文字本身带色，与 Windows 端一致）。
struct PriorityLabel: View {
    let priority: Int

    var body: some View {
        Text(DayBarMeta.shared.priorityName(priority))
            .font(Palette.font(10, weight: .medium))
            .foregroundStyle(Palette.priority(priority))
    }
}

/// 完成勾选框。
///
/// ⚠️ 必须关掉 focus effect：SwiftUI 的 Button 在成为键盘焦点后会画一圈
/// 系统强调色的圆角方框（系统强调色是紫色时就是「蓝紫色方框」）。
/// 菜单栏弹层里第一个可聚焦控件会自动拿到焦点，于是第一行的勾选框
/// 外面永远套着一个方框。focusEffectDisabled 只去掉焦点圈，不影响点击。
struct DoneCheckbox: View {
    let isDone: Bool
    var onToggle: () -> Void

    var body: some View {
        Button(action: onToggle) {
            Image(systemName: isDone ? "checkmark.circle.fill" : "circle")
                .font(Palette.font(13))
                .foregroundStyle(isDone ? Palette.green : Palette.text3)
        }
        .buttonStyle(.plain)
        .focusEffectDisabled()
    }
}
