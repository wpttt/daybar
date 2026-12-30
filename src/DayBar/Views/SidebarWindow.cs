using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 桌面常驻条：扁平、半透明、圆角与工作台一致，始终沉在桌面最底层（不置顶）。
/// 顶栏只有简短 logo + 新建；锁定开关在左下角；右下角只负责拖拽缩放；右键唤出 Win11 风菜单。
/// </summary>
public class SidebarWindow : Window
{
    // 月历格子固定尺寸：有无任务都一样大，窗口尺寸可精确推算
    private const double WeekH = 20;
    private const double DayGap = 2;
    private const double CellPadX = 4;
    private const double CellPadY = 3;

    private readonly MainViewModel _vm;
    private readonly Border _card;
    private readonly Grid _content;
    private readonly Grid _top;
    private readonly Grid _bottom;
    private readonly StackPanel _todoBody;
    private readonly ScrollViewer _scroll;
    private readonly Popup _menu;
    private readonly Image _bg;
    private readonly Border _tint;
    private bool _sinking;

    /// <summary>本次运行中用户拖过缩放边缘：之后设置刷新不再用公式覆盖用户尺寸（重启才重算）。</summary>
    private bool _userSized;
    private GlobalMouseHook? _menuHook;
    private Border? _lockBtn;
    private bool _pointerInside;

    // 手动拖动/缩放
    private PressKind _kind;
    private ResizeEdges _edges;
    private bool _moved;
    private PixelPoint _posOrigin;
    private PixelPoint _lastMove;
    private PixelPoint _resizePos;
    private PixelPoint _pressScreen;
    private PixelPoint _lastGoodPos = new(-1, -1);
    private Size _sizeOrigin;

    private const double CardRadius = 8;

    private static readonly Cursor CurArrow = new(StandardCursorType.Arrow);
    private static readonly Cursor CurMove = new(StandardCursorType.SizeAll);
    private static readonly Cursor CurSizeNS = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor CurSizeWE = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor CurNW = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor CurNE = new(StandardCursorType.TopRightCorner);
    private static readonly Cursor CurSW = new(StandardCursorType.BottomLeftCorner);
    private static readonly Cursor CurSE = new(StandardCursorType.BottomRightCorner);

    private enum PressKind { None, Move, Resize }

    [Flags]
    private enum ResizeEdges { None = 0, N = 1, S = 2, E = 4, W = 8 }

    public SidebarWindow(MainViewModel vm)
    {
        _vm = vm;

        Title = "DayBar";
        WindowDecorations = WindowDecorations.None;
        Topmost = false;              // 不置顶：始终在底层
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new List<WindowTransparencyLevel> { WindowTransparencyLevel.Transparent };
        Icon = Logo.Icon;
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.SubpixelAntialias);
        FontFamily = Ui.Font;

        _top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 1, 0, 6) };
        _bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _todoBody = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, Palette.F(10), 0) };
        _scroll = new ScrollViewer
        {
            Content = _todoBody,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // 右侧预留滚动条宽度：内容被缩短出现滚动条时不与最右文字重叠
            Padding = new Thickness(0, 1, Palette.F(4), 1),
        };
        _content = new Grid();
        _menu = new Popup { Placement = PlacementMode.Pointer, IsLightDismissEnabled = true };
        _menu.Closed += (_, _) => RemoveMenuHook();

        var inner = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        inner.Children.Add(_top);
        Grid.SetRow(_content, 1);
        inner.Children.Add(_content);
        Grid.SetRow(_bottom, 2);
        inner.Children.Add(_bottom);

        _bg = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        _tint = new Border { IsHitTestVisible = false };
        var pad = new Border
        {
            Padding = new Thickness(Palette.F(13), Palette.F(10), Palette.F(13), Palette.F(9)),
            Child = inner,
            IsHitTestVisible = true,
        };
        var stack = new Grid { ClipToBounds = true };
        stack.Children.Add(_bg);
        stack.Children.Add(_tint);
        stack.Children.Add(pad);

        _card = new Border
        {
            CornerRadius = new CornerRadius(Palette.F(CardRadius)),
            ClipToBounds = true,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.Transparent,
            Child = stack,
        };
        // 圆角裁剪：壁纸与底色都是整块铺满的，不裁的话窗口四角会是直角
        void ClipCard()
        {
            if (_card.Bounds.Width < 2 || _card.Bounds.Height < 2)
                return;
            var r = Palette.F(CardRadius);
            _card.Clip = new RectangleGeometry(new Rect(0, 0, _card.Bounds.Width, _card.Bounds.Height), r, r);
        }
        _card.SizeChanged += (_, _) => ClipCard();
        _card.ContextRequested += (_, e) => { e.Handled = true; ShowMenu(); };

        var root = new Grid();
        root.Children.Add(_card);
        root.Children.Add(_menu);
        root.PointerEntered += (_, _) => { _pointerInside = true; ApplyLockVisibility(); };
        root.PointerExited += (_, _) => { _pointerInside = false; ApplyLockVisibility(); };
        Content = root;
        HookPointer();

        _vm.Changed += () => QueueRebuild(full: false);
        _vm.SettingsChanged += () => QueueRebuild(full: true);
        // 拖动设置滑块时的轻量预览：只刷新常驻条，不重建工作台，避免正在拖的滑块被换掉。
        _vm.SettingsPreview += () => QueueRebuild(full: true);

        Opened += (_, _) =>
        {
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1")
                Log.Err("BarDebug", new Exception($"bounds={Bounds} pos={Position} screens={Screens.ScreenCount} primary={Screens.Primary?.Bounds} wa={Screens.Primary?.WorkingArea} sc={Screens.Primary?.Scaling}"));
            ApplyChrome();
            ApplyLook();
            ApplySize();
            Rebuild();
            KeepDown();
        };
        PositionChanged += (_, _) =>
        {
            if (_kind == PressKind.None && IsVisible)
                _lastGoodPos = Position;
            if (_kind == PressKind.None)
                KeepDown();
        };
        Closed += (_, _) => { SaveSize(); RemoveMenuHook(); Win32.ReleaseBottom(this); };

        // 定期重新声明置顶：WIN+D、显示桌面、全屏应用等会清掉置顶状态（锁定状态下同样需要）；
        // 同时盯一下桌面壁纸有没有换（壁纸变了要重裁毛玻璃背景）。
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            if (!IsVisible || _kind != PressKind.None)
                return;   // 拖动/缩放中别去重新压底层，否则会卡顿
            KeepDown();
            if (Backdrop.WallpaperSignature() != _wallpaperSig)
                UpdateBackdrop();
        };
        timer.Start();
    }

    private bool Locked => _vm.Settings.SidebarLocked;

    /// <summary>任务行间距（设置页滑条 0–12）。</summary>
    private double RowGap => Math.Clamp(_vm.Settings.SidebarRowGap, 0, 12);

    /// <summary>常驻条压在桌面最底层（不遮挡任何窗口）——只在用户回到桌面时才露出来。</summary>
    private void KeepDown()
    {
        if (_sinking)
            return;
        _sinking = true;
        try
        {
            Dispatcher.UIThread.Post(() =>
            {
                try
                { Win32.Sink(this); }
                catch { }
                finally { _sinking = false; }
            }, DispatcherPriority.Background);
        }
        catch { _sinking = false; }
    }

    private void ApplyChrome()
    {
        try
        {
            Win32.MakeNonActivating(this);
            Win32.KeepAtBottom(this);
            Win32.Sink(this);
            UpdateBackdrop();
        }
        catch { }
    }

    /// <summary>
    /// 自绘毛玻璃：裁桌面壁纸对应区块 + 模糊，铺在卡片最底层；模糊强度来自设置里的「模糊度」。
    /// 拿不到壁纸时退回纯色（此时模糊度会稍微改一下底色浓淡，保证滑块始终有反馈）。
    /// </summary>
    private PixelRect _backdropRect;
    private PixelSize _backdropScreen;
    private double _backdropStrength = -1;
    private string? _wallpaperSig;

    private void UpdateBackdrop()
    {
        var s = _vm.Settings;
        var strength = Math.Clamp(s.SidebarBlur / 100.0, 0, 1);
        try
        {
            // 换了壁纸（桌面背景变了）就作废上次的「位置/尺寸/模糊度没变」缓存，强制重裁新壁纸。
            var sig = Backdrop.WallpaperSignature();
            if (sig != _wallpaperSig)
            {
                _wallpaperSig = sig;
                _backdropStrength = -1;
            }
            if (strength <= 0.02 || Bounds.Width < 40 || Bounds.Height < 40)
            {
                _bg.Source = null;
                _backdropStrength = -1;   // 下次开模糊时必须重新截屏
                return;
            }
            var scr = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            var b = scr?.Bounds ?? new PixelRect(0, 0, 1920, 1080);
            var sc = scr?.Scaling ?? 1.0;
            PixelRect rect;
            // 优先用 HWND 真实矩形：启动/拖拽时 Avalonia 的 Position、Bounds 和屏幕缩放可能还差一帧，
            // 用错的值裁壁纸会让整块毛玻璃在窗口内偏上/偏下，看起来像壁纸位移。
            if (Win32.GetWindowPixelRect(this, out var wl, out var wt, out var wr, out var wb))
                rect = new PixelRect(wl - b.X, wt - b.Y, wr - wl, wb - wt);
            else
            {
                var pw = (int)Math.Round(Bounds.Width * sc);
                var ph = (int)Math.Round(Bounds.Height * sc);
                rect = new PixelRect(Position.X - b.X, Position.Y - b.Y, pw, ph);
            }
            var screen = new PixelSize(b.Width, b.Height);
            // 位置/尺寸/屏幕/模糊度都没变就复用上一张：勾一下任务不该重新截屏再模糊整屏。
            if (_backdropStrength == strength && _backdropRect == rect && _backdropScreen == screen)
                return;
            _backdropRect = rect;
            _backdropScreen = screen;
            _backdropStrength = strength;
            var bmp = Backdrop.Render(rect, screen, strength);
            _bg.Source = bmp;
            if (bmp == null)
                _tint.Background = Palette.BA(Palette.SidebarSurface, Math.Clamp(s.SidebarOpacity + 0.10 * strength, 0.1, 0.99));
        }
        catch (Exception ex) { Log.Err("Backdrop", ex); }
    }

    private bool BarDark => _vm.Settings.SidebarTintMode switch
    {
        1 => false,
        2 => true,
        _ => Palette.IsDark,
    };

    private void ApplyLook()
    {
        var s = _vm.Settings;
        s.Apply();
        Palette.ApplySidebar(BarDark, ForceTextColor());
        if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1")
            Log.Err("SidebarLook", new Exception($"dark={Palette.IsDark} barDark={BarDark} tint={Palette.SidebarSurface} op={s.SidebarOpacity} blur={s.SidebarBlur} text={Palette.SidebarText} idx={s.TextColorIndex}"));
        _tint.Background = Palette.BA(Palette.SidebarSurface, Math.Clamp(s.SidebarOpacity, 0.10, 0.99));
        _card.Background = Brushes.Transparent;
        _card.BorderThickness = new Thickness(0);
        _card.BorderBrush = Brushes.Transparent;
        _card.BoxShadow = default;
        _card.CornerRadius = new CornerRadius(Palette.F(CardRadius));
        if (Math.Abs(s.SidebarBlur) < 0.5)
            _bg.Source = null;
        else
            UpdateBackdrop();
    }

    /// <summary>文字颜色：用户选的色；若与卡片底色对比度太低（比如亮底选了浅色字）则自动取反，保证可读性。</summary>
    private Color? ForceTextColor()
    {
        var idx = Math.Clamp(_vm.Settings.TextColorIndex, 0, Palette.TextChoiceCount - 1);
        var c = Palette.TextChoiceColor(idx, BarDark);
        var lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        var bgLum = BarDark ? 0.12 : 0.94;
        return Math.Abs(lum - bgLum) < 0.28 ? null : c;
    }

    // ── 尺寸 ───────────────────────────────────────────────────────────
    private void ApplySize()
    {
        var wa = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        var scale = Screens.Primary?.Scaling ?? 1.0;
        var sw = wa.Width / scale;
        var sh = wa.Height / scale;
        var s = _vm.Settings;

        double w, h;
        // 尺寸：启动/设置变化时按公式算；用户拖过右下角后，本次运行一直用用户的尺寸（重启回到公式）。
        var userSized = _userSized && !double.IsNaN(Width) && Width > 20 && !double.IsNaN(Height) && Height > 20;
        if (userSized)
        {
            w = Width;
            h = Height;
        }
        else
        {
            var f = Math.Clamp(s.FontScale, 0.85, 1.5);
            w = Math.Clamp(sw / 6.0, 300, 460) * (0.85 + 0.15 * f);
            h = Math.Clamp(sh * 0.62, 420, sh * 0.94) * (0.88 + 0.12 * f);
        }

        // 永不超出工作区：之前 1.5 倍字号时窗口会比屏幕还宽
        w = Math.Clamp(w, 260, Math.Max(260, sw - 16));
        h = Math.Clamp(h, 220, Math.Max(220, sh - 16));

        CanResize = false;   // 缩放由右下角自绘手柄处理，不交给系统
        if (!userSized)
        {
            Width = w;
            Height = h;
        }

        s.SidebarWidthTodo = w;
        s.SidebarHeightTodo = h;

        // 位置：用户拖过就用用户的位置；否则贴右上角居中（不每次重置，解锁后才能自由拖动）
        double px, py;
        if (s.SidebarX >= 0 && s.SidebarY >= 0)
        {
            px = Math.Clamp(s.SidebarX / scale, wa.X / scale, sw - w - 8);
            py = Math.Clamp(s.SidebarY / scale, wa.Y / scale, sh - h - 8);
        }
        else
        {
            px = sw - w - 16;
            py = (sh - h) / 2;
        }
        Position = new PixelPoint((int)(px * scale), (int)(py * scale));
        // 尺寸/位置刚变，等布局算完再重裁壁纸（否则会用到旧窗口矩形）
        Dispatcher.UIThread.Post(UpdateBackdrop, DispatcherPriority.Background);
    }

    private double TopBarH() => Palette.F(15) + 12;
    private double BottomH() => Palette.F(20) + 10;

    private void SaveSize()
    {
        var s = _vm.Settings;
        if (double.IsNaN(Width))
            return;
        var pos = Position;
        // 关闭时常驻条平台窗口已销毁，Position 会读成 0,0；沿用关闭前最后一次有效位置，避免下次启动跳到左上角。
        if (pos.X == 0 && pos.Y == 0 && _lastGoodPos.X >= 0)
            pos = _lastGoodPos;
        s.SidebarX = pos.X;
        s.SidebarY = pos.Y;
        if (s.SidebarCalendarMode)
        { s.SidebarWidthCalendar = Width; s.SidebarHeightCalendar = Height; }
        else
        { s.SidebarWidthTodo = Width; s.SidebarHeightTodo = Height; }
        _vm.SaveSettings();
    }

    // ── 整体重建 ────────────────────────────────────────────────────────
    private bool _rebuildQueued;
    private bool _fullQueued;

    /// <summary>
    /// 合并同一轮 UI 消息里的多次重建请求：保存一次设置会同时触发 Changed 与 SettingsChanged，
    /// 原来会把整条常驻条重建两遍（外加两次截屏模糊）。
    /// </summary>
    private void QueueRebuild(bool full)
    {
        _fullQueued |= full;
        if (_rebuildQueued)
            return;
        _rebuildQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _rebuildQueued = false;
            var withChrome = _fullQueued;
            _fullQueued = false;
            if (withChrome)
            { ApplyChrome(); ApplySize(); }
            Rebuild();
        });
    }

    private void Rebuild()
    {
        var s = _vm.Settings;
        ApplyLook();

        _top.Children.Clear();

        // 只有待办一种形态：左上角一个极简标题，右侧新建。
        var title = Ui.Flat("待办", 11, Palette.SidebarText2, FontWeight.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 1);
        _top.Children.Add(title);

        var add = Ui.Ghost(Logo.Plus(Palette.SidebarText2, 11, 1.7), () => _ = Edit(null), 4, 2, 0.12);
        ToolTip.SetTip(add, "新建任务");
        add.HorizontalAlignment = HorizontalAlignment.Right;
        add.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(add, 2);
        _top.Children.Add(add);

        _content.Children.Clear();
        _content.RowDefinitions = new RowDefinitions("*");
        BuildTodo();

        BuildBottom();
    }

    private void BuildBottom()
    {
        _bottom.Children.Clear();
        _bottom.ColumnDefinitions = new ColumnDefinitions("Auto,*");

        // 左下角：小锁 + 解锁时的拖动提示。
        // 锁按钮必须避开右下角的缩放热区，否则点锁会先命中 16×16 的 InCorner() 缩放区。
        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var lockBtn = new Border
        {
            Child = Ui.Icon(Locked ? "锁" : "锁开", Palette.SidebarText3, 15, 1.2),
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(Palette.F(6)),
            Padding = new Thickness(Palette.F(3), Palette.F(2)),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = "lock",
            Transitions = new Transitions
            {
                new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
            },
        };
        ToolTip.SetTip(lockBtn, Locked ? "已锁定：点击解锁（解锁后可拖顶栏移动、拖边缘或四角缩放）" : "未锁定：点击重新锁定");
        lockBtn.PointerEntered += (_, _) => lockBtn.Background = Palette.BA(Palette.Text3, 0.14);
        lockBtn.PointerExited += (_, _) => lockBtn.Background = Brushes.Transparent;
        lockBtn.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(lockBtn);
            ToggleLock();
        };
        left.Children.Add(lockBtn);
        _lockBtn = lockBtn;
        ApplyLockVisibility();

        if (!Locked)
        {
            var hint = Ui.Flat("拖顶栏移动 · 拖边缘或四角缩放", 9.5, Palette.SidebarText3);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(hint);
        }
        Grid.SetColumn(left, 0);
        _bottom.Children.Add(left);
    }

    /// <summary>小锁默认隐藏，只有光标进入常驻条范围才显示；隐藏时保留占位，避免文字跳动。</summary>
    private void ApplyLockVisibility()
    {
        if (_lockBtn == null)
            return;
        _lockBtn.Opacity = _pointerInside ? 1 : 0;
        _lockBtn.IsHitTestVisible = _pointerInside;
    }

    /// <summary>
    /// 拖动 / 缩放 / 点小锁都靠窗口级指针事件处理：子控件（按钮）不再抢，逻辑只此一处。
    /// </summary>
    private void HookPointer()
    {
        AddHandler(PointerPressedEvent, OnBarPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnBarMoved);
        AddHandler(PointerReleasedEvent, OnBarReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => { _kind = PressKind.None; _moved = false; };
    }

    private ResizeEdges HitEdges(Point p)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return ResizeEdges.None;
        var edge = Palette.F(8);
        var corner = Palette.F(16);
        var nearL = p.X <= corner;
        var nearR = p.X >= Bounds.Width - corner;
        var nearT = p.Y <= corner;
        var nearB = p.Y >= Bounds.Height - corner;
        if (nearL && nearT)
            return ResizeEdges.N | ResizeEdges.W;
        if (nearR && nearT)
            return ResizeEdges.N | ResizeEdges.E;
        if (nearL && nearB)
            return ResizeEdges.S | ResizeEdges.W;
        if (nearR && nearB)
            return ResizeEdges.S | ResizeEdges.E;
        var e = ResizeEdges.None;
        if (p.X <= edge)
            e |= ResizeEdges.W;
        else if (p.X >= Bounds.Width - edge)
            e |= ResizeEdges.E;
        if (p.Y <= edge)
            e |= ResizeEdges.N;
        else if (p.Y >= Bounds.Height - edge)
            e |= ResizeEdges.S;
        return e;
    }

    private static Cursor CursorFor(ResizeEdges e)
    {
        var left = e.HasFlag(ResizeEdges.W);
        var right = e.HasFlag(ResizeEdges.E);
        var top = e.HasFlag(ResizeEdges.N);
        var bottom = e.HasFlag(ResizeEdges.S);
        if (top && left)
            return CurNW;
        if (top && right)
            return CurNE;
        if (bottom && left)
            return CurSW;
        if (bottom && right)
            return CurSE;
        if (top || bottom)
            return CurSizeNS;
        return CurSizeWE;
    }

    private static bool IsButton(object? src)
    {
        var cur = src as StyledElement;
        while (cur != null)
        {
            if (cur is Button)
                return true;
            cur = cur.Parent;
        }
        return false;
    }

    private static bool IsInteractive(object? src) => Ui.IsInsideTag(src, "lock") || IsButton(src);

    private void OnBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (Locked)
            return;   // 锁定：不拖动、不缩放；左下角的小锁自己处理点击
        if (IsInteractive(e.Source))
            return;   // 小锁/新建按钮自己处理点击，不当作拖拽

        var p = e.GetPosition(this);
        var edges = HitEdges(p);
        if (edges != ResizeEdges.None)
        {
            _kind = PressKind.Resize;
            _edges = edges;
        }
        else if (p.Y <= TopBarH() + 4)
        {
            _kind = PressKind.Move;
            _edges = ResizeEdges.None;
        }
        else
        {
            return;
        }

        // 移动用「屏幕物理像素」做基准：Position 就是物理像素，和 Avalonia 的
        // 逻辑像素位移混用会在 DPI≠100% 或坐标回写滞后时产生来回抖动。
        _pressScreen = CursorPos();
        _posOrigin = Position;
        _lastMove = _posOrigin;
        _resizePos = _posOrigin;
        _sizeOrigin = new Size(Width, Height);
        _moved = false;
        e.Pointer.Capture(this);
        e.Handled = true;
        Cursor = _kind == PressKind.Move ? CurMove : CursorFor(_edges);
    }

    private void OnBarMoved(object? sender, PointerEventArgs e)
    {
        if (_kind == PressKind.None)
        {
            var p = e.GetPosition(this);
            var want = CurArrow;
            if (!Locked && !IsInteractive(e.Source))
            {
                var edges = HitEdges(p);
                want = edges != ResizeEdges.None ? CursorFor(edges)
                    : p.Y <= TopBarH() + 4 ? CurMove
                    : CurArrow;
            }
            if (!ReferenceEquals(Cursor, want))
                Cursor = want;
            return;
        }

        if (_kind == PressKind.Move)
        {
            var now = CursorPos();
            var nx = _posOrigin.X + (now.X - _pressScreen.X);
            var ny = _posOrigin.Y + (now.Y - _pressScreen.Y);
            if (nx != _lastMove.X || ny != _lastMove.Y)
            {
                if (Math.Abs(now.X - _pressScreen.X) > 2 || Math.Abs(now.Y - _pressScreen.Y) > 2)
                    _moved = true;
                _lastMove = new PixelPoint(nx, ny);
                // 只推窗口位置；不重建内容、不重复设置 Topmost，避免拖动时整窗抖动。
                Win32.MoveTo(this, nx, ny);
            }
            e.Handled = true;
            return;
        }

        // 八向缩放：按边/角移动对应边界，另一侧边界保持不动；整窗始终留在工作区内。
        var nowPos = CursorPos();
        var scr = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var wa = scr?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        var scale = scr?.Scaling ?? 1.0;
        var dx = nowPos.X - _pressScreen.X;
        var dy = nowPos.Y - _pressScreen.Y;
        if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2)
            _moved = true;

        var minW = 280 * scale;
        var minH = 240 * scale;
        var margin = 8 * scale;
        double l = _posOrigin.X;
        double t = _posOrigin.Y;
        double r = l + _sizeOrigin.Width * scale;
        double b = t + _sizeOrigin.Height * scale;
        if (_edges.HasFlag(ResizeEdges.W))
            l += dx;
        if (_edges.HasFlag(ResizeEdges.E))
            r += dx;
        if (_edges.HasFlag(ResizeEdges.N))
            t += dy;
        if (_edges.HasFlag(ResizeEdges.S))
            b += dy;
        if (_edges.HasFlag(ResizeEdges.W))
            l = Math.Max(wa.X, Math.Min(l, r - minW));
        else if (_edges.HasFlag(ResizeEdges.E))
            r = Math.Min(wa.X + wa.Width - margin, Math.Max(r, l + minW));
        if (_edges.HasFlag(ResizeEdges.N))
            t = Math.Max(wa.Y, Math.Min(t, b - minH));
        else if (_edges.HasFlag(ResizeEdges.S))
            b = Math.Min(wa.Y + wa.Height - margin, Math.Max(b, t + minH));

        var nw = Math.Max(minW, r - l);
        var nh = Math.Max(minH, b - t);
        var rx = (int)Math.Round(l);
        var ry = (int)Math.Round(t);
        if (rx != _posOrigin.X || ry != _posOrigin.Y)
            Win32.MoveTo(this, rx, ry);
        _resizePos = new PixelPoint(rx, ry);
        Width = nw / scale;
        Height = nh / scale;
        // 不激活的无边框窗口对 Width/Height 的响应有延迟，直接推 HWND 才能跟手。
        Win32.ResizeTo(this, (int)Math.Round(nw), (int)Math.Round(nh));
        e.Handled = true;
    }

    private void OnBarReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_kind == PressKind.None)
            return;
        var kind = _kind;
        var moved = _moved;
        _kind = PressKind.None;
        _edges = ResizeEdges.None;
        _moved = false;
        Cursor = CurArrow;
        try
        { e.Pointer.Capture(null); }
        catch { }
        e.Handled = true;

        // 只是点了一下（没有拖动）：不保存、不重建，避免无意义的重排。
        if (!moved)
            return;

        if (kind == PressKind.Move)
            Position = _lastMove;   // 同步给 Avalonia 的位置状态
        if (kind == PressKind.Resize)
        {
            _userSized = true;    // 本次运行锁定用户尺寸
            Position = _resizePos;
        }
        SaveSize();
        KeepDown();
        Dispatcher.UIThread.Post(() => { Rebuild(); UpdateBackdrop(); }, DispatcherPriority.Background);
    }

    private void ToggleLock()
    {
        _vm.Settings.SidebarLocked = !Locked;
        _vm.SaveSettings();
        ApplySize();
        Rebuild();
        KeepDown();
    }

    // ── 待办模式（无任何边框线）────────────────────────────────────────
    private void BuildTodo()
    {
        _content.Children.Add(_scroll);
        _todoBody.Children.Clear();
        // 常驻条只列「未完成」的任务：已完成的一律不显示，否则这条会越积越长。
        // 要回看或取消完成，去工作台「全部」里打开「显示已完成」。
        // 未完成的任务按下面五组铺开，一个不漏：今日到期 / 本周 / 以后到期 / 待安排（仅起始）/ 逾期。
        if (!_vm.Pending.Any())
        {
            _todoBody.Children.Add(Ui.Flat("没有待办任务", 10, Palette.SidebarText3));
            return;
        }
        AddGroup("今日到期", _vm.Today, Palette.Accent, "今天没有到期的任务");
        AddGroup("本周", _vm.ThisWeek, Palette.Orange, null);
        AddGroup("以后到期", _vm.Later, Palette.Purple, null);
        AddGroup("待安排（仅起始）", _vm.Recent, Palette.Green, null);
        if (_vm.Overdue.Any())
            AddGroup("逾期", _vm.Overdue, Palette.Red, null);
    }

    private void AddGroup(string title, IEnumerable<TaskItem> items, Color color, string? emptyHint)
    {
        var list = items.ToList();
        if (list.Count == 0 && emptyHint == null)
            return;

        var sp = new StackPanel { Spacing = 1 + RowGap };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(2, 2, 0, 2) };
        head.Children.Add(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = Palette.B(color), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Ui.Flat($"{title} · {list.Count}", 10.5, Palette.SidebarCategoryTitle(color, BarDark), FontWeight.SemiBold));
        sp.Children.Add(head);

        if (list.Count == 0 && emptyHint != null)
            sp.Children.Add(Ui.Flat(emptyHint, 10, Palette.SidebarText3));

        foreach (var t in list)
            sp.Children.Add(TodoRow(t));
        _todoBody.Children.Add(sp);
    }

    private Control TodoRow(TaskItem t)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = Palette.F(22) };
        var cb = Ui.Check(t.IsDone, _ => _vm.ToggleDone(t), 13, true);
        g.Children.Add(cb);

        var title = Ui.Flat(t.Title, 11.5, t.IsDone ? Palette.SidebarText3 : Palette.SidebarText, null, true);
        title.Margin = new Thickness(6, 0, 6, 0);
        title.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(title, TipText(t));
        title.Tapped += async (_, e) => { e.Handled = true; await Edit(t); };
        Grid.SetColumn(title, 1);
        g.Children.Add(title);

        var dt = Ui.Flat(t.DateText, 9.5, t.IsOverdue ? Palette.Red : Palette.SidebarText3);
        dt.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(dt, TipText(t));
        dt.Tapped += async (_, e) => { e.Handled = true; await Edit(t); };
        Grid.SetColumn(dt, 2);
        g.Children.Add(dt);
        return g;
    }

    /// <summary>悬停气泡：标题 / 时间 / 状态（+ 优先级、项目、子任务进度）。</summary>
    private static string TipText(TaskItem t)
    {
        var lines = new List<string> { t.Title, "时间：" + t.RangeText, "状态：" + t.StatusText };
        lines.Add($"优先级：{TaskLabels.PriorityLabel(t.Priority)}" + (string.IsNullOrWhiteSpace(t.Project) ? "" : $"　项目：{t.Project}"));
        if (t.Subtasks.Count > 0)
            lines.Add($"子任务：{t.Subtasks.Count(s => s.IsDone)}/{t.Subtasks.Count} 完成");
        if (!string.IsNullOrWhiteSpace(t.Notes))
            lines.Add("备注：" + (t.Notes.Length > 60 ? t.Notes.Substring(0, 60) + "…" : t.Notes));
        return string.Join("\n", lines);
    }

    private void ShowMenu()
    {
        var panel = new StackPanel { Spacing = 1, Width = Palette.F(172) };
        // 注意：MenuRow 的点击处理已经统一走 EditFromMenu，这里只能传原始动作；
        // 再包一层 EditFromMenu 会被 200ms 防抖吞掉（历史缺陷）。
        panel.Children.Add(MenuRow("快速录入", "加", OpenQuickAdd));
        panel.Children.Add(MenuRow("打开工作台", "全部", OpenMain));
        panel.Children.Add(MenuRow("日历视图", "日历", OpenCalendar));
        panel.Children.Add(MenuRow("设置", "设置", OpenSettings));
        panel.Children.Add(new Border { Height = 1, Background = Palette.BA(Palette.Text3, 0.22), Margin = new Thickness(8, 4) });
        panel.Children.Add(MenuRow(Locked ? "解锁：拖动 / 缩放" : "锁定位置", Locked ? "锁开" : "锁", ToggleLock));
        panel.Children.Add(new Border { Height = 1, Background = Palette.BA(Palette.Text3, 0.22), Margin = new Thickness(8, 4) });
        panel.Children.Add(MenuRow("关闭桌面常驻", "关", BarHide));

        var card = new Border
        {
            Background = Palette.BA(Palette.IsDark ? Color.Parse("#2B2F36") : Color.Parse("#F3F4F7"), 0.98),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.BA(Palette.IsDark ? Colors.White : Colors.Black, 0.10),
            Padding = new Thickness(4),
            BoxShadow = BoxShadows.Parse("0 4 12 0 #2E000000"),
            Child = panel,
        };
        // 外圈留 16px 透明边：给阴影留足扩散空间，Popup 宿主窗口的直角底也不会贴到圆角上。
        _menu.Child = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(16),
            Child = card,
        };
        _menu.IsOpen = false;
        _menu.IsOpen = true;
        InstallMenuHook();
        // 不激活的常驻窗没有键盘指针焦点，Popup 打开后主动把焦点送进去。
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _menu.Focus();
            }
            catch (Exception ex) { Log.Err("MenuFocus", ex); }
        }, DispatcherPriority.Background);
    }

    /// <summary>菜单开着时装全局鼠标钩子：点常驻条以外的任何地方（包括别的窗口/桌面）都关菜单。</summary>
    private void InstallMenuHook()
    {
        try
        {
            _menuHook?.Dispose();
            _menuHook = new GlobalMouseHook();
            _menuHook.Down += p =>
            {
                if (MenuContains(p))
                    return;
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    { _menu.IsOpen = false; }
                    catch { }
                    RemoveMenuHook();
                });
            };
        }
        catch (Exception ex) { Log.Err("MenuHook", ex); }
    }

    private void RemoveMenuHook()
    {
        try
        { _menuHook?.Dispose(); }
        catch { }
        _menuHook = null;
    }

    /// <summary>屏幕物理像素点是否落在菜单弹层里（弹层是独立 TopLevel，原点用 PointToScreen 换算）。</summary>
    private bool MenuContains(PixelPoint p)
    {
        try
        {
            // Avalonia 12 起 Popup.Host 不再公开；改用菜单 Child 所在的根 TopLevel（PopupRoot）取屏幕矩形。
            if (_menu.Child is not Visual child || !child.IsVisible)
                return false;
            var root = TopLevel.GetTopLevel(child)!;
            var origin = root.PointToScreen(new Point(0, 0));
            var scale = root.RenderScaling;
            var w = root.Bounds.Width * scale;
            var h = root.Bounds.Height * scale;
            return p.X >= origin.X && p.Y >= origin.Y && p.X <= origin.X + w && p.Y <= origin.Y + h;
        }
        catch { return false; }
    }

    /// <summary>关闭桌面常驻：只隐藏窗口（保留实例），托盘图标可随时重新「启用桌面常驻」。</summary>
    private void BarHide()
    {
        try
        { _menu.IsOpen = false; }
        catch { }
        RemoveMenuHook();
        SaveSize();
        Hide();
    }

    /// <summary>托盘/外部调用：重新显示桌面常驻条。</summary>
    public void BarShow()
    {
        if (!IsVisible)
        {
            Show();
            ApplySize();
        }
        ApplyChrome();
        ApplyLook();
        KeepDown();
    }

    /// <summary>先关菜单，下一帧再执行动作：避免「关 Popup」和「开窗口/激活窗口」在同一输入帧里重入。</summary>
    private DateTime _menuActionAt = DateTime.MinValue;

    private void EditFromMenu(Action act)
    {
        var now = DateTime.UtcNow;
        if ((now - _menuActionAt).TotalMilliseconds < 200)
            return;
        _menuActionAt = now;
        try
        { _menu.IsOpen = false; }
        catch { }
        // 常驻条是「不激活」窗口；执行菜单动作前临时恢复可激活，动作结束再恢复。
        try
        { Win32.ClearNonActivating(this); }
        catch { }
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                act();
            }
            catch (Exception ex) { Log.Err("MenuAction", ex); }
            try
            { Win32.MakeNonActivating(this); Win32.Sink(this); }
            catch { }
        }, DispatcherPriority.Background);
    }

    private Control MenuRow(string text, string? icon, Action act)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        if (icon != null)
        {
            var ic = Ui.Icon(icon, Palette.Text2, 13, 1.5);
            ic.Margin = new Thickness(2, 0, 9, 0);
            g.Children.Add(ic);
        }
        var t = Ui.Txt(text, 11.5, Palette.Text);
        Grid.SetColumn(t, 1);
        g.Children.Add(t);

        var row = new Border
        {
            Child = g,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(Palette.F(9), Palette.F(6)),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            // 透明底色也参与命中测试：Popup 内悬停后的第一次点击不会丢。
            Transitions = new Transitions
            {
                new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
            },
        };
        row.PointerEntered += (_, _) => row.Background = Palette.BA(Palette.Text3, 0.16);
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        // Tapped 比 PointerReleased 可靠：不依赖指针焦点，也不会被「鼠标已在别处按下」影响。
        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(row);
            EditFromMenu(act);
        };
        // Tapped 偶尔会被 Popup 的轻触关闭吞掉时兜底（同一轮只执行一次）
        row.PointerReleased += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
                return;
            if (Ui.WithinMs(row, 220))
                return;
            e.Handled = true;
            EditFromMenu(act);
        };
        return row;
    }

    // 菜单动作只依赖 VM 回调，不检查 MainWindow 实例是否存在 / 是否可见：
    // 工作台可能已被关闭（只是 Hide）或最小化。
    private void OpenMain()
    {
        try
        { _vm.RevealMain?.Invoke(); }
        catch (Exception ex) { Log.Err("OpenMain", ex); }
    }

    private void OpenSettings()
    {
        try
        { _vm.RevealSettings?.Invoke(); }
        catch (Exception ex) { Log.Err("OpenSettings", ex); }
    }

    private void OpenCalendar()
    {
        try
        { _vm.RevealCalendar?.Invoke(); }
        catch (Exception ex) { Log.Err("OpenCalendar", ex); }
    }

    private void OpenQuickAdd()
    {
        try
        { _vm.RevealQuickAdd?.Invoke(); }
        catch (Exception ex) { Log.Err("OpenQuickAdd", ex); }
    }

    /// <summary>打开编辑窗（常驻条是不激活窗口，弹窗先临时允许激活，关闭后恢复）。</summary>
    private async Task Edit(TaskItem? t, DateTime? date = null)
    {
        try
        {
            _menu.IsOpen = false;
            Win32.ClearNonActivating(this);
        }
        catch { }
        await EditDialog(t, date);
    }

    private async Task EditDialog(TaskItem? t, DateTime? date = null)
    {
        try
        {
            var w = new TaskEditorWindow(_vm, t, date) { Icon = Icon };
            await w.ShowDialog<bool>(this);
        }
        catch (Exception ex) { Log.Err("EditDialog", ex); }
        finally
        {
            try
            { Win32.MakeNonActivating(this); Win32.Sink(this); }
            catch { }
        }
        Rebuild();
        KeepDown();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint p);

    /// <summary>鼠标的屏幕物理像素坐标（与 Window.Position 同一坐标系）。</summary>
    private static PixelPoint CursorPos()
    {
        try
        {
            if (GetCursorPos(out var p))
                return new PixelPoint(p.X, p.Y);
        }
        catch { }
        return default;
    }
}
