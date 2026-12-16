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

namespace DayBar.Views;

public class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ContentControl _content = new();
    private readonly Grid _shell;
    private string _current = "日历";
    private bool _collapsed;
    private int _monthOffset;
    private readonly HashSet<long> _expanded = new();
    private bool _allowClose;
    private ScrollViewer? _settingsScroll;
    private bool _renderQueued;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        _collapsed = vm.Settings.LeftNavCollapsed;
        _current = Environment.GetEnvironmentVariable("DAYBAR_VIEW") ?? "日历";
        vm.Settings.Apply();
        Title = "DayBar · 工作台";
        Width = 1200;
        Height = 780;
        MinWidth = 900;
        MinHeight = 600;
        Background = Palette.B(Palette.Bg);
        Icon = Logo.Icon;
        RenderOptions.SetTextRenderingMode(this, TextRenderingMode.SubpixelAntialias);
        FontFamily = Ui.Font;
        Position = new PixelPoint(360, 90);

        // 关窗只隐藏，保证常驻条上的「打开工作台 / 设置」随时可用
        // 普通窗口，不置顶（置顶会一直压住别的程序，很烦）
        Topmost = false;
        Closing += (_, e) =>
        {
            if (_allowClose)
                return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => { };

        _shell = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Content = _shell;

        Render();
        vm.Changed += () =>
        {
            if (_current != "甘特")
                QueueRender();
        };
        vm.SettingsChanged += () => { vm.Settings.Apply(); QueueRender(); };
    }

    private void QueueRender()
    {
        if (_renderQueued)
            return;
        _renderQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _renderQueued = false;
            Render();
        });
    }

    /// <summary>真正退出（托盘退出走这里）。</summary>
    public void RequestQuit()
    {
        _allowClose = true;
        Close();
    }

    public void GoTo(string name) { _current = name; Render(); }

    private void Render()
    {
        // 设置页重建前记下滚动位置，重建后恢复；否则调一个设置项就会跳回顶部。
        var settingsOffset = _current == "设置" && _settingsScroll != null ? _settingsScroll.Offset.Y : 0;
        Background = Palette.B(Palette.Bg);
        _shell.Children.Clear();
        _shell.Children.Add(BuildNav());
        _content.Content = BuildView(_current, settingsOffset);
        Grid.SetColumn(_content, 1);
        _shell.Children.Add(_content);
    }

    // ───────────────────────── 左侧导航 ─────────────────────────
    private Control BuildNav()
    {
        var nav = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Width = _collapsed ? 58 : 214,
            Background = Palette.B(Palette.Card),
            MinHeight = 200,
        };
        var top = new StackPanel { Spacing = 3, Margin = new Thickness(_collapsed ? 6 : 14, 16, _collapsed ? 6 : 14, 0) };

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = _collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        };
        brand.Children.Add(Logo.Rounded(26));
        if (!_collapsed)
            brand.Children.Add(Ui.Txt("DayBar", 17, Palette.Text, FontWeight.Bold));
        top.Children.Add(brand);

        top.Children.Add(NavItem("日历", "▣"));
        top.Children.Add(NavItem("甘特", "▭"));
        top.Children.Add(NavItem("回顾", "◕"));
        top.Children.Add(NavItem("全部", "☰"));
        Grid.SetRow(top, 0);
        nav.Children.Add(top);

        var bottom = new StackPanel { Spacing = 3, Margin = new Thickness(_collapsed ? 6 : 14, 0, _collapsed ? 6 : 14, 12) };
        bottom.Children.Add(NavItem("设置", "⚙"));

        var fold = new Button
        {
            Content = BuildFoldContent(),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(Palette.F(8)),
            Padding = new Thickness(_collapsed ? 2 : 12, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = _collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(fold, _collapsed ? "展开侧栏" : "收起侧栏");
        fold.PointerEntered += (_, _) => fold.Background = Palette.BA(Palette.Accent, 0.10);
        fold.PointerExited += (_, _) => fold.Background = Brushes.Transparent;
        fold.Click += (_, _) =>
        {
            _collapsed = !_collapsed;
            _vm.Settings.LeftNavCollapsed = _collapsed;
            _vm.SaveSettings();
        };
        bottom.Children.Add(fold);
        Grid.SetRow(bottom, 1);
        nav.Children.Add(bottom);
        return nav;
    }

    private Control BuildFoldContent()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Ui.Icon(_collapsed ? "展开" : "收起", Palette.Text3, 15, 1.5));
        if (!_collapsed)
            row.Children.Add(Ui.Txt("收起侧栏", 12, Palette.Text3));
        return row;
    }

    private Control NavItem(string name, string glyph)
    {
        var active = _current == name;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.Icon(name, active ? Palette.Accent : Palette.Text3, 15);


        row.Children.Add(icon);
        if (!_collapsed)
            row.Children.Add(Ui.Txt(name, 13, active ? Palette.Accent : Palette.Text2, active ? (FontWeight?)FontWeight.SemiBold : null));

        var b = new Button
        {
            Content = row,
            Background = active ? Palette.B(Palette.AccentLight) : Brushes.Transparent,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(_collapsed ? 1 : 12, 9),
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = _collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        };
        ToolTip.SetTip(b, name);
        b.PointerEntered += (_, _) => { if (!active) b.Background = Palette.BA(Palette.Accent, 0.08); };
        b.PointerExited += (_, _) => { if (!active) b.Background = Brushes.Transparent; };
        b.Click += (_, _) => { _current = name; Render(); };
        return b;
    }

    // ───────────────────────── 视图分发 ─────────────────────────
    private Control BuildView(string name, double settingsOffset) => name switch
    {
        "甘特" => GanttView(),
        "回顾" => ReviewView(),
        "全部" => AllView(),
        "设置" => BuildSettings(settingsOffset),
        _ => CalendarView(),
    };

    /// <summary>设置页是整页重建的：保存上次滚动位置，布局完成后再恢复，避免跳回顶部。</summary>
    private Control BuildSettings(double offsetY)
    {
        var view = SettingsView.Build(_vm);
        if (view is not ScrollViewer sv)
            return view;
        _settingsScroll = sv;
        if (offsetY <= 0.5)
            return sv;

        var restored = false;
        void Restore()
        {
            if (restored)
                return;
            var max = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
            if (max <= 0.5)
                return;   // 布局还没算完，等下一次 LayoutUpdated
            restored = true;
            sv.Offset = new Vector(0, Math.Min(offsetY, max));
        }
        sv.LayoutUpdated += (_, _) => Restore();
        Dispatcher.UIThread.Post(Restore, DispatcherPriority.Background);
        return sv;
    }

    private Control Head(string title, string sub, params Control[] right)
    {
        var cols = "Auto";
        foreach (var _ in right)
            cols += ",Auto";
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(cols) };
        var sp = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Txt(title, 21, Palette.Text, FontWeight.Bold));
        if (!string.IsNullOrEmpty(sub))
            sp.Children.Add(Ui.Txt(sub, 11.5, Palette.Text3));
        g.Children.Add(sp);
        for (int i = 0; i < right.Length; i++)
        {
            Grid.SetColumn(right[i], i + 1);
            right[i].Margin = new Thickness(8, 0, 0, 0);
            g.Children.Add(right[i]);
        }
        return g;
    }

    // ───────────────────────── 日历 ─────────────────────────
    private Control CalendarView()
    {
        var today = DateTime.Today;
        var anchor = today.AddMonths(_monthOffset);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            Margin = new Thickness(24, 18, 24, 20),
        };

        var prev = Ui.Btn("‹", () => { _monthOffset--; Render(); }, false, 15);
        var next = Ui.Btn("›", () => { _monthOffset++; Render(); }, false, 15);
        ToolTip.SetTip(prev, "上个月");
        ToolTip.SetTip(next, "下个月");
        var todayBtn = Ui.Btn("今天", () => { _monthOffset = 0; Render(); }, false, 12.5);
        var add = Ui.AsyncBtn("+ 新建任务", () => OpenEditor(null), true, 12);
        root.Children.Add(Head($"{anchor:yyyy 年 M 月}", $"共 {_vm.Pending.Count()} 项待办 · 逾期 {_vm.Overdue.Count()} 项", add, todayBtn, prev, next));

        // 星期行，紧贴网格
        var wd = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*"), Height = Palette.F(26), Margin = new Thickness(0, 6, 0, 2) };
        string[] names = { "日", "一", "二", "三", "四", "五", "六" };
        for (int c = 0; c < 7; c++)
        {
            var h = Ui.Txt(names[c], 12, Palette.Text3);
            h.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(h, c);
            wd.Children.Add(h);
        }
        Grid.SetRow(wd, 1);
        root.Children.Add(wd);

        var cal = new MonthCalendar(_vm, anchor) { Margin = new Thickness(0, 2, 0, 0) };
        cal.DayActivated += async d => await Ui.Guard(() => OpenEditor(null, d), "新建任务", this);
        cal.TaskActivated += async t => await Ui.Guard(() => OpenEditor(t), "编辑任务", this);
        Grid.SetRow(cal, 2);
        root.Children.Add(cal);
        return root;
    }

    // ───────────────────────── 甘特 ─────────────────────────
    private Control GanttView()
    {
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(24, 18, 24, 20),
        };
        var add = Ui.AsyncBtn("+ 新建任务", () => OpenEditor(null), true, 12);
        root.Children.Add(Head("甘特图 · 时间轴", "横轴为日期，色块为任务区间；左右拖动或滚轮可平移时间轴，悬停看详情、双击编辑。", add));

        var gantt = new GanttChart(_vm);
        gantt.TaskActivated += async t => await Ui.Guard(() => OpenEditor(t), "编辑任务", this);
        var box = Ui.Card(gantt, 10, 10);
        box.Margin = new Thickness(0, 12, 0, 0);
        box.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetRow(box, 1);
        root.Children.Add(box);
        return root;
    }

    // ───────────────────────── 回顾 ─────────────────────────
    private Control ReviewView()
    {
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            Margin = new Thickness(24, 18, 24, 20),

        };
        root.Children.Add(Head("回顾与总结", "完成、逾期、待办一目了然，下方是最近 7 天的完成量。", Array.Empty<Control>()));

        int total = _vm.Tasks.Count;
        int done = _vm.Done.Count();
        var kpi = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*,12,*"), Margin = new Thickness(0, 14, 0, 0) };
        var c1 = KpiCard("完成", $"{done}", "任务已完成", Palette.GreenLight, Palette.Green);
        var c2 = KpiCard("逾期", $"{_vm.Overdue.Count()}", "需要今天补上", Palette.RedLight, Palette.Red);
        var c3 = KpiCard("待办", $"{_vm.Pending.Count()}", $"共 {total} 项", Palette.AccentLight, Palette.Accent);
        Grid.SetColumn(c1, 0);
        Grid.SetColumn(c2, 2);
        Grid.SetColumn(c3, 4);
        kpi.Children.Add(c1);
        kpi.Children.Add(c2);
        kpi.Children.Add(c3);
        Grid.SetRow(kpi, 1);
        root.Children.Add(kpi);

        var chartHost = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 16, 0, 0) };
        chartHost.Children.Add(Ui.Txt("最近 7 天每日完成量", 12.5, Palette.Text2, FontWeight.SemiBold));
        var chart = new BarChart(_vm) { Margin = new Thickness(0, 10, 0, 0) };
        Grid.SetRow(chart, 1);
        chartHost.Children.Add(chart);
        Grid.SetRow(chartHost, 2);
        root.Children.Add(chartHost);
        return root;
    }

    private Control KpiCard(string label, string value, string sub, Color bg, Color fg)
    {
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(Ui.Txt(label, 11.5, fg, FontWeight.SemiBold));
        sp.Children.Add(Ui.Txt(value, 30, fg, FontWeight.Bold));
        sp.Children.Add(Ui.Txt(sub, 10.5, Palette.Text3));
        var b = new Border
        {
            Background = Palette.B(bg),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 14),
            MinHeight = Palette.F(96),
            // 很淡的一圈阴影，让「完成」这类浅色块从背景上“浮”出来
            BoxShadow = BoxShadows.Parse(Palette.IsDark
                ? "0 2 10 0 #40000000"
                : "0 2 10 0 #14000000"),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(Palette.A(Palette.Text3, 0.34)),
        };
        b.Child = sp;
        return b;
    }

    // ───────────────────────── 全部 ─────────────────────────
    private Control AllView()
    {
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            Margin = new Thickness(24, 18, 24, 20),
        };
        var add = Ui.AsyncBtn("+ 新建任务", () => OpenEditor(null), true, 12);
        root.Children.Add(Head("全部任务", "点击任意任务可编辑；左侧勾选直接完成。", add));

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var c in new[] { "全部", "工作", "学习", "生活", "个人" })
            chips.Children.Add(Chip(c, _vm.FilterCategory == c, () => { _vm.FilterCategory = c; Render(); }));
        var doneChip = Chip(_vm.ShowDone ? "隐藏已完成" : "显示已完成", _vm.ShowDone, () => { _vm.ShowDone = !_vm.ShowDone; Render(); });
        chips.Children.Add(doneChip);
        Grid.SetRow(chips, 1);
        root.Children.Add(chips);

        var list = new StackPanel { Spacing = 6, Margin = new Thickness(0, 10, 14, 0) };
        var items = _vm.Filtered.ToList();
        if (items.Count == 0)
            list.Children.Add(Ui.Txt("这里还没有任务，点右上角新建一个。", 12, Palette.Text3));
        foreach (var t in items)
            list.Children.Add(TaskBlock(t));

        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);
        return root;
    }

    private Control Chip(string text, bool active, Action click)
    {
        var b = new Button
        {
            Content = Ui.Txt(text, 11.5, active ? Palette.Accent : Palette.Text2),
            Background = Palette.B(active ? Palette.AccentLight : Palette.Card),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 5),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(active ? Palette.Accent : Palette.Line),
        };
        b.Click += (_, _) => click();
        return b;
    }

    private Control TaskBlock(TaskItem t)
    {
        var sp = new StackPanel { Spacing = 2 };
        sp.Children.Add(TaskRow(t));
        if (t.Subtasks.Count > 0 && _expanded.Contains(t.Id))
        {
            var subs = new StackPanel { Spacing = 3, Margin = new Thickness(62, 2, 14, 8) };
            foreach (var s in t.Subtasks)
                subs.Children.Add(SubRow(t, s));
            sp.Children.Add(subs);
        }
        return sp;
    }

    private Control SubRow(TaskItem t, Subtask s)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var cb = Ui.Check(s.IsDone, _ => _vm.ToggleSubtask(t, s), 12);
        g.Children.Add(cb);
        var txt = Ui.Txt(s.Title, 11.5, s.IsDone ? Palette.Text3 : Palette.Text2);
        txt.Margin = new Thickness(8, 0, 0, 0);
        if (s.IsDone)
            txt.TextDecorations = TextDecorations.Strikethrough;
        Grid.SetColumn(txt, 1);
        g.Children.Add(txt);
        return g;
    }

    private Control TaskRow(TaskItem t)
    {
        var row = new Border
        {
            Background = Palette.B(Palette.Card),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(Palette.Line),
            MinHeight = Palette.F(44),
        };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto") };

        var cb = Ui.Check(t.IsDone, _ => _vm.ToggleDone(t), 14);
        g.Children.Add(cb);
        cb.Margin = new Thickness(2, 0, 4, 0);

        // 子任务折叠开关：只有存在子任务时才显示
        if (t.Subtasks.Count > 0)
        {
            var open = _expanded.Contains(t.Id);
            var exp = new Button
            {
                Content = Ui.Txt((open ? "▼ " : "▶ ") + t.Subtasks.Count, 9, Palette.Text2),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 0),
                CornerRadius = new CornerRadius(4),
                Cursor = new Cursor(StandardCursorType.Hand),
                Height = Palette.F(20),
                VerticalAlignment = VerticalAlignment.Center,
            };
            exp.Margin = new Thickness(8, 0, 0, 0);
            ToolTip.SetTip(exp, open ? "收起子任务" : $"展开 {t.Subtasks.Count} 个子任务");
            exp.Tag = "expander";
            exp.Click += (_, _) =>
            {
                if (!_expanded.Add(t.Id))
                    _expanded.Remove(t.Id);
                Render();
            };
            Grid.SetColumn(exp, 2);
            g.Children.Add(exp);
        }

        var title = new TextBlock
        {
            Text = t.Title,
            FontSize = Palette.F(12.5),
            FontFamily = Ui.Font,
            Foreground = Palette.B(t.IsDone ? Palette.Text3 : Palette.Text),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(10, 0, 8, 0),
        };
        Grid.SetColumn(title, 1);
        g.Children.Add(title);

        var cat = Ui.Pill(t.Category, Palette.CategoryColor(t.Category), Palette.CategoryLight(t.Category), 11.5);
        cat.VerticalAlignment = VerticalAlignment.Center;
        cat.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(cat, 3);
        g.Children.Add(cat);

        var pri = Ui.Pill(Palette.PriorityLabel(t.Priority) + "优先", Palette.PriorityColor(t.Priority), Palette.GrayLight, 11.5);
        pri.VerticalAlignment = VerticalAlignment.Center;
        pri.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(pri, 4);
        g.Children.Add(pri);

        var date = Ui.Txt(t.DateText, 10.5, t.IsOverdue ? Palette.Red : Palette.Text3);
        date.VerticalAlignment = VerticalAlignment.Center;
        date.MinWidth = Palette.F(96);
        date.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(date, 5);
        g.Children.Add(date);

        var chev = Ui.Txt("›", 14, Palette.Text3);
        chev.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chev, 6);
        g.Children.Add(chev);

        row.Child = g;
        row.PointerEntered += (_, _) =>
        {
            row.Background = Palette.BA(Palette.Accent, 0.07);
            chev.Foreground = Palette.B(Palette.Accent);
        };
        row.PointerExited += (_, _) =>
        {
            row.Background = Palette.B(Palette.Card);
            chev.Foreground = Palette.B(Palette.Text3);
        };
        // 点行任意位置（勾选框除外）都能打开编辑窗；勾选只切换完成状态
        var pressedOnRow = false;
        row.PointerPressed += (_, e) =>
        {
            pressedOnRow = e.GetCurrentPoint(row).Properties.IsLeftButtonPressed
                           && !Ui.IsInsideCheck(e.Source)
                           && !Ui.IsInsideTag(e.Source, "expander");
        };
        row.PointerReleased += (_, e) =>
        {
            var ok = pressedOnRow;
            pressedOnRow = false;
            if (!ok)
                return;
            if (Ui.RecentTap(120))
                return; // 勾选框等子控件已经处理过这次点击
            e.Handled = true;
            _ = Ui.Guard(() => OpenEditor(t), "编辑任务", this);
        };
        foreach (var c in new[] { title, date, chev })
            c.Tapped += async (_, e) =>
            {
                e.Handled = true;
                Ui.MarkTap(row);
                await Ui.Guard(() => OpenEditor(t), "编辑任务", this);
            };
        row.Cursor = new Cursor(StandardCursorType.Arrow);
        return row;
    }

    private async System.Threading.Tasks.Task OpenEditor(TaskItem? t, DateTime? date = null)
    {
        var w = new TaskEditorWindow(_vm, t, date) { Icon = Icon };
        await w.ShowDialog<bool>(this);
        Render();
    }

    /// <summary>
    /// 外部入口（提醒卡「点标题打开任务」）：先唤起工作台，再打开任务编辑窗。
    /// 编辑窗以本窗口为 owner，所以窗口必须先可见。
    /// </summary>
    public void OpenTaskFromOutside(TaskItem t)
    {
        try
        {
            if (!IsVisible)
                Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            _ = Ui.Guard(() => OpenEditor(t), "编辑任务", this);
        }
        catch (Exception ex) { Log.Err("OpenTaskFromOutside", ex); }
    }
}

