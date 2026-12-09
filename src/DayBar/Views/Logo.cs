using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using DayBar.Services;

namespace DayBar.Views;

public static class Logo
{
    public static Bitmap Bitmap { get; }
    public static WindowIcon Icon { get; }

    /// <summary>嵌入资源是位图，大尺寸显示时圆角会出现台阶（锯齿）。这里给工作台的 logo 做一个抗锯齿的圆角裁切。</summary>
    private static Border? _rounded;

    static Logo()
    {
        using var s = typeof(Logo).Assembly.GetManifestResourceStream("DayBar.Assets.logo.png");
        Bitmap = new Bitmap(s!);
        Icon = new WindowIcon(Bitmap);
    }

    /// <summary>带平滑圆角的 logo（用于工作台侧栏）。</summary>
    public static Control Rounded(double size)
    {
        var img = new Image
        {
            Source = Bitmap,
            Width = Palette.F(size),
            Height = Palette.F(size),
            Stretch = Stretch.UniformToFill,
        };
        return new Border
        {
            Width = Palette.F(size),
            Height = Palette.F(size),
            CornerRadius = new CornerRadius(Palette.F(size) * 0.26),
            ClipToBounds = true,
            Background = Palette.B(Palette.Card),
            Child = img,
        };
    }

    private static Avalonia.Controls.Shapes.Path Stroke(string data, Color c, double size, double thickness)
    {
        return new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Stroke = new ImmutableSolidColorBrush(c),
            StrokeThickness = thickness,
            StrokeJoin = PenLineJoin.Round,
            StrokeLineCap = PenLineCap.Round,
            Fill = null,
            Stretch = Stretch.Uniform,
            Width = Palette.F(size),
            Height = Palette.F(size),
        };
    }

    /// <summary>常驻条用的手绘简笔 logo：一个方框里的小日历 + 今日标记，线条与文字同色，没有贴纸感。</summary>
    public static Control Sketch(double size = 15, Color? color = null)
    {
        var c = color ?? Palette.SidebarText;
        var canvas = new Canvas { Width = Palette.F(size), Height = Palette.F(size), ClipToBounds = true };

        canvas.Children.Add(Stroke(
            "M4.2 3.6 H19.8 a1.6 1.6 0 0 1 1.6 1.6 V20 a1.6 1.6 0 0 1 -1.6 1.6 H4.2 a1.6 1.6 0 0 1 -1.6 -1.6 V5.2 a1.6 1.6 0 0 1 1.6 -1.6 Z M2.6 9 H21.4",
            c, size, 1.7));

        // 今天的小色块
        var dot = new Border
        {
            Width = Palette.F(size) * 0.30,
            Height = Palette.F(size) * 0.30,
            CornerRadius = new CornerRadius(Palette.F(size) * 0.08),
            Background = new SolidColorBrush(Palette.Accent),
        };
        Canvas.SetLeft(dot, Palette.F(size) * 0.32);
        Canvas.SetTop(dot, Palette.F(size) * 0.50);
        canvas.Children.Add(dot);
        return canvas;
    }

    /// <summary>加号（新建）。</summary>
    public static Control Plus(Color c, double size = 14)
    {
        var canvas = new Canvas { Width = Palette.F(size), Height = Palette.F(size), ClipToBounds = true };
        canvas.Children.Add(Stroke("M12 5 V19 M5 12 H19", c, size, 1.9));
        return canvas;
    }

    /// <summary>锁 / 开锁。</summary>
    public static Control Lock(bool unlocked, Color c, double size = 13)
    {
        var canvas = new Canvas { Width = Palette.F(size), Height = Palette.F(size), ClipToBounds = true };
        // 锁体
        canvas.Children.Add(Stroke("M6.2 11.2 H17.8 a1.2 1.2 0 0 1 1.2 1.2 V19.6 a1.2 1.2 0 0 1 -1.2 1.2 H6.2 a1.2 1.2 0 0 1 -1.2 -1.2 V12.4 a1.2 1.2 0 0 1 1.2 -1.2 Z", c, size, 1.7));
        // 锁梁：锁定时在正上方闭合，解锁时向右上敞开
        var shackle = unlocked
            ? "M8 11.2 V7.6 a4 4 0 0 1 7.6 -1.6"
            : "M8 11.2 V7.6 a4 4 0 0 1 8 0 V11.2";
        canvas.Children.Add(Stroke(shackle, c, size, 1.7));
        return canvas;
    }

    /// <summary>左右箭头。</summary>
    public static Control Arrow(bool right, Color c, double size = 12)
    {
        var canvas = new Canvas { Width = Palette.F(size), Height = Palette.F(size), ClipToBounds = true };
        canvas.Children.Add(Stroke(right ? "M9 5 L16 12 L9 19" : "M15 5 L8 12 L15 19", c, size, 1.8));
        return canvas;
    }
}