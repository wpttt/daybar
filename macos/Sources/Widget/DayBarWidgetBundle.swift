import SwiftUI
import WidgetKit

// 单独放一个文件：预览工具（Tools/WidgetPreview.swift）要复用小组件视图，
// 但一个 Swift 模块只能有一个 @main，所以入口拆出来单独编译时排除掉。
@main
struct DayBarWidgetBundle: WidgetBundle {
    var body: some Widget {
        DayBarWidget()
    }
}
