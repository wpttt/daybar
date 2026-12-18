using System;

namespace DayBar.Services;

/// <summary>
/// 全局业务常量：分类、优先级、今天所在周的起止。
///
/// 这些是**业务语义**，不是表现细节——两端的界面都从这里取值，
/// 于是「有哪些分类」「高/中/低怎么写」只有一份实现。
/// 以前 Swift 侧散落着 5 处分类数组、3 处 priorityName，
/// 改一次要改 8 个地方，漏一处就出现「Windows 显示『重要』mac 显示『高』」。
///
/// agent 通过 <c>meta.get</c> 把这些交给客户端（见 src/DayBar.Agent/Commands.cs）。
/// </summary>
public static class DayBarMeta
{
    /// <summary>分类列表（固定顺序：界面里的分类按钮、甘特图分组都按这个顺序排）。</summary>
    public static readonly string[] Categories = { "工作", "学习", "生活", "个人" };

    /// <summary>优先级文案，下标即 priority 值：0 高 / 1 中 / 2 低。</summary>
    public static readonly string[] PriorityNames = { "高", "中", "低" };

    /// <summary>按优先级值取文案；越界的值退回最低档（与旧 Swift 实现一致）。</summary>
    public static string PriorityName(int priority)
        => priority >= 0 && priority < PriorityNames.Length ? PriorityNames[priority] : PriorityNames[^1];

    /// <summary>今天（按本地时区的自然日）。</summary>
    public static DateTime Today => DateTime.Today;

    /// <summary>本周起始日（周一）。</summary>
    public static DateTime WeekStart
    {
        get
        {
            var d = DateTime.Today;
            // DayOfWeek.Sunday = 0，周一为 1：把周日归到上一周的末尾。
            var delta = ((int)d.DayOfWeek + 6) % 7;
            return d.AddDays(-delta);
        }
    }

    /// <summary>本周结束日（周日）。</summary>
    public static DateTime WeekEnd => WeekStart.AddDays(6);
}
