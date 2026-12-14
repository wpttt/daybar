import SwiftUI

// DayBar 的调色板。
//
// 色值与 Windows 端 Services/Palette.cs 保持一致，两端观感统一。
// SwiftUI 没有「自动适配深浅」的 Color 构造，这里显式给深色变体。
//
// 外观设置（字体大小 / 字体颜色）是**运行时全局状态**：
// 设置页改完写进 DayBarClient，DayBarClient 再调 ThemeRuntime.apply 落到这里，
// 所有用 Palette.font(...) / Palette.text 的视图自动跟着变。
// 视图里不要再写死 `.font(.system(size:))`，统一走 Palette.font。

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

    // MARK: 运行时外观状态（由 ThemeRuntime.apply 写入）

    /// 全局字体缩放（设置页「字体大小」）。
    static var fontScale: CGFloat = 1.0

    /// 字体颜色覆盖（设置页「字体颜色」）。nil = 用默认墨黑。
    static var textColorOverride: Color?

    /// 正文字色：被设置里的「字体颜色」覆盖。
    static var text: Color { textColorOverride ?? dynamic(light: 0x1C1F27, dark: 0xF2F4FA) }

    /// 按当前缩放比例取字体。视图里一律用它，别再写死 `.system(size:)`。
    static func font(_ size: CGFloat,
                     weight: Font.Weight = .regular,
                     design: Font.Design = .default) -> Font {
        .system(size: size * fontScale, weight: weight, design: design)
    }

    /// 字体颜色候选（与 Windows 端一致）：索引 → 名称与颜色。
    /// 设置页的色板和运行时的覆盖都从这里取，避免两处各写一份。
    static let textChoices: [(name: String, color: Color)] = [
        ("墨黑", dynamic(light: 0x1C1F27, dark: 0xF2F4FA)),
        ("藏蓝", dynamic(light: 0x4365F0, dark: 0x6E8BFF)),
        ("朱红", dynamic(light: 0xE24A4A, dark: 0xFF6B6B)),
        ("暖橙", dynamic(light: 0xF08A3C, dark: 0xFFA45C)),
        ("松绿", dynamic(light: 0x2FA36B, dark: 0x4FC98C)),
        ("黛紫", dynamic(light: 0x7A5AF8, dark: 0x9B83FF)),
        ("中灰", dynamic(light: 0x4A5163, dark: 0xA8AFC0)),
        ("浅灰", dynamic(light: 0x8B92A4, dark: 0x767D91)),
    ]

    /// 分类色（与 Windows 端 CategoryColor 一致）。
    static func category(_ name: String) -> Color {
        switch name {
        case "工作": return dynamic(light: 0x2563EB, dark: 0x5B8DEF)
        case "学习": return dynamic(light: 0xB02724, dark: 0xE06863)
        case "生活": return dynamic(light: 0x0E9F6E, dark: 0x3FC192)
        case "个人": return dynamic(light: 0xF08A3C, dark: 0xFFA45C)
        default: return text3
        }
    }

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
        switch name {
        case "工作": return dynamic(light: 0xC6D9FF, dark: 0x2A3450)
        case "学习": return dynamic(light: 0xF5CAC6, dark: 0x4A2A2A)
        case "生活": return dynamic(light: 0xD3F0E4, dark: 0x1E4237)
        case "个人": return dynamic(light: 0xFBE7CE, dark: 0x4A3722)
        default: return grayLight
        }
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
        Text(priority == 0 ? "高" : (priority == 1 ? "中" : "低"))
            .font(Palette.font(10, weight: .medium))
            .foregroundStyle(Palette.priority(priority))
    }
}

/// 完成勾选框。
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
    }
}
