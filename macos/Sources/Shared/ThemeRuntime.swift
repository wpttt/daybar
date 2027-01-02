import AppKit
import SwiftUI

// 把「外观」设置真正落到运行时。
//
// 之前这三个设置是死的：设置页把值存进了数据库，但没有任何代码读它们——
// 视图里全部写死 `.font(.system(size:))`，颜色固定用 Palette.text，
// 深浅色则由 NSColor 按**系统**外观解析（没人设置过 NSApp.appearance）。
//
// 现在：
//   · 字体大小 → Palette.fontScale，所有走 Palette.font(...) 的视图一起缩放；
//   · 配色方案 → Palette.scheme / Palette.onScheme（只驱动强调与选中态）；
//   · 外观模式 → NSApp.appearance（nil = 跟随系统）。
//
// 由 DayBarClient 在设置加载/变更时调用。
//
// ⚠️ apply 必须是**幂等**的：值没变就什么都不做。
// 之前每收到一次 settings.changed 就无条件重设 NSApp.appearance，
// AppKit 会因此反复重配窗口 → 表现为「窗口快速闪动、颜色来回跳」。
// 同样，NSApp.appearance = nil（跟随系统）不能当成「没设置」，
// 否则系统深色下切到浅色会被下一次回灌打回深色。

enum ThemeRuntime {
    /// 字体缩放的可用范围，与设置页滑块一致。
    static let fontScaleRange: ClosedRange<Double> = 0.85...1.5

    /// 当前生效的外观模式：system / light / dark。
    static var themeMode: String = "system"

    static func apply(_ s: SettingsDTO) {
        apply(fontScale: s.fontScale, textColorIndex: s.textColorIndex, themeMode: s.themeMode)
    }

    static func apply(fontScale: Double, textColorIndex: Int, themeMode: String) {
        let clamped = min(max(fontScale, fontScaleRange.lowerBound), fontScaleRange.upperBound)
        if abs(Palette.fontScale - CGFloat(clamped)) > 0.0001 {
            Palette.fontScale = CGFloat(clamped)
        }

        // 配色方案：用下标比较，避免 Color 的相等判断不可靠。
        let idx = Palette.textChoices.indices.contains(textColorIndex) ? textColorIndex : -1
        if Palette.textColorIndex != idx {
            Palette.textColorIndex = idx
            applySchemeColor(idx < 0 ? Palette.accent : Palette.textChoices[idx].color)
        }

        if self.themeMode != themeMode {
            self.themeMode = themeMode
        }
        applyAppearance(themeMode)
    }

    /// 只改外观模式（主题三按钮用）。
    static func applyThemeMode(_ mode: String) {
        guard mode != themeMode else { return }
        themeMode = mode
        applyAppearance(mode)
    }

    /// 只改字体缩放（滑块拖动时即时预览用）。
    static func applyFontScale(_ scale: Double) {
        let clamped = min(max(scale, fontScaleRange.lowerBound), fontScaleRange.upperBound)
        guard abs(Palette.fontScale - CGFloat(clamped)) > 0.0001 else { return }
        Palette.fontScale = CGFloat(clamped)
    }

    /// 只改配色方案（色板点击时即时预览用）。
    static func applyTextColorIndex(_ index: Int) {
        let idx = Palette.textChoices.indices.contains(index) ? index : -1
        guard Palette.textColorIndex != idx else { return }
        Palette.textColorIndex = idx
        applySchemeColor(idx < 0 ? Palette.accent : Palette.textChoices[idx].color)
    }

    /// 当前配色方案色（动态色：浅色/深色两套值，切主题时要重算对比字色）。
    private static var currentScheme: Color = Palette.accent

    /// 把配色方案色落到运行时。
    ///
    /// ⚠️ 方案色是**动态色**，深浅主题各有一套值，所以切换主题后必须重算一次
    /// onScheme —— 否则会留着旧主题下算出来的对比字色
    /// （症状：切到深色后，黄色方案上还是白字，看不清）。
    static func applySchemeColor(_ color: Color) {
        currentScheme = color
        Palette.scheme = color
        Palette.onScheme = Palette.contrastColor(for: color)
    }

    // MARK: - 外观

    /// 把外观模式落到 NSApp.appearance。
    ///
    /// NSApp.appearance = nil 表示「跟随系统」，它和 .aqua/.darkAqua 是三种不同状态，
    /// 比较时要用外观名字（nil 记作 "system"），不能直接比对象。
    private static func applyAppearance(_ mode: String) {
        let target: NSAppearance?
        switch mode {
        case "light": target = NSAppearance(named: .aqua)
        case "dark": target = NSAppearance(named: .darkAqua)
        default: target = nil
        }
        if appearanceKey(NSApp.appearance) != appearanceKey(target) {
            NSApp.appearance = target
        }
        syncWindows(to: target)
        // 主题变了 → 方案色（动态色）也跟着变了 → 对比字色要按新外观重算。
        applySchemeColor(currentScheme)
    }

    /// 把窗口的外观也同步一次。
    ///
    /// ⚠️ 这一步不能省：SwiftUI 的 WindowGroup 在**创建窗口那一刻**就按当时的
    /// 系统外观把窗口定好了色，之后再改 NSApp.appearance 不一定带得动它。
    /// 症状就是「深色主题看着完全没生效」——工作台还是浅色，
    /// 而同一进程里的原生菜单已经变深色了。
    /// 逐个窗口显式设置外观后，两者才会一致。
    private static func syncWindows(to target: NSAppearance?) {
        for window in NSApp.windows where appearanceKey(window.appearance) != appearanceKey(target) {
            window.appearance = target
        }
    }

    /// 窗口新建/重新出现后，把当前外观再贴一次。
    ///
    /// 场景 onAppear 时调它：新窗口刚创建，可能还带着系统外观。
    static func reapplyAppearance() {
        applyAppearance(themeMode)
    }

    private static func appearanceKey(_ appearance: NSAppearance?) -> String {
        guard let appearance else { return "system" }
        return appearance.name.rawValue
    }
}
