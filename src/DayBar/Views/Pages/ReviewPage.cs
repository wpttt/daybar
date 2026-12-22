using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;
using DayBar.Views;

namespace DayBar.Views.Pages;

/// <summary>
/// 「回顾与总结」页（对齐 macOS <c>App/ReviewView.swift</c>）：
/// header → KPI 三卡 → 近 7 天完成柱状图 → 时间分布环形图 → 最近完成的任务明细，整页纵向滚动。
/// 所有统计都从 <c>ctx.Vm.Tasks</c> 现算，不写 Store。
/// </summary>
public static class ReviewPage
{
    /// <summary>整页会被重建（vm.Changed 等），滚动位置存在这里，恢复时用。</summary>
    private static double _scrollY;

    /// <summary>统计时段：7 / 30 天，0 = 全部时间。整页重建后保留。</summary>
    private static int _rangeDays = 7;

    private static readonly (int Days, string Label)[] Ranges = { (7, "近 7 天"), (30, "近 30 天"), (0, "全部") };

    public static Control Build(WorkbenchContext ctx)
    {
        var vm = ctx.Vm;
        var today = DateTime.Today;

        var doneAll = vm.Tasks.Where(t => t.IsDone).ToList();
        var rangeStart = _rangeDays > 0 ? today.AddDays(-(_rangeDays - 1)) : (DateTime?)null;
        var doneTasks = rangeStart == null
            ? doneAll
            : doneAll.Where(t => t.DoneAt.HasValue && t.DoneAt.Value >= rangeStart.Value).ToList();
        var doneCount = doneTasks.Count;
        var overdueCount = vm.Overdue.Count();
        var pendingCount = vm.Pending.Count();

        // 柱状图：近 7 / 30 天逐日；选「全部」时也只画最近 30 天（旧 → 新）
        var barDays = _rangeDays == 0 ? 30 : _rangeDays;
        var week = new List<ReviewDay>(barDays);
        for (var offset = barDays - 1; offset >= 0; offset--)
        {
            var day = today.AddDays(-offset);
            var next = day.AddDays(1);
            var count = doneAll.Count(t => t.DoneAt.HasValue && t.DoneAt.Value >= day && t.DoneAt.Value < next);
            week.Add(new ReviewDay(day, count));
        }
        var weekTotal = week.Sum(d => d.Count);
        var todayDone = week[^1].Count;

        var root = new StackPanel
        {
            Spacing = Palette.F(14),
            Margin = new Thickness(Palette.F(16)),
        };
        root.Children.Add(Header(today, todayDone));
        root.Children.Add(RangeChips(ctx));
        root.Children.Add(KpiRow(doneCount, overdueCount, pendingCount));
        root.Children.Add(Panel($"近 {barDays} 天完成", $"合计 {weekTotal} 项", new WeeklyBarChart(week)));
        root.Children.Add(Panel("时间分布", doneCount > 0 ? $"共 {doneCount} 项已完成" : null,
            Breakdown(CategorySlices(doneTasks))));
        root.Children.Add(Panel("项目统计", doneCount > 0 ? $"共 {doneCount} 项已完成" : null,
            ProjectBreakdown(doneTasks)));
        root.Children.Add(Panel("任务明细", "最近完成", DetailTable(doneTasks)));

        var scroll = new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        KeepScroll(scroll);

        return new Border
        {
            Background = Palette.B(Palette.Bg),
            Child = scroll,
        };
    }

    // ── header ──────────────────────────────────────────────────────────

    private static Control Header(DateTime today, int todayDone)
    {
        var stack = new StackPanel
        {
            Spacing = Palette.F(2),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        stack.Children.Add(Kit.Text("回顾与总结", 16, Palette.Text, FontWeight.SemiBold));
        stack.Children.Add(Kit.Text(
            $"今天 · {today.ToString("M月d日", ReviewDraw.Zh)} · 今日已完成 {todayDone} 项", 11, Palette.Text3));
        return stack;
    }

    // ── KPI ─────────────────────────────────────────────────────────────

    private static Control KpiRow(int done, int overdue, int pending)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        Place(grid, KpiCard(done, "已完成", Palette.Green, "已完成"), 0, new Thickness(0, 0, 5, 0));
        Place(grid, KpiCard(overdue, "逾期", Palette.Red, "警告"), 1, new Thickness(5, 0, 5, 0));
        Place(grid, KpiCard(pending, "待办", Palette.Text2, "列表"), 2, new Thickness(5, 0, 0, 0));
        return grid;
    }

    /// <summary>macOS <c>KPICard</c>：30 圆图标（tint 18%）+ 值 22 semibold + 标签 11，tint 10% 底 + 20% 描边。</summary>
    private static Control KpiCard(int value, string label, Color tint, string icon)
    {
        var iconBox = new Border
        {
            Width = Palette.F(30),
            Height = Palette.F(30),
            CornerRadius = new CornerRadius(Palette.F(15)),
            Background = Palette.BA(tint, 0.18),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Icon(icon, tint, 14, 1.6),
        };

        var texts = new StackPanel
        {
            Spacing = Palette.F(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        texts.Children.Add(Kit.Text(value.ToString(CultureInfo.InvariantCulture), 22, tint, FontWeight.SemiBold));
        texts.Children.Add(Kit.Text(label, 11, Palette.Text3));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(10) };
        row.Children.Add(iconBox);
        row.Children.Add(texts);

        return Kit.TintedPanel(row, tint, padX: 12, padY: 9, radius: 10, fill: 0.10, stroke: 0.20);
    }

    // ── 通用面板 ────────────────────────────────────────────────────────

    /// <summary>macOS <c>ReviewPanel</c>：标题 12 semibold + 可选副标题 10，内边距 14，卡片圆角 12。</summary>
    private static Control Panel(string title, string? subtitle, Control content)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(6) };
        head.Children.Add(Kit.Text(title, 12, Palette.Text, FontWeight.SemiBold));
        if (subtitle != null)
            head.Children.Add(Kit.Text(subtitle, 10, Palette.Text3));

        var stack = new StackPanel { Spacing = Palette.F(10) };
        stack.Children.Add(head);
        stack.Children.Add(content);

        return Kit.Panel(stack, pad: 14, radius: 12);
    }

    private static Control EmptyHint()
    {
        var text = Kit.Text("还没有已完成的任务", 11, Palette.Text3);
        text.Margin = new Thickness(0, Palette.F(8));
        return text;
    }

    // ── 时段选择 ────────────────────────────────────────────────────────

    private static Control RangeChips(WorkbenchContext ctx)
    {
        var chips = new List<Control>();
        foreach (var (days, label) in Ranges)
        {
            var d = days;
            chips.Add(Kit.Chip(label, _rangeDays == d,
                () => { _rangeDays = d; ctx.Refresh(); },
                help: d == 0 ? "统计全部时间" : $"只统计最近 {d} 天"));
        }
        var bar = Kit.ChipBar(chips);
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        return bar;
    }

    // ── 项目统计 ────────────────────────────────────────────────────────

    /// <summary>按项目标签统计已完成量：名称 + 占比条 + 数量 + 百分比；没填项目的归到「未填项目」。</summary>
    private static Control ProjectBreakdown(IReadOnlyList<TaskItem> doneTasks)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in doneTasks)
        {
            var name = string.IsNullOrWhiteSpace(t.Project) ? "未填项目" : t.Project!.Trim();
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }
        if (counts.Count == 0)
            return EmptyHint();

        var total = counts.Values.Sum();
        var max = counts.Values.Max();
        var stack = new StackPanel { Spacing = Palette.F(6) };
        foreach (var kv in counts.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };

            var name = Kit.Text(kv.Key, 11, Palette.Text2, maxLines: 1);
            name.Width = Palette.F(96);
            Place(row, name, 0, new Thickness(0, 0, Palette.F(10), 0));

            // 占比条：已完成量 : 剩余量 用星号列宽表示，不需要知道实际像素宽度
            var bar = new Grid { Height = Palette.F(6), VerticalAlignment = VerticalAlignment.Center };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(kv.Value, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, max - kv.Value), GridUnitType.Star) });
            var fill = new Border
            {
                Background = Palette.B(Palette.Accent),
                CornerRadius = new CornerRadius(Palette.F(3)),
            };
            Grid.SetColumn(fill, 0);
            bar.Children.Add(fill);
            if (max - kv.Value > 0)
            {
                var track = new Border
                {
                    Background = Palette.B(Palette.Line),
                    CornerRadius = new CornerRadius(Palette.F(3)),
                };
                Grid.SetColumn(track, 1);
                bar.Children.Add(track);
            }
            Place(row, bar, 1, new Thickness(0, 0, Palette.F(12), 0));

            var count = Kit.Text(kv.Value.ToString(CultureInfo.InvariantCulture), 11, Palette.Text, FontWeight.Medium);
            Place(row, count, 2, new Thickness(0, 0, Palette.F(6), 0));

            var percent = Kit.Text(PercentText(kv.Value, total), 10, Palette.Text3);
            percent.Width = Palette.F(38);
            percent.TextAlignment = TextAlignment.Right;
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            Place(row, percent, 3, new Thickness(0));

            stack.Children.Add(row);
        }
        return stack;
    }

    // ── 时间分布 ────────────────────────────────────────────────────────

    /// <summary>已完成任务按分类计数：工作/学习/生活/个人优先，其余按名字排在后面。</summary>
    private static List<ReviewSlice> CategorySlices(IReadOnlyList<TaskItem> doneTasks)
    {
        var counts = new Dictionary<string, int>();
        foreach (var t in doneTasks)
            counts[t.Category] = counts.GetValueOrDefault(t.Category) + 1;

        var known = new[] { "工作", "学习", "生活", "个人" };
        var result = new List<ReviewSlice>();
        foreach (var name in known)
        {
            if (counts.TryGetValue(name, out var c) && c > 0)
                result.Add(new ReviewSlice(name, c));
        }
        foreach (var name in counts.Keys.Where(n => !known.Contains(n)).OrderBy(n => n, StringComparer.Ordinal))
        {
            if (counts[name] > 0)
                result.Add(new ReviewSlice(name, counts[name]));
        }
        return result;
    }

    /// <summary>macOS <c>CategoryBreakdown</c>：环形图（外圈 padding 8）+ 图例，间距 22。</summary>
    private static Control Breakdown(IReadOnlyList<ReviewSlice> slices)
    {
        if (slices.Count == 0)
            return EmptyHint();

        var total = slices.Sum(s => s.Count);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var donutBox = new Border
        {
            Padding = new Thickness(Palette.F(8)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new CategoryDonut(slices),
        };
        Place(grid, donutBox, 0, new Thickness(0, 0, Palette.F(22), 0));

        var legend = new StackPanel
        {
            Spacing = Palette.F(6),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        foreach (var slice in slices)
            legend.Children.Add(LegendRow(slice, total));
        Place(grid, legend, 1, new Thickness(0));

        return grid;
    }

    private static Control LegendRow(ReviewSlice slice, int total)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            MaxWidth = Palette.F(220),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        var dot = Kit.Dot(Palette.CategoryColor(slice.Name), 8);
        Place(grid, dot, 0, new Thickness(0, 0, Palette.F(6), 0));

        var name = Kit.Text(slice.Name, 11, Palette.Text2);
        Place(grid, name, 1, new Thickness(0, 0, Palette.F(12), 0));

        var count = Kit.Text(slice.Count.ToString(CultureInfo.InvariantCulture), 11, Palette.Text, FontWeight.Medium);
        Place(grid, count, 2, new Thickness(0, 0, Palette.F(6), 0));

        var percent = Kit.Text(PercentText(slice.Count, total), 10, Palette.Text3);
        percent.Width = Palette.F(38);
        percent.TextAlignment = TextAlignment.Right;
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        Place(grid, percent, 3, new Thickness(0));

        return grid;
    }

    private static string PercentText(int count, int total)
        => total <= 0
            ? "0%"
            : $"{(int)Math.Round(count * 100.0 / total, MidpointRounding.AwayFromZero)}%";

    // ── 任务明细 ────────────────────────────────────────────────────────

    /// <summary>最近完成的 8 条：分类圆点 + 标题 + 完成时间（M月d日 HH:mm），行间 1px 分隔线。</summary>
    private static Control DetailTable(IReadOnlyList<TaskItem> doneTasks)
    {
        var recent = doneTasks
            .Where(t => t.DoneAt.HasValue)
            .OrderByDescending(t => t.DoneAt!.Value)
            .Take(8)
            .ToList();
        if (recent.Count == 0)
            return EmptyHint();

        var stack = new StackPanel { Spacing = 0 };

        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(0, 0, 0, Palette.F(6)),
        };
        Place(head, Kit.Text("任务", 10, Palette.Text3), 0, new Thickness(0));
        Place(head, TimeCell(Kit.Text("完成时间", 10, Palette.Text3)), 2, new Thickness(0));
        stack.Children.Add(head);

        foreach (var task in recent)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Margin = new Thickness(0, Palette.F(6)),
            };

            var dot = Kit.CategoryDot(task.Category, 7);
            Place(row, dot, 0, new Thickness(0, 0, Palette.F(8), 0));

            var title = Kit.Text(task.Title, 12, Palette.Text, maxLines: 1);
            Place(row, title, 1, new Thickness(0, 0, Palette.F(8), 0));

            var stamp = task.DoneAt.HasValue
                ? task.DoneAt.Value.ToString("M月d日 HH:mm", ReviewDraw.Zh)
                : "—";
            Place(row, TimeCell(Kit.Text(stamp, 11, Palette.Text3)), 2, new Thickness(0));

            stack.Children.Add(row);
            stack.Children.Add(Kit.Hairline());
        }

        return stack;
    }

    /// <summary>时间列：固定宽 92，右对齐（macOS <c>.frame(width: 92, alignment: .trailing)</c>）。</summary>
    private static TextBlock TimeCell(TextBlock text)
    {
        text.Width = Palette.F(92);
        text.TextAlignment = TextAlignment.Right;
        text.HorizontalAlignment = HorizontalAlignment.Right;
        return text;
    }

    // ── 小工具 ──────────────────────────────────────────────────────────

    private static void Place(Grid grid, Control control, int column, Thickness margin)
    {
        Grid.SetColumn(control, column);
        control.Margin = margin;
        grid.Children.Add(control);
    }

    /// <summary>整页重建会丢掉滚动位置：记录当前偏移，布局完成后再恢复（与设置页同一做法）。</summary>
    private static void KeepScroll(ScrollViewer sv)
    {
        var target = _scrollY;
        sv.ScrollChanged += (_, _) => _scrollY = sv.Offset.Y;
        if (target <= 0.5)
            return;

        var restored = false;
        void Restore()
        {
            if (restored)
                return;
            var max = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
            if (max <= 0.5)
                return;   // 布局还没算完，等下一次 LayoutUpdated
            restored = true;
            sv.Offset = new Vector(0, Math.Min(target, max));
        }
        sv.LayoutUpdated += (_, _) => Restore();
        Dispatcher.UIThread.Post(Restore, DispatcherPriority.Background);
    }
}
