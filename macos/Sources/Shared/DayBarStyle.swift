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
