using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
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
/// 工作台外壳：左侧导航（6 项 + 页脚）+ 右侧内容区，没有顶栏。
/// 页脚：展开时左边是云同步状态、右边靠右对齐是折叠开关；收起后侧栏变窄只留图标，页脚只留展开按钮。
/// 侧栏右缘可拖拽调宽（168–220，存 leftNavWidth，设备级设置，不参与云同步）。
/// 没有品牌块、没有徽标，每页自己画 header。
/// </summary>
public class MainWindow : Window
{
    /// <summary>收起后的窄栏宽度：只容图标，不放文字。</summary>
    private const double NavCollapsedWidth = 52;

    private readonly MainViewModel _vm;
    private readonly ContentControl _content = new();
    private readonly Grid _shell;
    private readonly WorkbenchContext _ctx;
    private string _current = "日历";
    private string? _renderedView;
    private readonly Transitions _pageTransitions = new()
    {
        new DoubleTransition
        {
            Property = Visual.OpacityProperty,
            Duration = TimeSpan.FromMilliseconds(160),
            Easing = new CubicEaseOut(),
        },
    };
    private bool _allowClose;
    private bool _renderQueued;
    private bool _contentStarted;
    private ContentControl? _badgeHost;
    private ScrollViewer? _settingsScroll;
    private bool _resizing;

    /// <summary>导航项（顺序与 macOS NavSection 一致）。</summary>
    private static readonly (string Key, string Icon)[] NavItems =
    {
        ("概览", "概览"),
        ("日历", "日历"),
        ("甘特图", "甘特"),
        ("全部任务", "列表"),
        ("已完成", "已完成"),
        ("设置", "设置"),
    };

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        _current = Normalize(Environment.GetEnvironmentVariable("DAYBAR_VIEW")) ?? "概览";
        vm.Settings.Apply();
        Title = "DayBar 桌面日历";
        Width = 1180;
        Height = 760;
        MinWidth = 980;
        MinHeight = 640;
        Background = Palette.B(Palette.Bg);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.SubpixelAntialias);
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

        // 启动时只挂一个空壳，首屏内容等窗口显示后再建（见 RenderNow / App）。
        // 这样 SidebarWindow、托盘和 Logo 图标解码都不会挡在主窗口出现之前。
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

    /// <summary>窗口显示后由 App 调用：补上图标并构建首屏内容。</summary>
    public void RenderNow()
    {
        _contentStarted = true;
        Icon = Logo.Icon;
        Render();
    }

    private void QueueRender()
    {
        if (!_contentStarted || _renderQueued)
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
        if (_contentStarted)
            Render();
    }

    private static string? Normalize(string? name) => name switch
    {
        "日历" or "calendar" => "日历",
        "甘特" or "甘特图" or "gantt" => "甘特图",
        "全部" or "全部任务" or "all" => "全部任务",
        "已完成" or "done" => "已完成",
        "概览" or "overview" => "概览",
        "回顾" or "回顾与总结" or "review" => "概览",
        "设置" or "settings" => "设置",
        _ => null,
    };

    private void Render()
    {
        // 只有切换页面（含首屏出现）才淡入；同页刷新/设置变更不闪。
        var viewChanged = _renderedView != _current;
        _renderedView = _current;
        // 设置页重建前记下滚动位置，重建后恢复；否则调一个设置项就会跳回顶部。
        var settingsOffset = _current == "设置" && _settingsScroll != null ? _settingsScroll.Offset.Y : 0;
        Background = Palette.B(Palette.Bg);
        _shell.Children.Clear();
        _badgeHost = null; // 侧栏收起时页脚只剩展开按钮，别让状态变化写进已摘除的控件

        // _shell 常驻复用：每次先清空再挂侧栏和 _content。
        // 若每轮新建一个 Grid，_content 仍挂在上一轮的 Grid 上，重新 Add 会抛
        // 「already has a visual parent」，点一次侧栏开关就会把界面线程带崩。
        _shell.Children.Add(BuildSidebar());
        _content.Content = BuildView(_current, settingsOffset);
        Grid.SetColumn(_content, 1);
        _shell.Children.Add(_content);
        if (viewChanged)
            FadeInContent();
        else
            _content.Opacity = 1;
    }

    /// <summary>页面/首屏内容 160ms 淡入；先摘掉过渡再置 0，下一帧挂回过渡置 1，避免同一帧内不产生动画。</summary>
    private void FadeInContent()
    {
        _content.Transitions = null;
        _content.Opacity = 0;
        Dispatcher.UIThread.Post(() =>
        {
            _content.Transitions = _pageTransitions;
            _content.Opacity = 1;
        }, DispatcherPriority.Render);
    }

    // ───────────────────────── 左侧导航 ─────────────────────────
    private Control BuildSidebar()
    {
        var collapsed = _vm.Settings.LeftNavCollapsed;
        var width = collapsed
            ? NavCollapsedWidth
            : Math.Clamp(_vm.Settings.LeftNavWidth, AppSettings.LeftNavWidthMin, AppSettings.LeftNavWidthMax);

        var nav = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Width = Palette.F(width),
            Background = Palette.B(Palette.SidebarTint),
        };

        var top = new StackPanel { Spacing = Palette.F(2), Margin = new Thickness(Palette.F(8), Palette.F(10), Palette.F(8), 0) };
        foreach (var (key, icon) in NavItems)
            top.Children.Add(NavItem(key, icon, collapsed));
        Grid.SetRow(top, 0);
        nav.Children.Add(top);

        // 页脚：展开时左边云同步状态、右边靠右对齐折叠开关；收起后只留展开按钮（窄栏里居中）。
        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(Palette.F(4), 0, Palette.F(4), Palette.F(4)),
        };
        if (!collapsed)
        {
            _badgeHost = new ContentControl
            {
                Content = BuildSyncBadge(),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(_badgeHost, 0);
            footer.Children.Add(_badgeHost);
        }

        // 图标画的是「当前状态」：展开时是粗竖条（侧栏宽），收起后是细竖条（侧栏窄）；悬停提示仍是动作。
        var toggle = Kit.IconButton(collapsed ? "侧栏收起" : "侧栏展开", ToggleNav, 15,
            collapsed ? "展开侧边栏" : "收起侧边栏", Palette.Text2);
        // 收起后要在窄栏里居中，必须放进第 0 列（*）：第 1 列是 Auto，宽度正好等于按钮本身，居中设置不起作用，
        // 按钮只会贴着右边（看起来偏右）。展开时仍放第 1 列，保持「云同步状态在左、折叠开关靠右」。
        Grid.SetColumn(toggle, collapsed ? 0 : 1);
        if (collapsed)
            toggle.HorizontalAlignment = HorizontalAlignment.Center;
        footer.Children.Add(toggle);
        Grid.SetRow(footer, 1);
        nav.Children.Add(footer);

        // 拖拽条叠在侧栏右缘内侧，不额外占宽度；收起时不显示（窄栏宽度固定）。
        var host = new Grid();
        host.Children.Add(nav);
        if (!collapsed)
            host.Children.Add(BuildGrip(nav));

        return new Border
        {
            Child = host,
            BorderThickness = new Thickness(0, 0, 1, 0),
            BorderBrush = Palette.B(Palette.Line),
        };
    }

    /// <summary>侧栏右缘拖拽条：按住左右拖动改宽度（168–220），拖动中只改内存值，松手才落盘。</summary>
    private Control BuildGrip(Grid nav)
    {
        var idle = Palette.B(Colors.Transparent);
        var hot = Palette.B(Palette.A(Palette.Accent, 0.35));
        var grip = new Border
        {
            Width = Palette.F(6),
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = idle,
            Cursor = new Cursor(StandardCursorType.SizeWestEast),
        };

        grip.PointerEntered += (_, _) => grip.Background = hot;
        grip.PointerExited += (_, _) => { if (!_resizing) grip.Background = idle; };
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                return;
            _resizing = true;
            e.Pointer.Capture(grip);
            grip.Background = hot;
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!_resizing)
                return;
            // 逻辑宽度 = 屏幕坐标 / 字号缩放（Palette.F 之后会再乘回去）。
            var scale = Math.Max(0.1, Palette.FontScale);
            var w = Math.Clamp(e.GetPosition(this).X / scale, AppSettings.LeftNavWidthMin, AppSettings.LeftNavWidthMax);
            _vm.Settings.LeftNavWidth = w;
            nav.Width = Palette.F(w);
            e.Handled = true;
        };

        void End()
        {
            if (!_resizing)
                return;
            _resizing = false;
            grip.Background = idle;
            _vm.SaveSettings(); // Apply + SettingsChanged → QueueRender()，外壳按新宽度重建
        }

        grip.PointerReleased += (_, e) =>
        {
            e.Pointer.Capture(null);
            End();
            e.Handled = true;
        };
        grip.PointerCaptureLost += (_, _) => End();
        return grip;
    }

    private Control NavItem(string key, string icon, bool collapsed)
    {
        var active = _current == key;
        var color = active ? Palette.OnScheme : Palette.Text2;

        // 收起后只留图标：窄栏里居中，选中/悬停态与展开时一致。
        if (collapsed)
        {
            var only = Ui.Icon(icon, color, 13, 1.5);
            only.HorizontalAlignment = HorizontalAlignment.Center;
            return Kit.Plain(only,
                () =>
                {
                    _current = key;
                    Render();
                },
                bg: active ? Palette.Scheme : Colors.Transparent,
                hoverBg: active ? Palette.Scheme : Palette.A(Palette.Text3, 0.10),
                padX: 8, padY: 6, radius: 8, help: key);
        }

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(9),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(Ui.Icon(icon, color, 13, 1.5));
        row.Children.Add(Kit.Text(key, 13, color,
            active ? FontWeight.SemiBold : null));

        // 系统 sidebar 选中态：accent 填充的圆角行 + 白字。
        return Kit.Plain(row, () =>
            {
                _current = key;
                Render();
            },
            bg: active ? Palette.Scheme : Colors.Transparent,
            hoverBg: active ? Palette.Scheme : Palette.A(Palette.Text3, 0.10),
            padX: 10, padY: 6, radius: 8, help: key);
    }

    /// <summary>收起/展开侧栏：状态存 leftNavCollapsed（设备级设置，不参与云同步）。</summary>
    private void ToggleNav()
    {
        _vm.Settings.LeftNavCollapsed = !_vm.Settings.LeftNavCollapsed;
        _vm.SaveSettings(); // Apply + SettingsChanged → QueueRender()，外壳按新状态重建
    }

    /// <summary>侧栏页脚：云同步状态（图标 10pt + 文案 11pt，均为次级色）。</summary>
    private Control BuildSyncBadge()
    {
        var status = _vm.Sync?.Status ?? SyncStatus.Disabled;
        // 登录已过期单独说：它要用户重新登录，不是「同步出错」。
        var (icon, text) = _vm.Sync?.AuthExpired == true
            ? ("警告", "登录已过期")
            : status switch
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
        "概览" => OverviewPage.Build(_ctx),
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
