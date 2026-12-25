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
using DayBar.Models;
using DayBar.Services;
using DayBar.Views;

namespace DayBar.Views.Pages;

/// <summary>日历页：月网格 + 当天面板（按 macOS CalendarView 规格实现）。</summary>
public static class CalendarPage
{
    private static readonly string[] WeekdayShort = { "日", "一", "二", "三", "四", "五", "六" };
    private static readonly string[] WeekdayLong = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };

    private static DateTime _lastTapDay = DateTime.MinValue;
    private static DateTime _lastTapAt = DateTime.MinValue;
    private static DateTime _lastNewDay = DateTime.MinValue;
    private static DateTime _lastNewAt = DateTime.MinValue;

    private sealed class Bar
    {
        public TaskItem Task = null!;
        public DateTime From;
        public DateTime To;
    }

    private static int FirstWeekday => (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    public static Control Build(WorkbenchContext ctx)
    {
        var today = DateTime.Today;
        var anchor = new DateTime(today.Year, today.Month, 1).AddMonths(ctx.MonthOffset);
        var selected = ctx.SelectedDate.Date;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        var header = BuildHeader(ctx, anchor);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var body = BuildBody(ctx, anchor, selected);
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        return new Border
        {
            Padding = new Thickness(Palette.F(16)),
            Background = Palette.B(Palette.Bg),
            Child = root,
        };
    }

    // ── header ────────────────────────────────────────────────────────

    private static Control BuildHeader(WorkbenchContext ctx, DateTime anchor)
    {
        var g = new Grid
        {
            Margin = new Thickness(0, 0, 0, Palette.F(10)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (int i = 0; i < 4; i++)
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        var prev = NavButton("左", "上个月", () => ShiftMonth(ctx, -1));
        Grid.SetColumn(prev, 0);
        g.Children.Add(prev);

        var title = new TextBlock
        {
            Text = anchor.Year + " 年 " + anchor.Month + " 月",
            FontSize = Palette.F(16),
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.B(Palette.Text),
            MinWidth = Palette.F(110),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Palette.F(8), 0),
        };
        Grid.SetColumn(title, 1);
        g.Children.Add(title);

        var next = NavButton("右", "下个月", () => ShiftMonth(ctx, 1));
        Grid.SetColumn(next, 2);
        g.Children.Add(next);

        var todayBtn = Kit.Plain(
            new TextBlock
            {
                Text = "今天",
                FontSize = Palette.F(11.5),
                FontWeight = FontWeight.Medium,
                Foreground = Palette.B(Palette.Accent),
                VerticalAlignment = VerticalAlignment.Center,
            },
            () =>
            {
                ctx.MonthOffset = 0;
                ctx.SelectedDate = DateTime.Today;
                ctx.Refresh();
            },
            bg: Palette.A(Palette.Accent, 0.10),
            hoverBg: Palette.A(Palette.Accent, 0.18),
            padX: 9, padY: 4, radius: 999);
        todayBtn.Margin = new Thickness(Palette.F(2), 0, 0, 0);
        todayBtn.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(todayBtn, 3);
        g.Children.Add(todayBtn);

        var summary = new TextBlock
        {
            Text = "共 " + ctx.Vm.Pending.Count() + " 项待办 · 逾期 " + ctx.Vm.Overdue.Count() + " 项",
            FontSize = Palette.F(11),
            Foreground = Palette.B(Palette.Text3),
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Palette.F(12), 0, 0, 0),
        };
        Grid.SetColumn(summary, 5);
        g.Children.Add(summary);

        return g;
    }

    private static Control NavButton(string icon, string help, Action click)
    {
        // macOS chevron.left / chevron.right：22×22，图标 11pt semibold，text2。
        var b = Kit.IconButton(icon, click, size: 11, help: help, color: Palette.Text2);
        b.VerticalAlignment = VerticalAlignment.Center;
        b.Margin = new Thickness(0, 0, Palette.F(8), 0);
        return b;
    }

    private static void ShiftMonth(WorkbenchContext ctx, int delta)
    {
        var cur = ctx.SelectedDate.Date;
        var today = DateTime.Today;
        var anchor = new DateTime(today.Year, today.Month, 1).AddMonths(ctx.MonthOffset + delta);
        var day = Math.Min(cur.Day, DateTime.DaysInMonth(anchor.Year, anchor.Month));
        ctx.MonthOffset += delta;
        ctx.SelectedDate = new DateTime(anchor.Year, anchor.Month, day);
        ctx.Refresh();
    }

    // ── body ──────────────────────────────────────────────────────────

    private static Control BuildBody(WorkbenchContext ctx, DateTime anchor, DateTime selected)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        left.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        var weekday = BuildWeekdayHeader();
        Grid.SetRow(weekday, 0);
        left.Children.Add(weekday);

        var grid = BuildMonthGrid(ctx, anchor, selected);
        Grid.SetRow(grid, 1);
        left.Children.Add(grid);

        Grid.SetColumn(left, 0);
        g.Children.Add(left);

        var right = BuildDayPanel(ctx, selected);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);

        return g;
    }

    private static Control BuildWeekdayHeader()
    {
        var g = new Grid { Height = Palette.F(20) };
        for (int i = 0; i < 7; i++)
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        for (int i = 0; i < 7; i++)
        {
            var t = new TextBlock
            {
                Text = WeekdayShort[(FirstWeekday + i) % 7],
                FontSize = Palette.F(11),
                FontWeight = FontWeight.Medium,
                Foreground = Palette.B(Palette.Text3),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, Palette.F(1), 0),
            };
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        return g;
    }

    private static Control BuildMonthGrid(WorkbenchContext ctx, DateTime anchor, DateTime selected)
    {
        var g = new Grid { Background = Palette.B(Palette.Line) };
        for (int r = 0; r < 6; r++)
            g.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        for (int c = 0; c < 7; c++)
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        var firstOfMonth = new DateTime(anchor.Year, anchor.Month, 1);
        int lead = ((int)firstOfMonth.DayOfWeek - FirstWeekday + 7) % 7;
        var start = firstOfMonth.AddDays(-lead);
        var today = DateTime.Today;

        for (int i = 0; i < 42; i++)
        {
            var day = start.AddDays(i);
            bool isWeekStart = (int)day.DayOfWeek == FirstWeekday;
            var cell = BuildDayCell(ctx, day, anchor.Month, day == today, day == selected, isWeekStart);
            Grid.SetRow(cell, i / 7);
            Grid.SetColumn(cell, i % 7);
            g.Children.Add(cell);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(Palette.F(10)),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(Palette.Line),
            ClipToBounds = true,
            Child = g,
        };
    }

    private static Control BuildDayCell(WorkbenchContext ctx, DateTime day, int anchorMonth,
        bool isToday, bool isSelected, bool isWeekStart)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = Palette.F(3),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var num = new TextBlock
        {
            Text = day.Day.ToString(CultureInfo.InvariantCulture),
            FontSize = Palette.F(11),
            FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
            Foreground = Palette.B(isToday
                ? Colors.White
                : (day.Month == anchorMonth ? Palette.Text2 : Palette.A(Palette.Text3, 0.7))),
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(Palette.F(999)),
            Padding = new Thickness(Palette.F(5), Palette.F(1), Palette.F(5), Palette.F(1)),
            Background = Palette.B(isToday ? Palette.Accent : Colors.Transparent),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = num,
        });

        // 条在上、点在下：跨天任务条的位置不再被当天圆点行顶开，
        // 与 macOS 端（PR #20）保持一致。
        var bars = BarsFor(ctx, day);
        for (int i = 0; i < bars.Count && i < 2; i++)
            content.Children.Add(BarControl(ctx, bars[i], day, isWeekStart));

        if (bars.Count > 2)
        {
            content.Children.Add(new TextBlock
            {
                Text = "+" + (bars.Count - 2),
                FontSize = Palette.F(9),
                FontWeight = FontWeight.Medium,
                Foreground = Palette.B(Palette.Text3),
                Margin = new Thickness(Palette.F(4), 0, 0, 0),
            });
        }

        var dots = DotsFor(ctx, day);
        if (dots.Children.Count > 0)
            content.Children.Add(dots);

        var bg = isToday
            ? Palette.A(Palette.Accent, 0.06)
            : (day.Month == anchorMonth ? Palette.Card : Palette.A(Palette.GrayLight, 0.45));

        var cell = Kit.Plain(content, () => OnDayTap(ctx, day),
            bg: bg,
            hoverBg: Palette.A(Palette.Text3, 0.10),
            padX: 5, padY: 4, radius: 0);

        // 「双击空白格新建」直接在 PointerReleased 上按时间判定：
        // Avalonia 对双击的第二次只抛 DoubleTapped、不抛 Tapped；而第一次点击会重建整页，
        // 第二次按下落在新单元格上，DoubleTapped 也不一定触发。松开事件每次都到，最稳。
        cell.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;
            var now = DateTime.UtcNow;
            bool again = _lastTapDay == day && (now - _lastTapAt).TotalSeconds <= 0.4;
            _lastTapDay = day;
            _lastTapAt = now;
            if (!again)
                return;
            e.Handled = true;
            OpenNew(ctx, day);
        };

        cell.Margin = new Thickness(0, 0, Palette.F(1), Palette.F(1));
        cell.HorizontalAlignment = HorizontalAlignment.Stretch;
        cell.VerticalAlignment = VerticalAlignment.Stretch;
        cell.BorderThickness = new Thickness(isSelected ? Palette.F(1.5) : 0);
        cell.BorderBrush = isSelected ? Palette.B(Palette.Accent) : Brushes.Transparent;
        return cell;
    }

    private static StackPanel DotsFor(WorkbenchContext ctx, DateTime day)
    {
        var tasks = new List<TaskItem>();
        foreach (var t in ctx.Vm.AllTasks)
        {
            if (!TryRange(t, out var from, out var to))
                continue;
            if (from < to)
                continue;
            if (from != day)
                continue;
            tasks.Add(t);
        }

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(3),
            Height = Palette.F(6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (tasks.Count == 0)
            return row;

        var ordered = tasks.OrderBy(t => t.IsDone)
                           .ThenBy(t => t.Priority)
                           .ThenBy(t => t.Title, StringComparer.CurrentCulture)
                           .ToList();

        int n = Math.Min(4, ordered.Count);
        for (int i = 0; i < n; i++)
        {
            var dot = Dot(Palette.CategoryColor(ordered[i].Category), 6);
            ToolTip.SetTip(dot, ordered[i].Title);
            row.Children.Add(dot);
        }
        if (ordered.Count > 4)
        {
            row.Children.Add(new TextBlock
            {
                Text = "+" + (ordered.Count - 4),
                FontSize = Palette.F(8.5),
                FontWeight = FontWeight.Medium,
                Foreground = Palette.B(Palette.Text3),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        return row;
    }

    private static List<Bar> BarsFor(WorkbenchContext ctx, DateTime day)
    {
        var list = new List<Bar>();
        foreach (var t in ctx.Vm.AllTasks)
        {
            if (!TryRange(t, out var from, out var to))
                continue;
            if (from >= to)
                continue;
            if (day < from || day > to)
                continue;
            list.Add(new Bar { Task = t, From = from, To = to });
        }
        return list.OrderBy(b => b.From)
                   .ThenBy(b => b.Task.Priority)
                   .ThenBy(b => b.Task.Title, StringComparer.CurrentCulture)
                   .ToList();
    }

    private static Control BarControl(WorkbenchContext ctx, Bar b, DateTime day, bool isWeekStart)
    {
        bool showTitle = day == b.From || isWeekStart;
        var color = Palette.CategoryColor(b.Task.Category);
        var label = new TextBlock
        {
            Text = showTitle ? b.Task.Title : string.Empty,
            FontSize = Palette.F(9.5),
            FontWeight = FontWeight.Medium,
            Foreground = Brushes.White,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var bar = Kit.Plain(label, () => ctx.Edit(b.Task),
            bg: Palette.A(color, b.Task.IsDone ? 0.38 : 0.95),
            hoverBg: Palette.A(color, b.Task.IsDone ? 0.50 : 1.0),
            padX: 4, padY: 0, radius: 4,
            help: b.Task.Title + "　" + MonthDay(b.From) + " – " + MonthDay(b.To));
        bar.Height = Palette.F(14);
        bar.HorizontalAlignment = HorizontalAlignment.Stretch;
        bar.VerticalAlignment = VerticalAlignment.Center;
        return bar;
    }

    private static Control Dot(Color color, double size)
    {
        var s = Palette.F(size);
        return new Border
        {
            Width = s,
            Height = s,
            CornerRadius = new CornerRadius(s / 2),
            Background = Palette.B(color),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private static void OnDayTap(WorkbenchContext ctx, DateTime day)
    {
        ctx.SelectedDate = day;
        ctx.Refresh();
    }

    /// <summary>
    /// 选中该日并新建任务。时间戳去重，避免同一次双击走两条路径时弹出两个编辑窗；
    /// 已经开着任务编辑窗时也不重复弹（双击任务条时第二次松开也会冒泡到单元格）。
    /// </summary>
    private static void OpenNew(WorkbenchContext ctx, DateTime day)
    {
        var now = DateTime.UtcNow;
        if (_lastNewDay == day && (now - _lastNewAt).TotalSeconds <= 0.6)
            return;
        if (ctx.Owner.OwnedWindows.OfType<TaskEditorWindow>().Any(w => w.IsVisible))
            return;
        _lastNewDay = day;
        _lastNewAt = now;
        _lastTapDay = DateTime.MinValue;
        ctx.SelectedDate = day;
        ctx.Refresh();
        ctx.NewTask(day);
    }

    // ── 当天面板 ──────────────────────────────────────────────────────

    private static Control BuildDayPanel(WorkbenchContext ctx, DateTime selected)
    {
        var g = new Grid
        {
            Width = Palette.F(248),
            Margin = new Thickness(Palette.F(12), 0, 0, 0),
        };
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        g.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        var title = new TextBlock
        {
            Text = selected.Month + " 月 " + selected.Day + " 日 " + WeekdayLong[(int)selected.DayOfWeek],
            FontSize = Palette.F(13),
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.B(Palette.Text),
            Height = Palette.F(20),
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(title, 0);
        g.Children.Add(title);

        var items = ItemsFor(ctx, selected);
        var pending = items.Where(t => !t.IsDone).ToList();
        var done = items.Where(t => t.IsDone).ToList();

        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = Palette.F(10),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var subtitle = items.Count == 0
            ? "这天没有安排任务"
            : (selected == DateTime.Today ? "今天 · " : string.Empty)
              + "共 " + items.Count + " 项 · 待办 " + pending.Count + " 项";

        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = Palette.F(11),
            Foreground = Palette.B(Palette.Text3),
            TextWrapping = TextWrapping.Wrap,
        });

        if (pending.Count > 0)
            stack.Children.Add(Section(ctx, "当天任务 · " + pending.Count, pending));
        if (done.Count > 0)
            stack.Children.Add(Section(ctx, "已完成 · " + done.Count, done));
        if (items.Count == 0)
            stack.Children.Add(EmptyState());

        var scroll = new ScrollViewer
        {
            Content = new Border
            {
                Padding = new Thickness(Palette.F(12), Palette.F(12), Palette.F(12), Palette.F(8)),
                Child = stack,
            },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(Palette.F(10)),
            Background = Palette.B(Palette.Card),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(Palette.Line),
            Child = scroll,
        };
        Grid.SetRow(card, 1);
        g.Children.Add(card);

        return g;
    }

    private static Control Section(WorkbenchContext ctx, string title, List<TaskItem> items)
    {
        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = Palette.F(5),
        };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = Palette.F(10),
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.B(Palette.Text3),
        });
        foreach (var t in items)
            stack.Children.Add(ItemRow(ctx, t));
        return stack;
    }

    private static Control ItemRow(WorkbenchContext ctx, TaskItem t)
    {
        var row = new Grid { Margin = new Thickness(0, Palette.F(3), 0, Palette.F(3)) };
        row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        var check = Kit.DoneCheck(t.IsDone, () =>
        {
            ctx.Vm.ToggleDone(t);
            ctx.Refresh();
        });
        check.Margin = new Thickness(0, Palette.F(1), Palette.F(7), 0);
        Grid.SetColumn(check, 0);
        row.Children.Add(check);

        var body = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = Palette.F(3),
        };

        var title = new TextBlock
        {
            Text = t.Title,
            FontSize = Palette.F(12),
            FontWeight = FontWeight.Medium,
            Foreground = Palette.B(t.IsDone ? Palette.Text3 : Palette.Text),
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (t.IsDone)
            title.TextDecorations = TextDecorations.Strikethrough;
        body.Children.Add(title);

        var meta = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        meta.Children.Add(Dot(Palette.CategoryColor(t.Category), 6));
        meta.Children.Add(new TextBlock
        {
            Text = MetaText(t),
            FontSize = Palette.F(10),
            Foreground = Palette.B(t.IsOverdue ? Palette.Red : Palette.Text3),
            VerticalAlignment = VerticalAlignment.Center,
        });
        meta.Children.Add(Kit.PriorityLabel(t.Priority));
        body.Children.Add(meta);

        var clickable = Kit.Plain(body, () => ctx.Edit(t),
            bg: Colors.Transparent,
            hoverBg: Palette.A(Palette.Text3, 0.10),
            padX: 0, padY: 0, radius: 6, help: t.Title);
        Grid.SetColumn(clickable, 1);
        row.Children.Add(clickable);

        return row;
    }

    private static Control EmptyState()
    {
        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = Palette.F(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, Palette.F(24), 0, 0),
        };
        var icon = Ui.Icon("日历加", Palette.Text3, 18, 1.6);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(icon);
        stack.Children.Add(new TextBlock
        {
            Text = "双击空白格新建任务",
            FontSize = Palette.F(11),
            Foreground = Palette.B(Palette.Text3),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        return stack;
    }

    // ── 数据 ──────────────────────────────────────────────────────────

    private static List<TaskItem> ItemsFor(WorkbenchContext ctx, DateTime day)
    {
        var list = new List<TaskItem>();
        foreach (var t in ctx.Vm.AllTasks)
        {
            if (!TryRange(t, out var from, out var to))
                continue;
            if (day < from || day > to)
                continue;
            list.Add(t);
        }
        return list.OrderBy(t => t.IsDone)
                   .ThenBy(t => t.Priority)
                   .ThenBy(t => t.Title, StringComparer.CurrentCulture)
                   .ToList();
    }

    private static bool TryRange(TaskItem t, out DateTime from, out DateTime to)
    {
        var s = t.StartAt?.Date;
        var d = t.DueAt?.Date;
        if (t.HasDeadline && s.HasValue && d.HasValue)
        {
            from = s.Value;
            to = d.Value;
            return true;
        }
        if (s.HasValue)
        {
            from = s.Value;
            to = s.Value;
            return true;
        }
        if (d.HasValue)
        {
            from = d.Value;
            to = d.Value;
            return true;
        }
        from = default;
        to = default;
        return false;
    }

    private static string MetaText(TaskItem t)
    {
        var s = t.StartAt?.Date;
        var d = t.DueAt?.Date;
        if (s.HasValue && d.HasValue && s.Value != d.Value)
            return MonthDay(s.Value) + " – " + MonthDay(d.Value);
        if (d.HasValue)
            return "截止 " + MonthDay(d.Value);
        if (s.HasValue)
            return "开始 " + MonthDay(s.Value);
        return "待安排";
    }

    private static string MonthDay(DateTime d) => d.Month + "/" + d.Day;
}
