import Foundation

// 日期格式化（唯一一处）。
//
// 以前有 5 处各自 new DateFormatter + 设 locale + 设 dateFormat
//（CalendarView / GanttView / ReviewView / AllTasksView / TaskEditorView），
// 格式串改一次要改 5 处。这里集中成一张表，格式串只写一遍。
//
// ⚠️ DateFormatter 的创建不便宜，所以这些是 static let（只建一次）。
// 千万别写成计算属性——每次访问都 new 一个，列表滚动时会明显掉帧。

enum DayBarFormat {
    /// 统一的 locale：所有日期文案都是中文。
    private static let locale = Locale(identifier: "zh_CN")

    /// 建一个 zh_CN 格式化器。
    private static func make(_ format: String) -> DateFormatter {
        let f = DateFormatter()
        f.locale = locale
        f.dateFormat = format
        return f
    }

    // MARK: 具体格式

    /// "yyyy 年 M 月"（日历标题）
    static let month = make("yyyy 年 M 月")
    /// "M 月 d 日 EEEE"（日历里的某一天）
    static let day = make("M 月 d 日 EEEE")
    /// "M/d"（甘特图日期轴）
    static let shortSlash = make("M/d")
    /// "M月d日"（复盘页）
    static let monthDay = make("M月d日")
    /// "M月d日 HH:mm"（复盘页时间戳、任务编辑器）
    static let stamp = make("M月d日 HH:mm")
    /// "EEE"（星期几）
    static let weekday = make("EEE")
    /// "HH:mm"（时刻）
    static let clock = make("HH:mm")
    /// "M月d日 HH:mm"（全部任务页）
    static let monthDayClock = make("M月d日 HH:mm")
    /// "yyyy年M月d日 HH:mm"（全部任务页，跨年时用）
    static let fullDateTime = make("yyyy年M月d日 HH:mm")

    // MARK: 语义化的文案

    /// 截止时间的相对写法：今天/明天/昨天 + 时刻，更远的给月日，跨年给完整日期。
    ///
    /// 以前在 AllTasksView 里有一份，QuickAddView / MenuTaskList 又各写了一份近似的，
    /// 现在统一到这里。
    static func deadlineText(_ date: Date) -> String {
        let cal = Calendar.current
        if cal.isDateInToday(date) { return "今天 " + clock.string(from: date) }
        if cal.isDateInTomorrow(date) { return "明天 " + clock.string(from: date) }
        if cal.isDateInYesterday(date) { return "昨天 " + clock.string(from: date) }
        if cal.component(.year, from: date) == cal.component(.year, from: Date()) {
            return monthDayClock.string(from: date)
        }
        return fullDateTime.string(from: date)
    }

    /// 逾期天数文案（正数 = 逾期几天）。
    static func overdueDaysText(_ days: Int) -> String {
        days > 0 ? "逾期 \(days) 天" : ""
    }

    /// 星期几（如「周三」）。
    static func weekdayName(_ date: Date) -> String {
        weekday.string(from: date)
    }
}
