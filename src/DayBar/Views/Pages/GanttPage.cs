using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Services;
using DayBar.Views;

namespace DayBar.Views.Pages;

/// <summary>
/// 甘特图页：对应 macOS 版 <c>GanttChartView</c>（顶栏 + 自绘时间轴画布）。
///
/// 时间窗长度可切换（周 / 双周 / 月 / 季度，默认双周），整窗铺满可用宽度，
/// 所以「滚动」表现为拖动平移时间窗（按整天对齐），没有滚动条。
/// </summary>
public static class GanttPage
{
    private static readonly (string Title, int Days)[] Spans =
    {
        ("周", 7),
        ("双周", 14),
        ("月", 30),
        ("季度", 90),
    };

    /// <summary>「今天」在时间轴上的默认位置：左侧黄金分割点（0.382）。</summary>
    private const double GoldenRatio = 0.382;

    /// <summary>首次进入时把时间窗摆到「今天在黄金分割位」的位置，之后不再抢用户的视角。</summary>
    private static bool _anchored;

    /// <summary>跨度名 → 天数（未知名字按默认的双周）。</summary>
    internal static int SpanDays(string? span)
    {
        foreach (var (title, days) in Spans)
        {
            if (title == span)
                return days;
        }
        return 14;
    }

    /// <summary>时间窗左端相对「今天」的偏移天数：今天在黄金分割位。</summary>
    internal static double AnchorOffset(int days) => -Math.Round(days * GoldenRatio);

    /// <summary>顶栏范围文字：「M/d – M/d · N 天」。</summary>
    internal static string RangeText(string? span, double offsetDays)
    {
        var days = SpanDays(span);
        var start = DateTime.Today.AddDays(Math.Round(offsetDays));
        var end = start.AddDays(days - 1);
        return $"{start.Month}/{start.Day} – {end.Month}/{end.Day} · {days} 天";
    }

    public static Control Build(WorkbenchContext ctx)
    {
        var span = ctx.GanttSpan;
        if (SpanDays(span) == 14 && span != "双周")
        {
            span = "双周";
            ctx.GanttSpan = span;
        }
        var days = SpanDays(span);
        if (!_anchored)
        {
            _anchored = true;
            ctx.GanttOffsetDays = AnchorOffset(days);
        }

        // ── 顶栏 ──
        var rangeLabel = Kit.Text(RangeText(span, ctx.GanttOffsetDays), 11, Palette.Text3, maxLines: 1);

        var items = new List<(string Label, bool Active, Action Click, string? Help)>();
        foreach (var (title, d) in Spans)
        {
            var t = title;
            var dd = d;
            items.Add((t, t == span, () =>
            {
                // 换长度时保持「今天」在黄金分割位，不然会跳到很尴尬的位置。
                ctx.GanttSpan = t;
                ctx.GanttOffsetDays = AnchorOffset(dd);
                ctx.Refresh();
            }, $"显示{t}范围"));
        }

        var todayRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        todayRow.Children.Add(Ui.Icon("定位", Palette.OnScheme, 11, 1.5));
        todayRow.Children.Add(Kit.Text("今天", 11, Palette.OnScheme, FontWeight.SemiBold));
        var todayBtn = Kit.Plain(todayRow, () =>
        {
            ctx.GanttOffsetDays = AnchorOffset(days);
            ctx.Refresh();
        }, bg: Palette.Scheme, hoverBg: Palette.Blend(Palette.Scheme, Colors.Black, 0.08),
            padX: 9, padY: 3, radius: 999, help: "把时间窗移回今天");

        // 范围文字占星号列（窗口窄时省略号截断），跨度切换与「今天」贴右边 —— 对应 macOS 的 Spacer。
        var segmented = Kit.Segmented(items);
        Grid.SetColumn(rangeLabel, 0);
        Grid.SetColumn(segmented, 1);
        Grid.SetColumn(todayBtn, 2);
        rangeLabel.VerticalAlignment = VerticalAlignment.Center;
        todayBtn.VerticalAlignment = VerticalAlignment.Center;

        var topBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            ColumnSpacing = Palette.F(8),
            Margin = new Thickness(Palette.F(12), Palette.F(9), Palette.F(12), Palette.F(7)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        topBar.Children.Add(rangeLabel);
        topBar.Children.Add(segmented);
        topBar.Children.Add(todayBtn);

        // ── 画布 ──
        var canvas = new GanttCanvas(ctx)
        {
            Margin = new Thickness(Palette.F(10), 0, Palette.F(10), Palette.F(10)),
            MinHeight = Palette.F(60),
        };
        // 拖动/滚轮平移时只重画画布并更新范围文字，不重建整页（重建会打断拖拽）
        canvas.OffsetChanged += () => rangeLabel.Text = RangeText(ctx.GanttSpan, ctx.GanttOffsetDays);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(topBar, 0);
        Grid.SetRow(canvas, 1);
        grid.Children.Add(topBar);
        grid.Children.Add(canvas);

        // 与任务/已完成/日历页一致：整页就是纯背景 Border，不套卡片（卡片会多出一圈圆角）。
        return new Border
        {
            Background = Palette.B(Palette.Bg),
            Child = grid,
        };
    }
}
