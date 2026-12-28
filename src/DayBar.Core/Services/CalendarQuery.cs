using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 本地日期与 epoch 毫秒之间的换算。
///
/// 两端必须算出**同一个**毫秒数，否则日历按天查表就会查不到：
/// Swift 侧用 <c>Calendar.startOfDay</c>，C# 侧用 <c>DateTime.Date</c>，
/// 两者都是「本地时区的自然日零点」，但换算成毫秒时必须用同一套规则
/// （把 Unspecified 的本地时间按本地偏移折算成 UTC），否则差一个偏移量。
///
/// 这里的算法与 agent 的 <c>IpcJson.Ms</c> 一致，保证同一个时间在两条路上
/// 得到的毫秒数相同。
/// </summary>
public static class LocalDate
{
    /// <summary>本地时间 → epoch 毫秒（Unspecified 按本地时间理解）。</summary>
    public static long ToMs(DateTime local)
    {
        var dt = local.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(local, DateTimeKind.Local)
            : local;
        return (long)Math.Round((dt.ToUniversalTime() - DateTime.UnixEpoch).TotalMilliseconds);
    }

    /// <summary>epoch 毫秒 → 本地时间。</summary>
    public static DateTime FromMs(long ms)
        => DateTime.UnixEpoch.AddMilliseconds(ms).ToLocalTime();

    /// <summary>某个本地自然日的零点 → epoch 毫秒（用作「按天」的键）。</summary>
    public static long DayKey(DateTime localDate) => ToMs(localDate.Date);

    /// <summary>epoch 毫秒 → 所属本地自然日的零点毫秒。</summary>
    public static long DayKeyOfMs(long ms) => DayKey(FromMs(ms));
}

/// <summary>
/// 日历派生数据：把任务折算成「哪一天上有哪些东西」。
///
/// 这段以前写在 Swift 的 CalendarView 里（buildIndex / spans），而且就写在
/// <c>body</c> 里——每渲染一次就把全部任务重扫一遍，点一下日期要等它算完才动，
/// 表现就是「不跟手」。现在规则只在 Core 一份，agent 通过 <c>tasks.calendar</c>
/// 下发「按天聚合好的结果」，客户端按天查表即可。
///
/// 语义与旧 Swift 版逐条对齐：
///   · 没有任何时间信息的任务不上网格（只在右侧面板的「待安排」里出现）；
///   · 起始与截止都填了且不在同一天 → 跨天任务，在它经过的每一天都登记；
///   · 其余都是单日任务，画成圆点。
/// </summary>
public static class CalendarQuery
{
    /// <summary>任务在日历上的区间（按自然日取整）。</summary>
    public sealed record Span(TaskItem Task, DateTime From, DateTime To, bool IsMultiDay)
    {
        /// <summary>
        /// 泳道号（只有跨天任务才有意义）。
        ///
        /// 同一条跨天任务在它经过的每一天都必须拿到同一个道号，
        /// 否则横条在格与格之间会上下跳——视觉上就是「一条任务被拆成了几段」。
        /// 分配规则见 <see cref="CalendarQuery.Build"/>。
        /// </summary>
        public int Lane { get; init; }
    }

    /// <summary>某一天上的一项：跨天任务在它经过的每一天各出现一次。</summary>
    public sealed record Item(TaskItem Task, DateTime From, DateTime To, bool IsMultiDay);

    /// <summary>某一天的聚合结果。</summary>
    public sealed class Day
    {
        /// <summary>这一天的自然日零点。</summary>
        public DateTime Date { get; init; }
        /// <summary>当天所有项（含跨天任务），按「未完成 → 优先级 → 标题」排好。</summary>
        public List<Item> Items { get; set; } = new();
        /// <summary>当天要画横条的跨天任务，按「起点 → 优先级 → 标题」排好。</summary>
        public List<Span> Bars { get; set; } = new();
    }

    /// <summary>整个日历窗口的结果。</summary>
    public sealed class Result
    {
        /// <summary>有任务的日子（按日期升序）。</summary>
        public List<Day> Days { get; init; } = new();
        /// <summary>未完成的任务总数。</summary>
        public int Pending { get; init; }
        /// <summary>已逾期的任务数。</summary>
        public int Overdue { get; init; }
        /// <summary>
        /// 窗口里一共用了几条泳道（道号从 0 起，所以这里是「最大道号 + 1」）。
        ///
        /// 客户端按它决定横条区留多高——每格留一样高，
        /// 横条才能落在整张月历的同一条基线上。
        /// </summary>
        public int LaneCount { get; init; }
    }

    /// <summary>
    /// 任务 → 日历区间。
    ///
    /// 与旧 Swift 版逐条一致：起点取「起始日与截止日里更早的那个」，
    /// 终点取更晚的那个；只有「填了截止时间 + 填了起始时间 + 两者不同天」
    /// 才算跨天任务。
    /// </summary>
    public static List<Span> Spans(IEnumerable<TaskItem> tasks)
    {
        var result = new List<Span>();
        foreach (var t in tasks)
        {
            DateTime? start = t.StartAt?.Date;
            // 仅起始任务（HasDeadline=false）只看 StartAt；DueAt/SoftDue 一律不参与。
            DateTime? due = t.HasDeadline ? t.DueAt?.Date : null;
            var any = start ?? due;
            // 没有任何时间信息：不上网格。
            if (any == null)
                continue;
            var from = due != null && due < any ? due.Value : any.Value;
            var to = due != null && due > any ? due.Value : any.Value;
            var isMultiDay = t.HasDeadline && start != null && due != null && from < to;
            result.Add(new Span(t, from, to, isMultiDay));
        }
        return result;
    }

    /// <summary>
    /// 按天聚合：给出窗口内每一天的任务、圆点与横条。
    ///
    /// </summary>
    /// <param name="tasks">全部任务。</param>
    /// <param name="windowStart">窗口左端（含）。</param>
    /// <param name="windowEnd">窗口右端（含）。</param>
    public static Result Build(IEnumerable<TaskItem> tasks, DateTime windowStart, DateTime windowEnd)
    {
        var list = tasks.ToList();
        var spans = Spans(list);
        // 先分泳道，再按天聚合——每格里的条才知道自己该占第几道。
        var laneCount = AssignLanes(spans);

        var days = new Dictionary<DateTime, Day>();
        foreach (var span in spans)
        {
            // 跨天任务要登记到它经过的每一天；单日任务只登记一天。
            var last = span.To < windowEnd ? span.To : windowEnd;
            var day = span.From < windowStart ? windowStart : span.From;
            var guardCount = 0;
            while (day <= last && guardCount < 400)
            {
                if (!days.TryGetValue(day, out var entry))
                {
                    entry = new Day { Date = day };
                    days[day] = entry;
                }
                entry.Items.Add(new Item(span.Task, span.From, span.To, span.IsMultiDay));
                if (span.IsMultiDay)
                    entry.Bars.Add(span);
                day = day.AddDays(1);
                guardCount++;
            }
        }

        var result = new Result
        {
            Days = days.Values.OrderBy(d => d.Date).ToList(),
            Pending = list.Count(t => !t.IsDone),
            Overdue = list.Count(t => t.IsOverdue),
            LaneCount = laneCount,
        };

        foreach (var day in result.Days)
        {
            // 右侧面板的顺序：未完成在前 → 优先级高在前 → 标题。
            day.Items = day.Items
                .OrderBy(i => i.Task.IsDone ? 1 : 0)
                .ThenBy(i => i.Task.Priority)
                .ThenBy(i => i.Task.Title, StringComparer.Ordinal)
                .ToList();
            // 网格里横条的顺序：泳道在前（同一条任务在每一天都占同一道）。
            day.Bars = day.Bars
                .OrderBy(b => b.Lane)
                .ThenBy(b => b.From)
                .ThenBy(b => b.Task.Priority)
                .ThenBy(b => b.Task.Title, StringComparer.Ordinal)
                .ToList();
        }

        return result;
    }

    /// <summary>
    /// 给跨天任务分配泳道号，就地改写 spans 里的 Lane，返回一共用了几条道。
    ///
    /// 为什么需要它：横条是**逐格**画的——跨天任务在它经过的每一天各画一段，
    /// 拼起来才是一根连续的条。只要同一条任务在每一天都拿到同一个道号，
    /// 这根条就是直的；否则它会在格与格之间上下跳，看着像被拆成了好几段。
    ///
    /// 分配规则（区间图的贪心着色）：按「起点 → 优先级 → 标题」的顺序处理，
    /// 每条任务放进第一条「上一条任务的结束日 &lt; 本条任务的起点」的道。
    ///   · 不重叠的任务可以共用一道（不会凭空多出一条空行）；
    ///   · 重叠的任务必然分到不同的道（不会画在一起）。
    /// </summary>
    private static int AssignLanes(List<Span> spans)
    {
        // laneEnds[i] = 第 i 道上最后一条任务的结束日。
        var laneEnds = new List<DateTime>();
        var ordered = spans
            .Select((span, index) => (span, index))
            .Where(x => x.span.IsMultiDay)
            .OrderBy(x => x.span.From)
            .ThenBy(x => x.span.To)
            .ThenBy(x => x.span.Task.Priority)
            .ThenBy(x => x.span.Task.Title, StringComparer.Ordinal)
            .ThenBy(x => x.index)
            .ToList();

        foreach (var (span, index) in ordered)
        {
            var lane = 0;
            while (lane < laneEnds.Count && laneEnds[lane] >= span.From)
                lane++;
            if (lane == laneEnds.Count)
                laneEnds.Add(span.To);
            else
                laneEnds[lane] = span.To;
            spans[index] = span with { Lane = lane };
        }
        return laneEnds.Count;
    }
}
