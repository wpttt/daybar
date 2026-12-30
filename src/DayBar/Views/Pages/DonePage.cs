using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views.Pages;

/// <summary>
/// 已完成页（对齐 macOS App/WorkbenchView.swift:175-235）：header（标题 + 计数）→
/// 已完成任务列表（最近完成在前）或空态。
/// </summary>
public static class DonePage
{
    private static double _scroll;

    public static Control Build(WorkbenchContext ctx)
    {
        var vm = ctx.Vm;
        var done = vm.Tasks
            .Where(t => t.IsDone)
            .OrderByDescending(t => t.DoneAt ?? DateTime.MinValue)
            .ToList();

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };

        // ── header ──
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
            Margin = new Thickness(Palette.F(16), Palette.F(10)),
        };
        var title = Kit.Text("已完成", 18, Palette.Title, FontWeight.Bold);
        Grid.SetColumn(title, 0);
        header.Children.Add(title);

        var count = Kit.Text($"{done.Count} 项", 11, Palette.Text3);
        count.Margin = new Thickness(Palette.F(8), 0, 0, 0);
        Grid.SetColumn(count, 1);
        header.Children.Add(count);

        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        Control body = done.Count == 0 ? Empty() : List(ctx, done);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);

        return new Border { Background = Palette.B(Palette.Bg), Child = grid };
    }

    private static Control List(WorkbenchContext ctx, System.Collections.Generic.IReadOnlyList<TaskItem> done)
    {
        var rows = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0 };
        foreach (var t in done)
        {
            rows.Children.Add(Row(ctx, t));
            rows.Children.Add(new Border
            {
                Padding = new Thickness(Palette.F(16), 0, 0, 0),
                Child = Kit.Hairline(),
            });
        }

        var scroller = new ScrollViewer
        {
            Content = rows,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        scroller.ScrollChanged += (_, _) => _scroll = scroller.Offset.Y;
        if (_scroll > 0)
        {
            var offset = _scroll;
            Dispatcher.UIThread.Post(() =>
            {
                if (offset > 0 && offset < scroller.Extent.Height)
                    scroller.Offset = new Vector(0, offset);
            }, DispatcherPriority.Background);
        }
        return scroller;
    }

    private static Control Row(WorkbenchContext ctx, TaskItem t)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto") };

        var check = Kit.DoneCheck(true, () => ctx.Vm.ToggleDone(t));
        check.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(check, 0);
        row.Children.Add(check);

        var title = Kit.Text(t.Title, 12, Palette.Text, wrap: true, maxLines: 1, strike: true);
        title.Margin = new Thickness(Palette.F(10), 0, Palette.F(10), 0);
        Grid.SetColumn(title, 1);
        row.Children.Add(title);

        var dot = Kit.CategoryDot(t.Category, 8);
        Grid.SetColumn(dot, 2);
        row.Children.Add(dot);

        var priority = Kit.PriorityLabel(t.Priority);
        priority.Margin = new Thickness(Palette.F(10), 0, 0, 0);
        Grid.SetColumn(priority, 3);
        row.Children.Add(priority);

        var time = Kit.Text(DoneText(t), 11, Palette.Text3);
        time.Margin = new Thickness(Palette.F(10), 0, 0, 0);
        Grid.SetColumn(time, 4);
        row.Children.Add(time);

        // macOS：整行可点开编辑器，无 hover 样式。
        return Kit.Plain(row, () => ctx.Edit(t), bg: Colors.Transparent, hoverBg: Colors.Transparent,
            padX: 16, padY: 8);
    }

    private static string DoneText(TaskItem t)
    {
        if (!t.DoneAt.HasValue)
            return "—";
        var d = t.DoneAt.Value;
        return $"{d.Month}月{d.Day}日 {d:HH:mm}";
    }

    private static Control Empty()
    {
        var stack = new StackPanel
        {
            Spacing = Palette.F(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        stack.Children.Add(Ui.Icon("已完成", Palette.A(Palette.Text3, 0.55), 30, 1.3));
        stack.Children.Add(Kit.Text("还没有完成的任务", 12, Palette.Text3));
        return stack;
    }
}
