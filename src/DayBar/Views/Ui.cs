using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>视图层通用小工具：随字号设置缩放的控件工厂。</summary>
public static class Ui
{
    public static readonly FontFamily Font = new("Microsoft YaHei UI, Segoe UI");

    public static TextBlock Txt(string text, double size = 12, Color? color = null, FontWeight? weight = null)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = Palette.F(size),
            FontFamily = Font,
            Foreground = Palette.B(color ?? Palette.Text),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (weight.HasValue)
            t.FontWeight = weight.Value;
        return t;
    }

    /// <summary>常驻条专用：不给文字加任何阴影/特效，保证在桌面上“平铺”而不是贴纸感。</summary>
    public static TextBlock Flat(string text, double size = 12, Color? color = null, FontWeight? weight = null, bool ellipsis = false)
    {
        var t = Txt(text, size, color, weight);
        if (ellipsis)
            t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    public static Border Card(Control child, double pad = 12, double radius = 10, Color? bg = null)
    {
        return new Border
        {
            Child = child,
            Background = Palette.B(bg ?? Palette.Card),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(pad),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(Palette.Line),
        };
    }

    public static Button Btn(string text, Action click, bool primary = false, double size = 12)
    {
        var b = new Button
        {
            Content = Txt(text, size, primary ? Colors.White : Palette.Text2),
            Background = Palette.B(primary ? Palette.Accent : Palette.Card),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 6),
            BorderThickness = new Thickness(primary ? 0 : 1),
            BorderBrush = Palette.B(Palette.Line),
        };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button AsyncBtn(string text, Func<Task> click, bool primary = false, double size = 12)
    {
        var b = Btn(text, static () => { }, primary, size);
        b.Click += async (_, _) =>
            await Guard(click, text, TopLevel.GetTopLevel(b) as Window);
        return b;
    }

    /// <summary>统一接住 UI 异步命令的异常：记录完整错误，并向用户显示可见反馈。</summary>
    public static async Task Guard(Func<Task> action, string operation, Window? owner = null)
    {
        try
        { await action(); }
        catch (Exception ex)
        {
            Log.Err(operation, ex);
            try
            { await ShowError(owner, operation, ex); }
            catch (Exception dialogError) { Log.Err("ErrorDialog", dialogError); }
        }
    }

    public static async Task ShowError(Window? owner, string operation, Exception ex)
    {
        var dialog = new Window
        {
            Title = "DayBar · 操作未完成",
            Width = 460,
            MaxHeight = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Icon = Logo.Icon,
            FontFamily = Font,
            Background = Palette.B(Palette.Card),
            WindowStartupLocation = owner?.IsVisible == true
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
        };
        var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
        body.Children.Add(Txt("操作未完成", 17, Palette.Text, FontWeight.SemiBold));
        var message = Txt($"{operation}失败：{ex.Message}", 12, Palette.Text2);
        message.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(new ScrollViewer { Content = message, MaxHeight = 280 });
        body.Children.Add(Txt("完整错误已记录到数据目录的 error.log。", 10.5, Palette.Text3));
        var close = Btn("知道了", () => dialog.Close(), true);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(close);
        dialog.Content = body;

        if (owner?.IsVisible == true)
            await dialog.ShowDialog(owner);
        else
            dialog.Show();
    }

    /// <summary>线条图标（统一 24×24 视图框，所有图标共用同一坐标系，保证大小与基线一致）。</summary>
    public static Control Icon(string kind, Color color, double size = 15, double thickness = 1.6)
    {
        // 齿轮用系统自带图标字体：一个干净的实心齿轮，比自己拼线条更简洁
        if (kind == "设置")
        {
            return new TextBlock
            {
                Text = "\uE713",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = Palette.F(size) * 1.16,
                Foreground = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        var data = kind switch
        {
            "日历" => "M4 5 H20 V20 H4 Z M4 10 H20 M8 2.5 V7 M16 2.5 V7",
            "甘特" => "M3 6.5 H11 M3 12 H19 M3 17.5 H14",
            "回顾" => "M3.5 20 H20.5 M7 20 V12 M12 20 V6 M17 20 V15",
            "饼图" => "M12 3 A9 9 0 1 0 21 12 H12 Z",
            "全部" => "M4 6 H20 M4 12 H20 M4 18 H20",
            "列表" => "M8 6 H20 M8 12 H20 M8 18 H20 M4 6 H4.01 M4 12 H4.01 M4 18 H4.01",
            "已完成" => "M3 12 A9 9 0 0 1 21 12 A9 9 0 0 1 3 12 Z M8 12.4 L11 15.4 L16.4 9",
            "圆圈" => "M3 12 A9 9 0 0 1 21 12 A9 9 0 0 1 3 12 Z",
            "勾" => "M5 12.5 L10 17.5 L19 7",
            "下" => "M6 9.5 L12 15.5 L18 9.5",
            "文件夹" => "M3 7 H9 L11 9.5 H21 V19 H3 Z",
            "时钟" => "M3 12 A9 9 0 0 1 21 12 A9 9 0 0 1 3 12 Z M12 7 V12 L15.5 14",
            "逾期" => "M3 12 A9 9 0 0 1 21 12 A9 9 0 0 1 3 12 Z M12 7.5 V13 M12 16.3 V16.5",
            "警告" => "M12 4 L21 19.5 H3 Z M12 10 V14 M12 16.6 V16.8",
            "托盘" => "M3 13 H8 L9.5 16 H14.5 L16 13 H21 M5 13 L7 6 H17 L19 13",
            "定位" => "M12 3 V7 M12 17 V21 M3 12 H7 M17 12 H21 M12 8 A4 4 0 0 1 12 16 A4 4 0 0 1 12 8 Z",
            "日历加" => "M4 5 H20 V20 H4 Z M4 10 H20 M8 2.5 V7 M16 2.5 V7 M12 12.5 V17.5 M9.5 15 H14.5",
            "云" => "M7 18.5 A4.5 4.5 0 0 1 7.6 9.6 A5.5 5.5 0 0 1 18.2 10.6 A4 4 0 0 1 17.5 18.5 Z",
            "云勾" => "M7 18.5 A4.5 4.5 0 0 1 7.6 9.6 A5.5 5.5 0 0 1 18.2 10.6 A4 4 0 0 1 17.5 18.5 Z M9 14 L11.5 16.5 L15.5 12",
            "云离线" => "M7 18.5 A4.5 4.5 0 0 1 7.6 9.6 A5.5 5.5 0 0 1 18.2 10.6 A4 4 0 0 1 17.5 18.5 Z M4 4 L20 20",
            "同步" => "M4 12 A8 8 0 0 1 18.5 7.5 M20 12 A8 8 0 0 1 5.5 16.5 M18.5 3.5 V7.5 H14.5 M5.5 20.5 V16.5 H9.5",
            "锁" => "M6.5 11 H17.5 V20 H6.5 Z M9.5 11 V8 a2.5 2.5 0 0 1 5 0 V11",
            "锁开" => "M6.5 11 H17.5 V20 H6.5 Z M9.5 11 V8 a2.5 2.5 0 0 1 5 0",
            "加" => "M12 5 V19 M5 12 H19",
            "左" => "M14.5 6 L8.5 12 L14.5 18",
            "右" => "M9.5 6 L15.5 12 L9.5 18",
            "收起" => "M15 4.5 V19.5 M11 12 H4 M7 9 L4 12 L7 15",
            "展开" => "M9 4.5 V19.5 M13 12 H20 M17 9 L20 12 L17 15",
            "日历展开" => "M6 5 H18 V20 H6 Z M6 9.5 H18",
            "子任务" => "M5 7 H15 M5 12 H15 M5 17 H11",
            "关" => "M6.5 6.5 L17.5 17.5 M17.5 6.5 L6.5 17.5",
            _ => "M4 6 H20",
        };
        var px = Palette.F(size) * 1.32;
        var unit = 24.0 / Math.Max(1, px);
        var path = new Path
        {
            Data = Geometry.Parse(data),
            Stroke = new SolidColorBrush(color),
            StrokeThickness = thickness * unit * 1.28,
            StrokeJoin = PenLineJoin.Round,
            StrokeLineCap = PenLineCap.Round,
            Fill = null,
            Stretch = Stretch.None,
            Width = 24,
            Height = 24,
        };
        return new Viewbox
        {
            Width = px,
            Height = px,
            Stretch = Stretch.Uniform,
            Child = path,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public static Border Pill(string text, Color color, Color bg, double size = 10)
    {
        return new Border
        {
            Background = Palette.B(bg),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Txt(text, size, color),
        };
    }

    public static Control Tag(string text, Color color, Color bg)
    {
        var b = Pill(text, color, bg);
        b.VerticalAlignment = VerticalAlignment.Center;
        b.Margin = new Thickness(4, 0, 0, 0);
        return b;
    }

    /// <summary>自绘小勾选框（默认 15px），点击只切换完成状态，绝不冒泡去打开编辑窗。</summary>
    public static Border Check(bool done, Action<bool> toggle, double size = 15, bool borderless = false)
    {
        var s = Palette.F(size);
        var box = new Border
        {
            Width = s,
            Height = s,
            CornerRadius = new CornerRadius(Palette.F(3.5)),
            BorderThickness = new Thickness(1.2),
            BorderBrush = Palette.B(done ? Palette.Accent : Palette.A(Palette.Text3, borderless ? 0.5 : 0.75)),
            Background = Palette.B(done ? Palette.Accent : Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = "check",
        };
        if (done)
        {
            var tick = new Path
            {
                Data = Geometry.Parse("M4 9.5 L7.5 13 L14 5.5"),
                Stroke = Brushes.White,
                StrokeThickness = 1.8,
                StrokeJoin = PenLineJoin.Round,
                StrokeLineCap = PenLineCap.Round,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(Palette.F(2.2)),
            };
            box.Child = tick;
        }
        // 用 Tapped（按下+抬起同一控件）切换，避免与父级行的 PointerReleased 抢事件，也避免拖动误触
        box.Tapped += (_, e) =>
        {
            e.Handled = true;
            MarkTap(box, e);
            toggle(!done);
        };
        return box;
    }

    [ThreadStatic] private static System.WeakReference<Control>? _lastTapOwner;
    [ThreadStatic] private static DateTime _lastTapAt;

    /// <summary>记录一次点击，供父级 PointerReleased 判断“这次点击已经被子控件消费”。</summary>
    public static void MarkTap(Control owner)
    {
        _lastTapOwner = new System.WeakReference<Control>(owner);
        _lastTapAt = DateTime.UtcNow;
    }

    /// <summary>记录一次点击（Tapped 与 PointerReleased 同一轮内到达，共用当前时间戳即可）。</summary>
    public static void MarkTap(Control owner, Avalonia.Interactivity.RoutedEventArgs e) => MarkTap(owner);

    /// <summary>ms 毫秒内是否有子控件刚处理过点击（用于避免父级 PointerReleased 重复响应）。</summary>
    public static bool RecentTap(int ms) => _lastTapOwner != null && (DateTime.UtcNow - _lastTapAt).TotalMilliseconds < ms;

    /// <summary>同一控件在 ms 毫秒内已经处理过 Tapped。</summary>
    public static bool WithinMs(Control owner, int ms)
    {
        return _lastTapOwner != null && _lastTapOwner.TryGetTarget(out var c) && ReferenceEquals(c, owner)
               && (DateTime.UtcNow - _lastTapAt).TotalMilliseconds < ms;
    }

    /// <summary>点击源是否落在勾选框内部（用于避免行点击误开编辑窗）。</summary>
    public static bool IsInsideCheck(object? source) => IsInsideTag(source, "check");

    /// <summary>点击源是否落在指定 Tag 的控件内部（例如行右侧的箭头/删除按钮）。</summary>
    public static bool IsInsideTag(object? source, string tag)
    {
        var cur = source as StyledElement;
        while (cur != null)
        {
            if (cur is Control c && c.Tag is string s && s == tag)
                return true;
            cur = cur.Parent;
        }
        return false;
    }

    /// <summary>无边框透明按钮，默认无底色，悬停才出现极淡底色。</summary>
    public static Button Ghost(Control content, Action click, double padX = 6, double padY = 2, double hover = 0.10)
    {
        var b = new Button
        {
            Content = content,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(Palette.F(5)),
            Padding = new Thickness(Palette.F(padX), Palette.F(padY)),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        b.PointerEntered += (_, _) => b.Background = Palette.BA(Palette.Text3, hover);
        b.PointerExited += (_, _) => b.Background = Brushes.Transparent;
        b.Click += (_, _) => click();
        return b;
    }

    public static Button GhostIcon(string kind, Action click, Color? color = null, double size = 14, double padX = 5, double padY = 3)
        => Ghost(Icon(kind, color ?? Palette.Text2, size), click, padX, padY);

    /// <summary>给控件加悬停反馈。</summary>
    public static T Hover<T>(T c, Color normal, Color hover) where T : Control
    {
        var brush = Palette.B(normal);
        var h = Palette.B(hover);
        void Set(IBrush? b)
        {
            if (c is Border bd)
                bd.Background = b;
            else if (c is Panel p)
                p.Background = b;
            else if (c is TemplatedControl tc)
                tc.Background = b;
        }
        c.PointerEntered += (_, _) => Set(h);
        c.PointerExited += (_, _) => Set(brush);
        return c;
    }

    /// <summary>
    /// 自绘控件的柔和投影：模拟 KpiCard 的 BoxShadow「0 2 10 0 #14000000」，
    /// 由内到外叠几层低透明度圆角矩形，得到一层很淡的悬浮感（深色主题稍重）。
    /// </summary>
    public static void DrawSoftShadow(DrawingContext ctx, Rect box, double radius)
    {
        var baseA = Palette.IsDark ? 0.085 : 0.040;
        for (int i = 8; i >= 1; i--)
        {
            var grow = i * 1.35;
            var a = baseA * (9 - i) / 8.0;
            ctx.DrawRectangle(Palette.BA(Colors.Black, a), null,
                new Rect(box.X - grow, box.Y - grow + 2, box.Width + grow * 2, box.Height + grow * 2),
                radius + grow, radius + grow);
        }
    }
}
