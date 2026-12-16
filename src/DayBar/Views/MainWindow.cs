using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;
using DayBar.Views.Pages;

namespace DayBar.Views;

/// <summary>
/// 工作台外壳：左侧导航（6 项 + 云同步状态页脚）+ 右侧内容区。
/// 版式与 macOS 版一致：没有全局顶栏、没有品牌块、没有折叠按钮、没有徽标，每页自己画 header。
/// </summary>
public class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ContentControl _content = new();
    private readonly Grid _shell;
    private readonly WorkbenchContext _ctx;
    private string _current = "日历";
    private bool _allowClose;
    private bool _renderQueued;
    private ContentControl? _badgeHost;
    private ScrollViewer? _settingsScroll;

    /// <summary>导航项（顺序与 macOS NavSection 一致）。</summary>
    private static readonly (string Key, string Icon)[] NavItems =
    {
        ("日历", "日历"),
        ("甘特图", "甘特"),
        ("全部任务", "列表"),
        ("已完成", "已完成"),
        ("回顾与总结", "饼图"),
        ("设置", "设置"),
    };

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        _current = Normalize(Environment.GetEnvironmentVariable("DAYBAR_VIEW")) ?? "日历";
        vm.Settings.Apply();
        Title = "DayBar 桌面日历";
        Width = 1180;
        Height = 760;
        MinWidth = 980;
        MinHeight = 640;
        Background = Palette.B(Palette.Bg);
        Icon = Logo.Icon;
        RenderOptions.SetTextRenderingMode(this, TextRenderingMode.SubpixelAntialias);
        FontFamily = Ui.Font;
        Position = new PixelPoint(360, 90);

        // 关窗只隐藏，保证常驻条上的「打开工作台 / 设置」随时可用；普通窗口，不置顶。
        Topmost = false;
        Closing += (_, e) =>
        {
            if (_allowClose)
                return;
            e.Cancel = true;
            Hide();
        };

        _ctx = new WorkbenchContext(vm, this, OpenEditor, Render, name =>
        {
            _current = Normalize(name) ?? _current;
            Render();
        });

        _shell = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Content = _shell;

        Render();
        vm.Changed += () =>
        {
            // 甘特页自己处理数据刷新：重建会打断正在进行的拖拽平移。
            if (_current != "甘特图")
                QueueRender();
        };
        vm.SettingsChanged += () => { vm.Settings.Apply(); QueueRender(); };

        // 云同步状态只在页脚显示，状态变化时只重画徽标，不重建整页。
        try
        {
            if (vm.Sync is { } sync)
                sync.Events.StatusChanged += _ => Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (_badgeHost != null)
                            _badgeHost.Content = BuildSyncBadge();
                    }
                    catch (Exception ex) { Log.Err("SyncBadge", ex); }
                });
        }
        catch (Exception ex) { Log.Err("SyncBadge", ex); }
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

    public void GoTo(string name)
    {
        _current = Normalize(name) ?? _current;
        Render();
    }

    private static string? Normalize(string? name) => name switch
    {
        "日历" or "calendar" => "日历",
        "甘特" or "甘特图" or "gantt" => "甘特图",
        "全部" or "全部任务" or "all" => "全部任务",
        "已完成" or "done" => "已完成",
        "回顾" or "回顾与总结" or "review" => "回顾与总结",
        "设置" or "settings" => "设置",
        _ => null,
    };

    private void Render()
    {
        // 设置页重建前记下滚动位置，重建后恢复；否则调一个设置项就会跳回顶部。
        var settingsOffset = _current == "设置" && _settingsScroll != null ? _settingsScroll.Offset.Y : 0;
        Background = Palette.B(Palette.Bg);
        _shell.Children.Clear();
        _shell.Children.Add(BuildSidebar());
        _content.Content = BuildView(_current, settingsOffset);
        Grid.SetColumn(_content, 1);
        _shell.Children.Add(_content);
    }

    // ───────────────────────── 左侧导航 ─────────────────────────
    private Control BuildSidebar()
    {
        var nav = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Width = Palette.F(176),
            Background = Palette.B(Palette.SidebarTint),
        };

        var top = new StackPanel { Spacing = Palette.F(2), Margin = new Thickness(Palette.F(8), Palette.F(10), Palette.F(8), 0) };
        foreach (var (key, icon) in NavItems)
            top.Children.Add(NavItem(key, icon));
        Grid.SetRow(top, 0);
        nav.Children.Add(top);

        _badgeHost = new ContentControl { Content = BuildSyncBadge(), HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(_badgeHost, 1);
        nav.Children.Add(_badgeHost);

        return new Border
        {
            Child = nav,
            BorderThickness = new Thickness(0, 0, 1, 0),
            BorderBrush = Palette.B(Palette.Line),
        };
    }

    private Control NavItem(string key, string icon)
    {
        var active = _current == key;
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(9),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(Ui.Icon(icon, active ? Colors.White : Palette.Text2, 13, 1.5));
        row.Children.Add(Kit.Text(key, 13, active ? Colors.White : Palette.Text2,
            active ? FontWeight.SemiBold : null));

        // 系统 sidebar 选中态：accent 填充的圆角行 + 白字。
        return Kit.Plain(row, () =>
            {
                _current = key;
                Render();
            },
            bg: active ? Palette.Accent : Colors.Transparent,
            hoverBg: active ? Palette.Accent : Palette.A(Palette.Text3, 0.10),
            padX: 10, padY: 6, radius: 8, help: key);
    }

    /// <summary>侧栏页脚：云同步状态（图标 10pt + 文案 11pt，均为次级色）。</summary>
    private Control BuildSyncBadge()
    {
        var status = _vm.Sync?.Status ?? SyncStatus.Disabled;
        var (icon, text) = status switch
        {
            SyncStatus.Idle => ("云勾", "已同步"),
            SyncStatus.Syncing => ("同步", "同步中"),
            SyncStatus.Offline => ("云离线", "离线"),
            SyncStatus.Error => ("警告", "同步出错"),
            _ => ("云", "未登录"),
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(Ui.Icon(icon, Palette.Text3, 10, 1.4));
        row.Children.Add(Kit.Text(text, 11, Palette.Text3));
        var badge = new Border { Child = row, Padding = new Thickness(Palette.F(10), Palette.F(6)) };
        ToolTip.SetTip(badge, "云同步状态");
        return badge;
    }

    // ───────────────────────── 视图分发 ─────────────────────────
    private Control BuildView(string name, double settingsOffset) => name switch
    {
        "甘特图" => GanttPage.Build(_ctx),
        "全部任务" => TasksPage.Build(_ctx),
        "已完成" => DonePage.Build(_ctx),
        "回顾与总结" => ReviewPage.Build(_ctx),
        "设置" => BuildSettings(settingsOffset),
        _ => CalendarPage.Build(_ctx),
    };

    /// <summary>设置页是整页重建的：保存上次滚动位置，布局完成后再恢复，避免跳回顶部。</summary>
    private Control BuildSettings(double offsetY)
    {
        var view = SettingsView.Build(_ctx);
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

    // ───────────────────────── 编辑器 ─────────────────────────
    private async Task OpenEditor(TaskItem? t, DateTime? date = null)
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
