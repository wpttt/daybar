using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DayBar.Models;
using DayBar.Services;
using DayBar.Views;

namespace DayBar.Views.Pages;

/// <summary>
/// 「概览」页（0.2.0，原「回顾与总结」）：
/// header → 全年任务日历热力图 → 时段选择 → KPI 三卡（点击定位到对应面板）→ 近 N 天完成柱状图
/// → 时间分布 + 项目统计（自适应并排）→ 已完成任务 / 逾期任务 / 待办任务三面板，整页纵向滚动。
/// 所有统计都从 <see cref="OverviewStats"/> 现算，不写 Store。
/// </summary>
public static class OverviewPage
{
    /// <summary>整页会被重建（vm.Changed 等），滚动位置存在这里，恢复时用。</summary>
    private static double _scrollY;

    /// <summary>热力图年份：0 = 跟随今年；整页重建后保留。</summary>
    private static int _heatYear;

    /// <summary>统计时段：7 / 30 天，0 = 全部时间。整页重建后保留。</summary>
    private static int _rangeDays = 7;

    private static readonly (int Days, string Label)[] Ranges = { (7, "近 7 天"), (30, "近 30 天"), (0, "全部") };

    public static Control Build(WorkbenchContext ctx)
    {
        var vm = ctx.Vm;
        var today = DateTime.Today;

        var stats = OverviewStats.Build(vm.Tasks, today, _rangeDays);
        var doneCount = stats.Done.Count;
        var overdueCount = stats.Overdue.Count;
        var pendingCount = stats.Pending.Count;

        // 柱状图：近 7 / 30 天逐日；选「全部」时也只画最近 30 天（旧 → 新）
        var barDays = _rangeDays == 0 ? 30 : _rangeDays;
        var doneAll = vm.Tasks.Where(t => t.IsDone).ToList();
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

        // 先建三个面板，KPI 卡的点击回调才能拿到它们的引用。
        var donePanel = Panel("已完成任务", $"共 {doneCount} 项", TaskList(stats.Done, TaskKind.Done, ctx));
        var overduePanel = Panel("逾期任务", $"共 {overdueCount} 项", TaskList(stats.Overdue, TaskKind.Overdue, ctx));
        var pendingPanel = Panel("待办任务", $"共 {pendingCount} 项", TaskList(stats.Pending, TaskKind.Pending, ctx));

        ScrollViewer? scroll = null;
        void Jump(Border panel)
        {
            if (scroll == null)
                return;
            if (panel.TranslatePoint(new Point(0, 0), scroll) is not { } p)
                return;
            var max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
            // p 是相对视口的位置；加上当前偏移量才是内容坐标，避免已滚动时定位偏上。
            var target = Math.Clamp(scroll.Offset.Y + p.Y - Palette.F(8), 0, Math.Max(0, max));
            scroll.Offset = new Vector(0, target);
            Flash(panel);
        }

        var root = new StackPanel
        {
            Spacing = Palette.F(14),
            Margin = new Thickness(Palette.F(16)),
        };
        root.Children.Add(Header(today, todayDone));
        var heatYear = _heatYear == 0 ? today.Year : _heatYear;
        var minYear = Math.Min(today.Year - 5, vm.Tasks.Select(t => t.StartAt?.Year ?? t.CreatedAt.Year).DefaultIfEmpty(today.Year).Min());
        var maxYear = Math.Max(today.Year + 1, vm.Tasks.Select(t => t.StartAt?.Year ?? t.CreatedAt.Year).DefaultIfEmpty(today.Year).Max());
        heatYear = Math.Clamp(heatYear, minYear, maxYear);
        var heatMap = CalendarQuery.Build(vm.Tasks, new DateTime(heatYear, 1, 1), new DateTime(heatYear, 12, 31)).Days
            .ToDictionary(d => d.Date, d => d.Items.Count);
        root.Children.Add(Panel("任务分布", null,
            new YearHeatmap(heatYear, heatMap,
                day =>
                {
                    ctx.SelectedDate = day;
                    ctx.MonthOffset = (day.Year - today.Year) * 12 + day.Month - today.Month;
                    ctx.Navigate("日历");
                }),
            YearPicker(ctx, heatYear, minYear, maxYear)));
        root.Children.Add(RangeChips(ctx));
        root.Children.Add(KpiRow(doneCount, overdueCount, pendingCount,
            () => Jump(donePanel), () => Jump(overduePanel), () => Jump(pendingPanel)));
        root.Children.Add(Panel($"近 {barDays} 天完成", $"合计 {weekTotal} 项", new WeeklyBarChart(week)));
        root.Children.Add(new ResponsiveColumns(2, 820)
        {
            Children =
            {
                Panel("分类统计", doneCount > 0 ? $"共 {doneCount} 项已完成" : null, Breakdown(CategorySlices(stats.Done))),
                Panel("项目统计", doneCount > 0 ? $"共 {doneCount} 项已完成" : null, ProjectBreakdown(stats.Done)),
            },
        });
        root.Children.Add(new ResponsiveColumns(3, 900)
        {
            Children = { donePanel, overduePanel, pendingPanel },
        });

        var scrollViewer = new AutoHideScrollViewer
        {
            Content = root,
        };
        scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            // 滚轮只在任务列表的可见内容区滚动列表；列表右侧留给滚动条的空白带、
            // 面板间隙、面板内边距等一律滚动整页，避免"空隙里滚轮却滚了上面的列表"。
            if (IsOverListContent(scrollViewer, e))
                return;
            var max = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
            scrollViewer.Offset = new Vector(0, Math.Clamp(scrollViewer.Offset.Y - e.Delta.Y * 50, 0, max));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        scroll = scrollViewer;
        KeepScroll(scrollViewer);

        return new Border
        {
            Background = Palette.B(Palette.Bg),
            Child = scrollViewer,
        };
    }

    private enum TaskKind { Done, Overdue, Pending }

    /// <summary>指针是否在某个任务列表的可见内容区（表头 + 行，不含右侧滚动条留白与列表外区域）。</summary>
    private static bool IsOverListContent(Control page, PointerWheelEventArgs e)
    {
        var p = e.GetPosition(page);
        foreach (var list in page.GetVisualDescendants().OfType<AutoHideScrollViewer>())
        {
            if (ReferenceEquals(list, page) || list.Content is not Control content)
                continue;
            if (list.TranslatePoint(new Point(0, 0), page) is not { } listOrigin)
                continue;
            if (content.TranslatePoint(new Point(0, 0), page) is not { } contentOrigin)
                continue;
            var x0 = contentOrigin.X;
            var x1 = contentOrigin.X + content.Bounds.Width;
            var y0 = listOrigin.Y;
            var y1 = listOrigin.Y + list.Bounds.Height;
            if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1)
                return true;
        }
        return false;
    }

    // ── header ──────────────────────────────────────────────────────────

    private static Control Header(DateTime today, int todayDone)
    {
        var stack = new StackPanel
        {
            Spacing = Palette.F(2),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        stack.Children.Add(Kit.Text("概览", 16, Palette.Title, FontWeight.SemiBold));
        stack.Children.Add(Kit.Text(
            $"今天 · {today.ToString("M月d日", ReviewDraw.Zh)} · 今日已完成 {todayDone} 项", 11, Palette.Text3));
        return stack;
    }

    // ── KPI ─────────────────────────────────────────────────────────────

    private static Control KpiRow(int done, int overdue, int pending,
        Action onDone, Action onOverdue, Action onPending)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        Place(grid, KpiCard(done, "已完成", Palette.Green, "已完成", onDone), 0, new Thickness(0, 0, 5, 0));
        Place(grid, KpiCard(overdue, "逾期", Palette.Red, "逾期", onOverdue), 1, new Thickness(0, 0, 5, 0));
        Place(grid, KpiCard(pending, "待办", Palette.Accent, "列表", onPending), 2, new Thickness(0));
        return grid;
    }

    /// <summary>macOS <c>KPICard</c>：30 圆图标（tint 18%）+ 值 22 semibold + 标签 11，tint 10% 底 + 20% 描边。可点击定位。</summary>
    private static Border KpiCard(int value, string label, Color tint, string icon, Action? click = null)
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

        var card = Kit.TintedPanel(row, tint, padX: 12, padY: 9, radius: 10, fill: 0.10, stroke: 0.20);
        if (click != null)
        {
            card.Cursor = new Cursor(StandardCursorType.Hand);
            card.Tapped += (_, e) =>
            {
                e.Handled = true;
                Ui.MarkTap(card, e);
                click();
            };
        }
        return card;
    }

    /// <summary>KPI 点击后给面板描边高亮约 1.2 秒。</summary>
    private static void Flash(Border panel)
    {
        var oldBrush = panel.BorderBrush;
        var oldThickness = panel.BorderThickness;
        panel.BorderBrush = Palette.B(Palette.Accent);
        panel.BorderThickness = new Thickness(Palette.F(1.5));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            panel.BorderBrush = oldBrush;
            panel.BorderThickness = oldThickness;
        };
        timer.Start();
    }

    // ── 通用面板 ────────────────────────────────────────────────────────

    /// <summary>macOS <c>ReviewPanel</c>：标题 12 semibold + 可选副标题 10，内边距 14，卡片圆角 12；right 放到标题行右端。</summary>
    private static Border Panel(string title, string? subtitle, Control content, Control? right = null)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var titles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(6), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Kit.Text(title, 12, Palette.Title, FontWeight.SemiBold));
        if (subtitle != null)
            titles.Children.Add(Kit.Text(subtitle, 10, Palette.Text3));
        Grid.SetColumn(titles, 0);
        head.Children.Add(titles);
        if (right != null)
        {
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 1);
            head.Children.Add(right);
        }

        var stack = new StackPanel { Spacing = Palette.F(10) };
        stack.Children.Add(head);
        stack.Children.Add(content);

        return Kit.Panel(stack, pad: 14, radius: 12);
    }

    private static Control YearPicker(WorkbenchContext ctx, int year, int minYear, int maxYear)
    {
        var prev = Kit.IconButton("左", () => { _heatYear = Math.Max(minYear, year - 1); ctx.Refresh(); }, 10, "上一年", Palette.Text2);
        var next = Kit.IconButton("右", () => { _heatYear = Math.Min(maxYear, year + 1); ctx.Refresh(); }, 10, "下一年", Palette.Text2);
        var label = Kit.Plain(
            Kit.Text($"{year} 年", 12, Palette.Text2, FontWeight.Medium),
            () => { _heatYear = 0; ctx.Refresh(); },
            help: "回到今年");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(2), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(prev);
        row.Children.Add(label);
        row.Children.Add(next);
        return row;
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

    // ── 三面板任务列表 ──────────────────────────────────────────────────

    private static Control TaskList(IReadOnlyList<TaskItem> tasks, TaskKind kind, WorkbenchContext ctx)
    {
        if (tasks.Count == 0)
        {
            var hint = kind switch
            {
                TaskKind.Done => "该时段没有已完成任务",
                TaskKind.Overdue => "该时段没有逾期任务",
                _ => "该时段没有待办任务",
            };
            var text = Kit.Text(hint, 11, Palette.Text3);
            text.Margin = new Thickness(0, Palette.F(8));
            return text;
        }

        var stack = new StackPanel
        {
            Spacing = 0,
            // 右侧留白：滚动条已经移到面板右缘（见 TaskList 的负外边距），这里让内容与滚动条保持距离。
            Margin = new Thickness(0, 0, Palette.F(22), 0),
        };
        // 默认只露出 8 行（表头 + 8 条任务），其余滚动查看。
        // 用实际测量行高（含 Grid 外边距、Plain 的 padY 和分隔线），否则 8 行放不下。
        var head = ListHeader(kind);
        stack.Children.Add(head);
        var probe = new Size(1000, double.PositiveInfinity);
        head.Measure(probe);
        var maxHeight = head.DesiredSize.Height;
        var shown = 0;
        foreach (var task in tasks)
        {
            var row = TaskRow(task, kind, ctx);
            var hairline = Kit.Hairline();
            stack.Children.Add(row);
            stack.Children.Add(hairline);
            if (shown >= 8)
                continue;
            row.Measure(probe);
            hairline.Measure(probe);
            maxHeight += row.DesiredSize.Height + hairline.DesiredSize.Height;
            shown++;
        }

        var scroll = new AutoHideScrollViewer
        {
            Content = stack,
            MaxHeight = maxHeight,
            // 让滚动条贴着面板右缘（Panel 内边距 14，这里只留 4）。
            Margin = new Thickness(0, 0, -Palette.F(10), 0),
        };
        return scroll;
    }

    private static Control ListHeader(TaskKind kind)
    {
        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(0, 0, 0, Palette.F(6)),
        };
        Place(head, Kit.Text("任务", 10, Palette.Text3), 0, new Thickness(0));
        Place(head, TimeCell(Kit.Text(kind switch
        {
            TaskKind.Done => "完成时间",
            TaskKind.Overdue => "截止时间",
            _ => "时间",
        }, 10, Palette.Text3)), 2, new Thickness(0));
        return head;
    }

    private static Border TaskRow(TaskItem task, TaskKind kind, WorkbenchContext ctx)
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

        var stamp = kind switch
        {
            TaskKind.Done => task.DoneAt?.ToString("M月d日 HH:mm", ReviewDraw.Zh) ?? "—",
            TaskKind.Overdue => task.DueAt?.ToString("M月d日 HH:mm", ReviewDraw.Zh) ?? "—",
            _ => task.HasDeadline && task.DueAt.HasValue
                ? task.DueAt.Value.ToString("M月d日 HH:mm", ReviewDraw.Zh)
                : task.StartAt?.ToString("M月d日 HH:mm", ReviewDraw.Zh) ?? "—",
        };
        Place(row, TimeCell(Kit.Text(stamp, 11, Palette.Text3)), 2, new Thickness(0));

        return Kit.Plain(row, () => ctx.Edit(task),
            bg: Colors.Transparent, hoverBg: Palette.A(Palette.Text3, 0.08),
            padX: 4, padY: 3, radius: 6, help: TaskTip.Text(task));
    }

    /// <summary>时间列：固定宽 92，右对齐（macOS <c>.frame(width: 92, alignment: .trailing)</c>）。</summary>
    private static TextBlock TimeCell(TextBlock text)
    {
        text.Width = Palette.F(92);
        text.TextAlignment = TextAlignment.Right;
        text.HorizontalAlignment = HorizontalAlignment.Right;
        return text;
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
                Background = Palette.B(Palette.Scheme),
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
