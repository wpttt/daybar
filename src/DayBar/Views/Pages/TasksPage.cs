using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views.Pages;

/// <summary>
/// 全部任务页（对齐 macOS App/AllTasksView.swift）：工具条（分类筛选 + 显示已完成 + 共 N 项）→
/// 1px 分隔线 → 扁平任务列表或空态。无吸顶表头、无分组、无行内编辑。
/// </summary>
public static class TasksPage
{
    private static readonly string[] Categories = { "全部", "工作", "学习", "生活", "个人" };

    /// <summary>跨「整页重建」保留滚动位置（外壳重建页面时会丢）。</summary>
    private static double _scroll;

    public static Control Build(WorkbenchContext ctx)
    {
        var vm = ctx.Vm;

        var projects = vm.Tasks
            .Select(t => t.Project)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var list = vm.Tasks
            .Where(t => vm.FilterCategory == "全部" || t.Category == vm.FilterCategory)
            .Where(t => vm.FilterProject == "全部"
                || string.Equals(t.Project?.Trim(), vm.FilterProject, StringComparison.Ordinal))
            .Where(t => vm.ShowDone || !t.IsDone)
            .OrderBy(t => t.IsDone)
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.HasDeadline ? 0 : 1)
            .ThenBy(t => t.DueAt ?? DateTime.MaxValue)
            .ThenBy(t => t.Id)
            .ToList();

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };

        // ── 工具条 ──
        var bar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            Margin = new Thickness(Palette.F(12), Palette.F(8)),
        };
        var chips = new List<Control>();
        foreach (var name in Categories)
        {
            var category = name;
            chips.Add(Kit.Chip(category == "全部" ? "全部分类" : category, vm.FilterCategory == category,
                () =>
                {
                    vm.FilterCategory = category;
                    vm.FilterProject = "全部"; // 分类与项目二选一
                    ctx.Refresh();
                },
                dot: category == "全部" ? null : Palette.CategoryColor(category),
                help: category == "全部" ? "显示全部分类" : $"只看「{category}」分类"));
        }
        var chipBar = Kit.ChipBar(chips);
        Grid.SetColumn(chipBar, 0);
        bar.Children.Add(chipBar);

        var toggle = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        toggle.Children.Add(Kit.Text("显示已完成", 11, Palette.Text2));
        toggle.Children.Add(Kit.Switch(vm.ShowDone, on => { vm.ShowDone = on; ctx.Refresh(); }));
        Grid.SetColumn(toggle, 2);
        bar.Children.Add(toggle);

        var count = Kit.Text($"共 {list.Count} 项", 11, Palette.Text3);
        Grid.SetColumn(count, 3);
        bar.Children.Add(count);

        Grid.SetRow(bar, 0);
        grid.Children.Add(bar);

        // ── 项目筛选：与分类二选一，只在有项目标签时出现 ──
        if (projects.Count > 0)
        {
            var projectChips = new List<Control>
            {
                Kit.Chip("全部项目", vm.FilterProject == "全部",
                    () => { vm.FilterProject = "全部"; ctx.Refresh(); }, help: "显示全部项目"),
            };
            foreach (var name in projects)
            {
                var project = name;
                projectChips.Add(Kit.Chip(project, vm.FilterProject == project,
                    () =>
                    {
                        vm.FilterProject = project;
                        vm.FilterCategory = "全部"; // 与分类二选一
                        ctx.Refresh();
                    },
                    help: $"只看「{project}」项目"));
            }
            var projectScroller = new ScrollViewer
            {
                Content = Kit.ChipBar(projectChips),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(Palette.F(12), 0, Palette.F(12), Palette.F(8)),
            };
            Grid.SetRow(projectScroller, 1);
            grid.Children.Add(projectScroller);
        }

        var line = Kit.Hairline();
        Grid.SetRow(line, 2);
        grid.Children.Add(line);

        Control body = list.Count == 0 ? Empty(vm) : List(ctx, list);
        Grid.SetRow(body, 3);
        grid.Children.Add(body);

        return new Border { Background = Palette.B(Palette.Bg), Child = grid };
    }

    // ── 列表 ────────────────────────────────────────────────────────────

    private static Control List(WorkbenchContext ctx, IReadOnlyList<TaskItem> list)
    {
        var rows = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0 };
        foreach (var t in list)
        {
            rows.Children.Add(Row(ctx, t));
            rows.Children.Add(new Border
            {
                Padding = new Thickness(Palette.F(12), 0, 0, 0),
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

    private static Border Row(WorkbenchContext ctx, TaskItem t)
    {
        var box = new Border
        {
            Padding = new Thickness(Palette.F(10), Palette.F(7)),
            Background = Palette.B(Colors.Transparent),
        };
        void Fill() => box.Child = RowContent(ctx, t, Fill);
        Fill();

        // 只有全部任务行有 hover 背景（macOS AllTasksView.swift:220-221）。
        box.PointerEntered += (_, _) => box.Background = Palette.B(Palette.Hover);
        box.PointerExited += (_, _) => box.Background = Palette.B(Colors.Transparent);
        return box;
    }

    private static Control RowContent(WorkbenchContext ctx, TaskItem t, Action rebuild)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical, Spacing = Palette.F(6) };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };

        var check = Kit.DoneCheck(t.IsDone, () => ctx.Vm.ToggleDone(t));
        check.Margin = new Thickness(0, Palette.F(1), 0, 0);
        Grid.SetColumn(check, 0);
        top.Children.Add(check);

        var expand = ExpandButton(ctx, t, rebuild);
        Grid.SetColumn(expand, 1);
        top.Children.Add(expand);

        var main = MainContent(ctx, t);
        Grid.SetColumn(main, 2);
        top.Children.Add(main);

        stack.Children.Add(top);

        if (ctx.Expanded.Contains(t.Id) && t.Subtasks.Count > 0)
            stack.Children.Add(SubtaskList(ctx, t));

        return stack;
    }

    private static Control ExpandButton(WorkbenchContext ctx, TaskItem t, Action rebuild)
    {
        // 无子任务时用 18×14 透明占位，保证标题列对齐。
        var box = new Border
        {
            Width = Palette.F(18),
            Height = Palette.F(14),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, Palette.F(1), 0, 0),
        };
        if (t.Subtasks.Count == 0)
            return box;

        var expanded = ctx.Expanded.Contains(t.Id);
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(2),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        row.Children.Add(Ui.Icon(expanded ? "下" : "右", Palette.Text3, 8, 2.2));
        row.Children.Add(Kit.Text(t.Subtasks.Count.ToString(), 10, Palette.Text3));
        box.Child = row;
        box.Cursor = new Cursor(StandardCursorType.Hand);
        Kit.Tip(box, expanded ? "收起子任务" : "展开子任务");
        box.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(box, e);
            if (expanded)
                ctx.Expanded.Remove(t.Id);
            else
                ctx.Expanded.Add(t.Id);
            rebuild();
        };
        return box;
    }

    private static Control MainContent(WorkbenchContext ctx, TaskItem t)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical, Spacing = Palette.F(3) };

        stack.Children.Add(Kit.Text(t.Title, 12, t.IsDone ? Palette.Text3 : Palette.Text,
            t.IsDone ? FontWeight.Normal : FontWeight.Medium, wrap: true, maxLines: 2, strike: t.IsDone));

        // 分类 / 优先级 / 项目 / 时间 / 子任务进度合并成同一行（原来是「标签行 + 元信息行」两行）。
        stack.Children.Add(MetaRow(t));

        // 整块点击打开编辑器；无选中态，只有 hover（由行提供）。
        return Kit.Plain(stack, () => ctx.Edit(t), bg: Colors.Transparent, hoverBg: Colors.Transparent);
    }

    private static Control MetaRow(TaskItem t)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(10),
            VerticalAlignment = VerticalAlignment.Center,
        };

        row.Children.Add(Kit.CategoryDot(t.Category, 7));
        row.Children.Add(Kit.PriorityLabel(t.Priority));

        if (!string.IsNullOrWhiteSpace(t.Project))
            row.Children.Add(IconText("文件夹", t.Project!, Palette.Text3));

        var overdue = t.IsOverdue;
        var color = t.IsDone ? Palette.Text3 : overdue ? Palette.Red : Palette.Text3;
        row.Children.Add(IconText(overdue ? "逾期" : "时钟", DeadlineText(t), color));

        if (t.Subtasks.Count > 0)
            row.Children.Add(Kit.Progress(t.Subtasks.Count(s => s.IsDone) / (double)t.Subtasks.Count));

        return row;
    }

    private static Control IconText(string icon, string text, Color color)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(Ui.Icon(icon, color, 9, 1.6));
        row.Children.Add(Kit.Text(text, 10, color, maxLines: 1));
        return row;
    }

    private static string DeadlineText(TaskItem t)
    {
        if (!t.HasDeadline || !t.DueAt.HasValue)
            return "无期限";

        var d = t.DueAt.Value;
        var today = DateTime.Today;
        var time = d.ToString("HH:mm");
        if (d.Date == today)
            return $"今天 {time}";
        if (d.Date == today.AddDays(1))
            return $"明天 {time}";
        if (d.Date == today.AddDays(-1))
            return $"昨天 {time}";
        if (d.Year == today.Year)
            return $"{d.Month}月{d.Day}日 {time}";
        return $"{d.Year}年{d.Month}月{d.Day}日 {time}";
    }

    private static Control SubtaskList(WorkbenchContext ctx, TaskItem t)
    {
        var list = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = Palette.F(3),
            Margin = new Thickness(Palette.F(34), Palette.F(2), 0, 0),
        };
        foreach (var s in t.Subtasks)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = Palette.F(6),
                VerticalAlignment = VerticalAlignment.Top,
            };
            row.Children.Add(Kit.DoneCheck(s.IsDone, () => ctx.Vm.ToggleSubtask(t, s)));
            row.Children.Add(Kit.Text(s.Title, 11, s.IsDone ? Palette.Text3 : Palette.Text2,
                wrap: true, maxLines: 1, strike: s.IsDone));
            list.Children.Add(row);
        }
        return list;
    }

    // ── 空态 ────────────────────────────────────────────────────────────

    private static Control Empty(MainViewModel vm)
    {
        string text;
        if (vm.Tasks.Count == 0)
            text = "还没有任务，先添加一条吧";
        else if (!vm.ShowDone && vm.Tasks.Any(t => t.IsDone))
            text = "没有待办任务，休息一下";
        else if (vm.FilterCategory != "全部")
            text = $"「{vm.FilterCategory}」分类下没有任务";
        else
            text = "没有符合条件的任务";

        return new Border
        {
            Padding = new Thickness(Palette.F(24)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = Kit.EmptyState("托盘", text, 24, 12, 8),
        };
    }
}
