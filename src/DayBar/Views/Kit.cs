using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 与 macOS 工作台对齐的微组件。数值全部取自 macOS 源码（Shared/Palette.swift 与各视图），
/// 语义与 Avalonia 主题无关：全部用 Border + Tapped 自绘，不吃 Fluent 的 hover/pressed 状态色。
/// 约定：任何可点击控件在响应时都要 <c>e.Handled = true</c> 并 <see cref="Ui.MarkTap"/>，
/// 以免父级行的 PointerReleased / Tapped 重复触发。
/// </summary>
public static class Kit
{
    public enum BtnKind { Primary, Normal, Danger }

    // ── 文本 ────────────────────────────────────────────────────────────

    /// <summary>macOS <c>Palette.font(size, weight:)</c> 的对应物；wrap 时顶端对齐。</summary>
    public static TextBlock Text(string text, double size = 12, Color? color = null, FontWeight? weight = null,
        bool wrap = false, int maxLines = 0, bool strike = false, bool ellipsis = false)
    {
        var t = Ui.Txt(text, size, color, weight);
        t.VerticalAlignment = wrap ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (wrap)
            t.TextWrapping = TextWrapping.Wrap;
        if (maxLines > 0)
        {
            t.MaxLines = maxLines;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        else if (ellipsis)
        {
            t.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        if (strike)
            t.TextDecorations = TextDecorations.Strikethrough;
        return t;
    }

    public static void Tip(Control c, string text) => ToolTip.SetTip(c, text);

    // ── 圆点 / 标签 ─────────────────────────────────────────────────────

    /// <summary>macOS <c>CategoryDot</c>：实心圆。</summary>
    public static Ellipse Dot(Color color, double size = 8)
        => new()
        {
            Width = Palette.F(size),
            Height = Palette.F(size),
            Fill = Palette.B(color),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

    public static Ellipse CategoryDot(string category, double size = 8) => Dot(Palette.CategoryColor(category), size);

    /// <summary>macOS <c>PriorityLabel</c>：高 / 中 / 低，10pt medium。</summary>
    public static TextBlock PriorityLabel(int priority)
        => Text(Palette.PriorityLabel(priority), 10, Palette.PriorityColor(priority), FontWeight.Medium);

    // ── 容器 ────────────────────────────────────────────────────────────

    /// <summary>macOS 卡片：填充 + 1px line 描边 + 圆角。</summary>
    public static Border Panel(Control child, double pad = 12, double radius = 10, Color? bg = null, bool stroke = true)
        => new()
        {
            Child = child,
            Background = Palette.B(bg ?? Palette.Card),
            CornerRadius = new CornerRadius(Palette.F(radius)),
            Padding = new Thickness(Palette.F(pad)),
            BorderThickness = new Thickness(stroke ? 1 : 0),
            BorderBrush = stroke ? Palette.B(Palette.Line) : null,
        };

    /// <summary>带色调的卡片（KPI 卡）：tint 透明度填充 + 更淡的 tint 描边。</summary>
    public static Border TintedPanel(Control child, Color tint, double padX = 12, double padY = 9, double radius = 10,
        double fill = 0.10, double stroke = 0.20)
        => new()
        {
            Child = child,
            Background = Palette.BA(tint, fill),
            CornerRadius = new CornerRadius(Palette.F(radius)),
            Padding = new Thickness(Palette.F(padX), Palette.F(padY)),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.BA(tint, stroke),
        };

    /// <summary>1px 分隔线（默认水平）。</summary>
    public static Border Hairline(bool vertical = false)
        => new()
        {
            Background = Palette.B(Palette.Line),
            Height = vertical ? double.NaN : 1,
            Width = vertical ? 1 : double.NaN,
            HorizontalAlignment = vertical ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            VerticalAlignment = vertical ? VerticalAlignment.Stretch : VerticalAlignment.Top,
        };

    /// <summary>占位拉伸控件：只能放在 Grid 的星号格里（StackPanel 里不会拉伸）。</summary>
    public static Control Fill()
        => new Control
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

    // ── 可点击基元 ──────────────────────────────────────────────────────

    /// <summary>纯自绘可点击容器（对应 macOS <c>.buttonStyle(.plain)</c>）。</summary>
    public static Border Plain(Control content, Action click, Color? bg = null, Color? hoverBg = null,
        double padX = 0, double padY = 0, double radius = 0, string? help = null)
    {
        var normal = Palette.B(bg ?? Colors.Transparent);
        var hover = Palette.B(hoverBg ?? Palette.A(Palette.Text3, 0.10));
        var b = new Border
        {
            Child = content,
            Background = normal,
            CornerRadius = new CornerRadius(Palette.F(radius)),
            Padding = new Thickness(Palette.F(padX), Palette.F(padY)),
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Transitions = new Transitions
            {
                new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
            },
        };
        b.PointerEntered += (_, _) => b.Background = hover;
        b.PointerExited += (_, _) => b.Background = normal;
        b.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(b, e);
            click();
        };
        if (!string.IsNullOrEmpty(help))
            ToolTip.SetTip(b, help);
        return b;
    }

    /// <summary>macOS 导航箭头按钮：22×22，图标 11pt semibold，text2。</summary>
    public static Border IconButton(string kind, Action click, double size = 11, string? help = null, Color? color = null)
    {
        var box = Palette.F(22);
        var b = Plain(Ui.Icon(kind, color ?? Palette.Text2, size, 1.8), click,
            bg: Colors.Transparent, hoverBg: Palette.A(Palette.Text3, 0.10), radius: 6, help: help);
        b.Width = box;
        b.Height = box;
        b.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        b.Child.VerticalAlignment = VerticalAlignment.Center;
        return b;
    }

    /// <summary>macOS 按钮：12pt，内边距 h16/v6，圆角 8；primary = accent 填充白字，其余 card + line 描边。</summary>
    public static Border Button(string text, Action click, BtnKind kind = BtnKind.Normal, double size = 12,
        double padX = 16, double padY = 6, double radius = 8)
    {
        var (fg, weight) = kind switch
        {
            BtnKind.Primary => (Colors.White, FontWeight.SemiBold),
            BtnKind.Danger => (Palette.Red, FontWeight.Normal),
            _ => (Palette.Text2, FontWeight.Normal),
        };
        var normal = kind == BtnKind.Primary ? Palette.Accent : Palette.Card;
        var hover = kind == BtnKind.Primary ? Palette.Blend(Palette.Accent, Colors.Black, 0.08) : Palette.Hover;
        var b = new Border
        {
            Child = Text(text, size, fg, weight),
            Background = Palette.B(normal),
            CornerRadius = new CornerRadius(Palette.F(radius)),
            Padding = new Thickness(Palette.F(padX), Palette.F(padY)),
            BorderThickness = new Thickness(kind == BtnKind.Primary ? 0 : 1),
            BorderBrush = Palette.B(Palette.Line),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Transitions = new Transitions
            {
                new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
            },
        };
        b.PointerEntered += (_, _) => b.Background = Palette.B(hover);
        b.PointerExited += (_, _) => b.Background = Palette.B(normal);
        b.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(b, e);
            click();
        };
        return b;
    }

    public static Border AsyncButton(string text, Func<Task> click, BtnKind kind = BtnKind.Normal, double size = 12,
        double padX = 16, double padY = 6, double radius = 8)
    {
        Border? b = null;
        b = Button(text, () => _ = Ui.Guard(click, text, TopLevel.GetTopLevel(b) as Window),
            kind, size, padX, padY, radius);
        return b;
    }

    // ── chip / 分段 ────────────────────────────────────────────────────

    /// <summary>macOS 分类 chip：圆点 + 文字，active 时 accent 14% 底 + semibold。</summary>
    public static Border Chip(string text, bool active, Action click, Color? dot = null, double size = 11.5,
        double padX = 9, double padY = 4, double radius = 6, string? help = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(5) };
        if (dot.HasValue)
            row.Children.Add(Dot(dot.Value, 8));
        row.Children.Add(Text(text, size, active ? Palette.Text : Palette.Text2,
            active ? FontWeight.SemiBold : FontWeight.Normal));
        return Plain(row, click,
            bg: active ? Palette.A(Palette.Scheme, 0.14) : Colors.Transparent,
            hoverBg: active ? Palette.A(Palette.Scheme, 0.20) : Palette.A(Palette.Text3, 0.10),
            padX: padX, padY: padY, radius: radius, help: help);
    }

    /// <summary>macOS 筛选条容器：grayLight 底、圆角 8、内边距 2、间距 3。</summary>
    public static Border ChipBar(IEnumerable<Control> chips)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(3) };
        foreach (var c in chips)
            row.Children.Add(c);
        return new Border
        {
            Child = row,
            Background = Palette.B(Palette.GrayLight),
            CornerRadius = new CornerRadius(Palette.F(8)),
            Padding = new Thickness(Palette.F(2)),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>macOS 胶囊分段控件（甘特跨度切换）：grayLight 胶囊容器，active 项 accent 胶囊 + 白字。</summary>
    public static Border Segmented(IReadOnlyList<(string Label, bool Active, Action Click, string? Help)> items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(2) };
        foreach (var (label, active, click, help) in items)
        {
            row.Children.Add(Plain(
                Text(label, 11, active ? Palette.OnScheme : Palette.Text2, active ? FontWeight.SemiBold : FontWeight.Normal),
                click,
                bg: active ? Palette.Scheme : Colors.Transparent,
                hoverBg: active ? Palette.Scheme : Palette.A(Palette.Text3, 0.12),
                padX: 9, padY: 3, radius: 999, help: help));
        }
        return new Border
        {
            Child = row,
            Background = Palette.B(Palette.GrayLight),
            CornerRadius = new CornerRadius(Palette.F(999)),
            Padding = new Thickness(Palette.F(2)),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    // ── 勾选 / 开关 ────────────────────────────────────────────────────

    /// <summary>macOS <c>DoneCheckbox</c>：未完成 = text3 圆圈；完成 = 绿色实心圆 + 白色对勾。Tag = "check"。</summary>
    public static Border DoneCheck(bool done, Action toggle, double size = 13)
    {
        var s = Palette.F(size);
        var box = new Border
        {
            Width = s,
            Height = s,
            CornerRadius = new CornerRadius(s / 2),
            BorderThickness = new Thickness(done ? 0 : 1.4),
            BorderBrush = Palette.B(Palette.Text3),
            Background = Palette.B(done ? Palette.Green : Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = "check",
        };
        if (done)
        {
            box.Child = new Path
            {
                Data = Geometry.Parse("M4 9.5 L7.5 13 L14 5.5"),
                Stroke = Brushes.White,
                StrokeThickness = 1.9,
                StrokeJoin = PenLineJoin.Round,
                StrokeLineCap = PenLineCap.Round,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(Palette.F(2.4)),
            };
        }
        box.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(box, e);
            toggle();
        };
        return box;
    }

    /// <summary>macOS <c>.toggleStyle(.switch)</c>：34×20 轨道 + 16 圆钮。Tag = "switch"。</summary>
    public static Border Switch(bool on, Action<bool> toggle)
    {
        var w = Palette.F(34);
        var h = Palette.F(20);
        var knob = Palette.F(16);
        var track = new Border
        {
            Width = w,
            Height = h,
            CornerRadius = new CornerRadius(h / 2),
            Background = Palette.B(on ? Palette.Scheme : Palette.Line),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = "switch",
        };
        var dot = new Ellipse
        {
            Width = knob,
            Height = knob,
            Fill = Palette.B(on ? Palette.OnScheme : Colors.White),
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Palette.F(2)),
        };
        track.Child = dot;
        track.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(track, e);
            toggle(!on);
        };
        return track;
    }

    // ── 进度 / 空态 ────────────────────────────────────────────────────

    /// <summary>macOS 子任务进度：36×3 胶囊轨道 + accent 填充 + 百分比文字。</summary>
    public static Control Progress(double progress, double width = 36, double height = 3, bool showPercent = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(4), VerticalAlignment = VerticalAlignment.Center };
        var track = new Border
        {
            Width = Palette.F(width),
            Height = Palette.F(height),
            CornerRadius = new CornerRadius(Palette.F(height) / 2),
            Background = Palette.B(Palette.GrayLight),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var fill = new Border
        {
            Width = Palette.F(width) * Math.Clamp(progress, 0, 1),
            Height = Palette.F(height),
            CornerRadius = new CornerRadius(Palette.F(height) / 2),
            Background = Palette.B(Palette.Accent),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        track.Child = fill;
        row.Children.Add(track);
        if (showPercent)
            row.Children.Add(Text($"{(int)Math.Round(Math.Clamp(progress, 0, 1) * 100)}%", 10, Palette.Text3));
        return row;
    }

    /// <summary>macOS 空态：图标 + 文案，居中。</summary>
    public static Control EmptyState(string icon, string text, double iconSize = 24, double textSize = 12, double spacing = 8)
    {
        var stack = new StackPanel
        {
            Spacing = Palette.F(spacing),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        stack.Children.Add(Ui.Icon(icon, Palette.Text3, iconSize, 1.3));
        stack.Children.Add(Text(text, textSize, Palette.Text3, wrap: true));
        return stack;
    }

    /// <summary>
    /// 设置页滑块：自绘细轨道 + 蓝色描边白色小圆钮。比 Fluent 默认滑块矮很多，
    /// 避免设置行被大圆钮撑高；拖动时通过 Value 属性变化驱动物理预览，松手由 WireSlider 落盘。
    /// </summary>
    public sealed class Slider : RangeBase
    {
        private const double ThumbDiameter = 12;
        private const double TrackHeight = 4;

        private bool _dragging;

        public double TickFrequency { get; set; } = 1;
        public bool IsSnapToTickEnabled { get; set; }

        public Slider()
        {
            Height = Palette.F(18);
            Cursor = new Cursor(StandardCursorType.Hand);
            Focusable = true;
            Minimum = 0;
            Maximum = 1;

            PropertyChanged += (_, e) =>
            {
                if (e.Property == ValueProperty || e.Property == MinimumProperty || e.Property == MaximumProperty)
                    InvalidateVisual();
            };
            PointerPressed += OnPressed;
            PointerMoved += OnMoved;
            PointerReleased += OnReleased;
            PointerCaptureLost += (_, _) => _dragging = false;
            KeyDown += (_, e) =>
            {
                var step = IsSnapToTickEnabled && TickFrequency > 0
                    ? TickFrequency
                    : Math.Max(0.001, (Maximum - Minimum) / 100);
                if (e.Key == Key.Left)
                {
                    SetCurrentValue(ValueProperty, Math.Max(Minimum, Value - step));
                    e.Handled = true;
                }
                else if (e.Key == Key.Right)
                {
                    SetCurrentValue(ValueProperty, Math.Min(Maximum, Value + step));
                    e.Handled = true;
                }
            };
        }

        private double ThumbR => Palette.F(ThumbDiameter / 2);

        /// <summary>圆钮走到两端时，描边（half pen）+ 投影会伸出轨道范围，留出这点安全边距避免被裁。</summary>
        private double EdgePad => Palette.F(2);

        public override void Render(DrawingContext ctx)
        {
            base.Render(ctx);
            var w = Bounds.Width;
            var h = Bounds.Height;
            if (w <= 2 || h <= 2)
                return;

            var r = ThumbR;
            var pad = EdgePad;
            var trackH = Palette.F(TrackHeight);
            var y = (h - trackH) / 2;
            var x0 = r + pad;
            var x1 = w - r - pad;
            if (x1 <= x0)
                return;

            var track = new Rect(x0, y, x1 - x0, trackH);
            ctx.DrawRectangle(Palette.B(Palette.GrayLight), null, track, trackH / 2, trackH / 2);

            var range = Maximum - Minimum;
            var t = range <= 0 ? 0 : Math.Clamp((Value - Minimum) / range, 0, 1);
            var thumbX = x0 + (x1 - x0) * t;
            if (thumbX > x0)
                ctx.DrawRectangle(Palette.B(Palette.Scheme), null,
                    new Rect(x0, y, thumbX - x0, trackH), trackH / 2, trackH / 2);

            // 白色小圆钮：方案色描边 + 轻微投影，避免在浅色轨道上看不清。
            // 投影只往下偏一丁点，整体都落在 Bounds 内（端点处也不会被裁）。
            var cy = h / 2;
            ctx.DrawEllipse(Palette.BA(Colors.Black, Palette.IsDark ? 0.30 : 0.14), null,
                new Rect(thumbX - r, cy - r + Palette.F(1), r * 2, r * 2));
            ctx.DrawEllipse(Palette.B(Colors.White),
                new Pen(Palette.B(Palette.Scheme), Palette.F(1.6)),
                new Rect(thumbX - r, cy - r, r * 2, r * 2));
        }

        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            _dragging = true;
            e.Pointer.Capture(this);
            UpdateFromPointer(e.GetPosition(this));
            e.Handled = true;
        }

        private void OnMoved(object? sender, PointerEventArgs e)
        {
            if (!_dragging)
                return;
            UpdateFromPointer(e.GetPosition(this));
            e.Handled = true;
        }

        private void OnReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_dragging)
                return;
            _dragging = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        private void UpdateFromPointer(Point p)
        {
            var r = ThumbR;
            var pad = EdgePad;
            var x0 = r + pad;
            var x1 = Math.Max(x0 + 1, Bounds.Width - r - pad);
            var t = Math.Clamp((p.X - x0) / (x1 - x0), 0, 1);
            var v = Minimum + t * (Maximum - Minimum);
            if (IsSnapToTickEnabled && TickFrequency > 0)
                v = Minimum + Math.Round((v - Minimum) / TickFrequency) * TickFrequency;
            v = Math.Clamp(v, Minimum, Maximum);
            SetCurrentValue(ValueProperty, v);
        }
    }
}
