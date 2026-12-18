import Foundation
import Combine

// 全局业务常量（分类、优先级文案、本周边界）。
//
// 这些值**只来自 agent 的 meta.get**（Core 里的 DayBarMeta 是唯一来源）。
// 以前 Swift 侧散落着 5 处分类数组、3 处 priorityName，
// 改一次要改 8 个地方，漏一处就出现两端文案不一致。
//
// ⚠️ 为什么是「运行时拿到」而不是 Swift 里的常量：
// 常量一旦在两边各写一份，就等于没有统一——迟早会漏改。
// 这里把 agent 当成唯一真相来源，Swift 只负责渲染。
//
// ⚠️ 用 ObservableObject 而不是普通静态变量：agent 连上后 meta 才拿到，
// 视图要能在这之后自动刷新（否则分类按钮会一直停在「一个都没选中」的状态）。
// 视图用 @ObservedObject var meta = DayBarMeta.shared 订阅。

final class DayBarMeta: ObservableObject {
    static let shared = DayBarMeta()

    /// 分类列表（固定顺序）。agent 未连上时为空。
    @Published private(set) var categories: [String] = []

    /// 优先级文案，下标即 priority 值。
    @Published private(set) var priorityNames: [String] = []

    /// 今天（yyyy-MM-dd）。
    @Published private(set) var today: String = ""

    /// 本周一（yyyy-MM-dd）。
    @Published private(set) var weekStart: String = ""

    /// 本周日（yyyy-MM-dd）。
    @Published private(set) var weekEnd: String = ""

    /// 从 agent 拉一次元数据并写进本地。
    @MainActor
    func update(from dto: MetaDTO?) {
        guard let dto else { return }
        categories = dto.categories
        priorityNames = dto.priorityNames
        today = dto.today
        weekStart = dto.weekStart
        weekEnd = dto.weekEnd
    }

    /// 优先级文案；越界退回最低档。
    func priorityName(_ p: Int) -> String {
        guard priorityNames.indices.contains(p) else {
            return priorityNames.last ?? ""
        }
        return priorityNames[p]
    }

    /// 分类在列表里的下标；不在列表里返回 nil。
    func index(of category: String) -> Int? {
        categories.firstIndex(of: category)
    }

    /// 第一个分类（新建任务的默认分类）。
    var defaultCategory: String { categories.first ?? "" }
}
