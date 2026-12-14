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
//   · 字体颜色 → Palette.textColorOverride；
//   · 外观模式 → NSApp.appearance（nil = 跟随系统）。
//
// 由 DayBarClient 在设置加载/变更时调用。

enum ThemeRuntime {
    /// 字体缩放的可用范围，与设置页滑块一致。
    static let fontScaleRange: ClosedRange<Double> = 0.85...1.5

    static func apply(_ s: SettingsDTO) {
        apply(fontScale: s.fontScale, textColorIndex: s.textColorIndex, themeMode: s.themeMode)
    }

    static func apply(fontScale: Double, textColorIndex: Int, themeMode: String) {
        let clamped = min(max(fontScale, fontScaleRange.lowerBound), fontScaleRange.upperBound)
        Palette.fontScale = CGFloat(clamped)

        if Palette.textChoices.indices.contains(textColorIndex) {
            Palette.textColorOverride = Palette.textChoices[textColorIndex].color
        } else {
            Palette.textColorOverride = nil
        }

        switch themeMode {
        case "light":
            NSApp.appearance = NSAppearance(named: .aqua)
        case "dark":
            NSApp.appearance = NSAppearance(named: .darkAqua)
        default:
            NSApp.appearance = nil      // 跟随系统
        }
    }
}
