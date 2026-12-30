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

    /// <summary>实心图形图标（用户提供的 SVG，1024 视图框）。数据已归一化成绝对指令（M/L/C/A/Z），
    /// 绘制时等比缩放并居中到 24 视图框，用填充而不是描边。Height = 图形在 1024 视图框里的实际高度，
    /// 用来把不同外框比例的图形统一成同样的视觉高度；ScaleX 用于把图标横向整体拉宽/缩窄。</summary>
    private static readonly Dictionary<string, (string Data, double Height, double Ring, double ScaleX)> FilledIcons = new()
    {
        // 外框 + 左侧粗竖条：侧栏展开
        ["侧栏展开"] = ("M 657.07 170.67 C 715.52 170.67 745.05 176.38 775.81 192.81 C 804.1 207.96 826.58 230.4 841.69 258.69 C 858.11 289.41 863.83 318.98 863.83 377.43 L 863.83 646.57 C 863.83 705.02 858.11 734.59 841.64 765.31 A 158.98 158.98 0 0 1 775.81 831.19 C 745.09 847.62 715.52 853.33 657.07 853.33 L 366.93 853.33 C 308.48 853.33 278.95 847.62 248.19 831.19 A 158.98 158.98 0 0 1 182.31 765.31 C 165.89 734.59 160.17 705.02 160.17 646.57 L 160.17 377.43 C 160.17 318.98 165.89 289.41 182.36 258.69 A 158.98 158.98 0 0 1 248.15 192.85 C 278.91 176.38 308.48 170.67 366.93 170.67 L 657.07 170.67 Z M 657.07 256 L 366.93 256 C 321.37 256 305.11 259.11 288.43 268.07 C 275.03 275.24 264.75 285.53 257.58 298.92 C 248.62 315.61 245.5 331.86 245.5 377.43 L 245.5 646.57 C 245.5 692.14 248.66 708.39 257.58 725.08 C 264.75 738.47 275.03 748.76 288.47 755.93 C 305.11 764.89 321.32 768 366.93 768 L 657.07 768 C 702.63 768 718.89 764.89 735.57 755.93 C 748.97 748.76 759.25 738.47 766.42 725.08 C 775.38 708.39 778.5 692.14 778.5 646.57 L 778.5 377.43 C 778.5 331.86 775.34 315.61 766.42 298.92 A 73.64 73.64 0 0 0 735.53 268.07 C 718.93 259.11 702.72 256 657.07 256 Z M 405.33 320 A 42.67 42.67 0 0 1 448 362.67 L 448 661.33 A 42.67 42.67 0 0 1 405.33 704 L 362.67 704 A 42.67 42.67 0 0 1 320 661.33 L 320 362.67 A 42.67 42.67 0 0 1 362.67 320 L 405.33 320 Z", 682.67, 0, 1.132),
        // 外框 + 左侧细竖条：侧栏收起
        ["侧栏收起"] = ("M 256 217.6 A 102.4 102.4 0 0 0 153.6 320 L 153.6 704 A 102.4 102.4 0 0 0 256 806.4 L 768 806.4 A 102.4 102.4 0 0 0 870.4 704 L 870.4 320 A 102.4 102.4 0 0 0 768 217.6 L 256 217.6 M 256 128 L 768 128 A 192 192 0 0 1 960 320 L 960 704 A 192 192 0 0 1 768 896 L 256 896 A 192 192 0 0 1 64 704 L 64 320 A 192 192 0 0 1 256 128 Z M 256 748.8 A 44.8 44.8 0 0 1 211.2 704 L 211.2 320 A 44.8 44.8 0 1 1 300.8 320 L 300.8 704 A 44.8 44.8 0 0 1 256 748.8 Z", 768.0, 0, 1.0),
        // 设置：六角螺母 + 中心环（用户提供的图标，1024 视图框，填充绘制）。Height = 内六角的高度 704（y 160–864），
        // 整个图形实际占 y 96–928；Ring = 六角环与中心环的线宽 64，渲染时补描边对齐线条图标的粗细。
        ["设置"] = ("M878.08 466.944l-129.3824-253.0816a98.8672 98.8672 0 0 0-88.064-53.8624H366.08c-36.864 0-70.656 20.48-87.6544 53.1456l-132.096 253.0816a98.8672 98.8672 0 0 0 0 91.5456l132.096 253.0816a98.8672 98.8672 0 0 0 87.6544 53.1456h294.5536c37.1712 0 71.168-20.7872 88.064-53.8624l129.3824-253.1328a98.8672 98.8672 0 0 0 0-90.0096z m-72.3968 372.3264a162.8672 162.8672 0 0 1-145.0496 88.7296H366.08a162.8672 162.8672 0 0 1-144.384-87.552l-132.096-253.0816a162.8672 162.8672 0 0 1 0-150.7328l132.096-253.1328a162.8672 162.8672 0 0 1 144.384-87.5008h294.5536c61.184 0 117.1968 34.304 145.0496 88.7296l129.3824 253.1328c23.808 46.592 23.808 101.7344 0 148.2752l-129.3824 253.1328z M512 697.6a185.6 185.6 0 1 1 0-371.2 185.6 185.6 0 0 1 0 371.2z m0-64a121.6 121.6 0 1 0 0-243.2 121.6 121.6 0 0 0 0 243.2z", 704.0, 64.0, 1.0),
        // 今天：靶心图标（用户提供，1024 视图框，填充绘制；外圈 + 四向刻度 + 中心圆点）
        ["定位"] = ("M472.96 71.04a8 8 0 0 1 8.064-8.064h64a8 8 0 0 1 8 8v77.184a366.144 366.144 0 0 1 323.712 322.816h75.264a8 8 0 0 1 8 8v64a8.064 8.064 0 0 1-8 8h-75.072a366.144 366.144 0 0 1-323.904 324.864v75.136a8 8 0 0 1-8 8h-64a8 8 0 0 1-8-8v-75.136a366.144 366.144 0 0 1-323.84-323.84H72A8 8 0 0 1 64 544v-64a8 8 0 0 1 8-8h77.184a366.144 366.144 0 0 1 323.84-323.84V70.976zM799.04 512a286.016 286.016 0 1 0-571.968 0 286.016 286.016 0 0 0 571.968 0z m-285.952 60.032a59.968 59.968 0 1 0 0-120 59.968 59.968 0 0 0 0 120z", 896.0, 0, 1.0),
    };

    /// <summary>线条图标（统一 24×24 视图框，所有图标共用同一坐标系，保证大小与基线一致）。</summary>
    public static Control Icon(string kind, Color color, double size = 15, double thickness = 1.6)
    {
        if (FilledIcons.TryGetValue(kind, out var filled))
        {
            var geometry = Geometry.Parse(filled.Data);
            var s = 17.0 / filled.Height; // 统一成 17 单位高，和导航图标的纵向占位一致
            var sx = s * filled.ScaleX;
            geometry.Transform = new MatrixTransform { Matrix = new Matrix(sx, 0, 0, s, 12 - 512 * sx, 12 - 512 * s) };
            var boxPx = Palette.F(size) * 1.32;
            var shape = new Path
            {
                Data = geometry,
                Fill = new SolidColorBrush(color),
                Stretch = Stretch.None,
                Width = 24,
                Height = 24,
            };
            // 线条图标的描边实际粗细 = thickness × 1.28 像素（与图标尺寸无关），换算到 24 视图框是
            // thickness × 1.28 × 24 / boxPx 个单位；实心图形的线宽（Ring）缩放后不足这个粗细时，
            // 补一圈同色描边把线条补齐（描边在几何变换之后施加，单位与 24 视图框一致）。
            // 只有声明了线宽（Ring > 0）的图标才补：Ring = 0 的图标（如侧栏展开/收起）就是按原始设计
            // 画的，加描边只会把它加粗变丑。
            var extra = filled.Ring > 0
                ? thickness * 1.28 * (24.0 / boxPx) - filled.Ring * s
                : 0;
            if (extra > 0.01)
            {
                shape.Stroke = new SolidColorBrush(color);
                shape.StrokeThickness = extra;
                shape.StrokeJoin = PenLineJoin.Round;
            }
            return new Viewbox
            {
                Width = boxPx,
                Height = boxPx,
                Stretch = Stretch.Uniform,
                Child = shape,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        // 「信息」：用户提供的问号圆环图标（1024 视口、填充路径，外圈 + 问号）。
        if (kind == "信息")
        {
            var boxPx = Palette.F(size) * 1.32;
            var icon = new Path
            {
                Data = Geometry.Parse(
                    "M931.84 513.536c0 228.864-185.856 414.72-414.72 414.72s-414.72-185.856-414.72-414.72 185.856-414.72 414.72-414.72 414.72 185.344 414.72 414.72z " +
                    "m-413.696-352.256c-188.416 0-353.792 165.376-353.792 353.28 0 195.584 158.208 353.792 353.792 353.792s353.792-158.208 353.792-353.792c0-186.88-163.328-353.28-353.792-353.28z " +
                    "M619.52 330.752c-23.552-24.064-58.368-38.912-96.768-38.912-43.008 0-78.848 17.92-104.448 48.128-23.04 26.112-34.816 62.464-34.816 104.448l53.248 0.512c0-29.184 8.192-52.736 21.504-69.632 14.336-19.968 34.304-30.208 64.512-30.208 25.088 0 45.056 6.656 58.88 20.992 13.312 13.312 20.48 31.744 20.48 55.808 0 16.896-6.144 32.256-17.92 47.616-3.584 4.608-9.728 9.728-20.48 21.504-32.256 29.696-52.224 51.712-60.416 69.632-7.168 14.848-11.264 30.208-11.264 52.736v13.824h51.712v-13.824c1.024-16.896 3.072-30.208 10.752-43.52 7.168-10.24 15.872-19.968 29.184-31.232 26.624-23.552 41.984-37.888 48.128-45.056 17.408-22.528 23.04-45.568 23.04-72.704 0-36.864-12.8-69.632-35.328-90.112z " +
                    "M519.68 668.672c-11.264 0-20.48 3.072-28.16 11.264-7.68 7.168-11.264 16.384-11.264 27.648s3.072 20.48 11.264 28.16c7.68 7.168 16.896 11.264 28.16 11.264s20.48-4.096 28.16-11.264 11.776-16.384 11.776-28.16c0-11.264-4.096-20.48-11.264-27.648-8.192-8.192-17.92-11.264-28.672-11.264z"),
                Fill = new SolidColorBrush(color),
                Stroke = null,
                Stretch = Stretch.Uniform,
                Width = 24,
                Height = 24,
            };
            return new Viewbox
            {
                Width = boxPx,
                Height = boxPx,
                Stretch = Stretch.Uniform,
                Child = icon,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        var data = kind switch
        {
            "日历" => "M6.5 5 H17.5 A2.5 2.5 0 0 1 20 7.5 V17.5 A2.5 2.5 0 0 1 17.5 20 H6.5 A2.5 2.5 0 0 1 4 17.5 V7.5 A2.5 2.5 0 0 1 6.5 5 Z M4 10 H20 M8 2.5 V7 M16 2.5 V7",
            "甘特" => "M3 6.5 H11 M3 12 H19 M3 17.5 H14",
            "回顾" => "M3.5 20 H20.5 M7 20 V12 M12 20 V6 M17 20 V15",
            "概览" => "M4 4 H10 V10 H4 Z M14 4 H20 V10 H14 Z M4 14 H10 V20 H4 Z M14 14 H20 V20 H14 Z",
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
            "日历展开" => "M6 5 H18 V20 H6 Z M6 9.5 H18",
            "子任务" => "M5 7 H15 M5 12 H15 M5 17 H11",
            "关" => "M6.5 6.5 L17.5 17.5 M17.5 6.5 L6.5 17.5",
            "提示" => "M12 3 A9 9 0 0 1 12 21 A9 9 0 0 1 12 3 Z M12 11 V16 M12 7.6 V8",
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
            BorderBrush = Palette.B(done ? Palette.Scheme : Palette.A(Palette.Text3, borderless ? 0.5 : 0.75)),
            Background = Palette.B(done ? Palette.Scheme : Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = "check",
        };
        if (done)
        {
            var tick = new Path
            {
                Data = Geometry.Parse("M4 9.5 L7.5 13 L14 5.5"),
                Stroke = Palette.B(Palette.OnScheme),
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
            Transitions = new Transitions
            {
                new BrushTransition { Property = TemplatedControl.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
            },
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
