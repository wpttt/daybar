using System;
using Avalonia.Media;

namespace DayBar.Services;

public static class Palette
{
    public static readonly Color Accent = Color.Parse("#4365F0");
    public static readonly Color Red = Color.Parse("#E24A4A");
    public static readonly Color RedLight = Color.Parse("#FDECEC");
    public static readonly Color Orange = Color.Parse("#F08A3C");
    public static readonly Color OrangeLight = Color.Parse("#FDF1E8");
    public static readonly Color Green = Color.Parse("#2FA36B");
    public static readonly Color GreenLight = Color.Parse("#E9F6EF");
    public static readonly Color Purple = Color.Parse("#7A5AF8");
    public static readonly Color PurpleLight = Color.Parse("#F0EDFE");
    public static readonly Color Dark = Color.Parse("#1C1F27");

    /// <summary>字体缩放倍率（设置页可调）。</summary>
    public static double FontScale = 1.0;
    public static bool IsDark;

    // ── 主题相关（浅色 / 深色）──
    public static Color Bg { get; private set; } = Color.Parse("#F6F7FA");
    public static Color Card { get; private set; } = Colors.White;
    public static Color Line { get; private set; } = Color.Parse("#E4E7EE");
    public static Color GrayLight { get; private set; } = Color.Parse("#EFF1F6");
    public static Color SidebarTint { get; private set; } = Color.Parse("#F7F8FD");
    public static Color AccentLight { get; private set; } = Color.Parse("#E9EDFE");
    public static Color Hover { get; private set; } = Color.Parse("#F0F2F7");

    /// <summary>桌面与深色主题的字体颜色候选，前 4 个为深色系，后 4 个适合深色/半透明背景。</summary>
    public static readonly Color[] TextChoices =
    {
        Color.Parse("#1C1F27"), // 墨黑
        Color.Parse("#000000"), // 纯黑
        Color.Parse("#2B3A67"), // 藏蓝
        Color.Parse("#4A4038"), // 暖褐
        Colors.White,           // 纯白
        Color.Parse("#EAF0FF"), // 冷白
        Color.Parse("#EAF3E7"), // 浅绿白
        Color.Parse("#FFF0DC"), // 暖白
    };

    private static Color _text = TextChoices[0];
    private static Color _text2 = Color.Parse("#4A5163");
    private static Color _text3 = Color.Parse("#8B92A4");

    public static Color Text => _text;
    public static Color Text2 => _text2;
    public static Color Text3 => _text3;

    // ── 常驻条专用配色（可以独立于工作台，按桌面壁纸深浅选亮底/暗底）──
    public static bool SidebarDark { get; private set; }
    public static Color SidebarText { get; private set; } = Color.Parse("#1A1D24");
    public static Color SidebarText2 { get; private set; } = Color.Parse("#454B5C");
    public static Color SidebarText3 { get; private set; } = Color.Parse("#767D91");
    public static Color SidebarSurface { get; private set; } = Color.Parse("#F4F6FB");

    /// <param name="dark">常驻条是否为暗底（卡片用深色玻璃）。</param>
    /// <param name="textOverride">用户在设置里挑的字体颜色；null 表示自动。</param>
    public static void ApplySidebar(bool dark, Color? textOverride)
    {
        SidebarDark = dark;
        var t = textOverride ?? (dark ? Color.Parse("#F2F4FA") : Color.Parse("#1A1D24"));
        SidebarText = t;
        SidebarText2 = Blend(t, dark ? Color.Parse("#11141A") : Colors.White, dark ? 0.30 : 0.26);
        SidebarText3 = Blend(t, dark ? Color.Parse("#11141A") : Colors.White, dark ? 0.52 : 0.48);
        SidebarSurface = dark ? Color.Parse("#161A21") : Color.Parse("#F2F4FA");
    }

    public static void ApplyTheme(bool dark)
    {
        IsDark = dark;
        if (dark)
        {
            Bg = Color.Parse("#1A1D24");
            Card = Color.Parse("#232830");
            Line = Color.Parse("#333845");
            GrayLight = Color.Parse("#2A2F3A");
            SidebarTint = Color.Parse("#12151B");
            AccentLight = Color.Parse("#2A3450");
            Hover = Color.Parse("#2E3440");
        }
        else
        {
            Bg = Color.Parse("#F6F7FA");
            Card = Colors.White;
            Line = Color.Parse("#E4E7EE");
            GrayLight = Color.Parse("#EFF1F6");
            SidebarTint = Color.Parse("#F7F8FD");
            AccentLight = Color.Parse("#E9EDFE");
            Hover = Color.Parse("#F0F2F7");
        }
    }

    public static void ApplyTextColor(Color c)
    {
        _text = c;
        _text2 = Blend(c, Bg, IsDark ? 0.38 : 0.30);
        _text3 = Blend(c, Bg, IsDark ? 0.60 : 0.56);
    }

    /// <summary>按字号缩放。网格尺寸类数值四舍五入到 0.5，字号类保留一位小数，避免「滑块一格才动一次」。</summary>
    public static double F(double v) => Math.Round(v * FontScale, 1);

    public static Color Blend(Color a, Color b, double t)
        => Color.FromArgb(255,
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));

    public static Color WithAlpha(Color c, double a)
        => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

    public static Color A(Color c, double a) => WithAlpha(c, a);

    public static IBrush B(Color c) => new SolidColorBrush(c);

    public static IBrush BA(Color c, double alpha) => new SolidColorBrush(WithAlpha(c, alpha));

    public static Color CategoryColor(string category) => category switch
    {
        "工作" => Color.Parse("#2563EB"),
        "学习" => Color.Parse("#B02724"),
        "生活" => Color.Parse("#0E9F6E"),
        "个人" => Color.Parse("#F08A3C"),
        _ => Text3,
    };

    public static Color CategoryLight(string category) => category switch
    {
        "工作" => Color.Parse("#C6D9FF"),
        "学习" => Color.Parse("#F5CAC6"),
        "生活" => Color.Parse("#D3F0E4"),
        "个人" => Color.Parse("#FBE7CE"),
        _ => GrayLight,
    };

    public static Color PriorityColor(int p) => p switch { 0 => Red, 1 => Color.Parse("#D69A2D"), _ => Text3 };

    public static string PriorityLabel(int p) => TaskLabels.PriorityLabel(p);

    public static string[] Categories => TaskLabels.Categories;

    /// <summary>
    /// 把 AppSettings 套到调色板上。
    /// UI 层注入给 Core 的「主题落地回调」——Core 不认识 Avalonia 的 Color，
    /// 具体怎么上色由这一侧决定（见 DayBar.Core.Services.AppSettings.ThemeApplier）。
    /// </summary>
    public static void ApplySettings(AppSettings s)
    {
        FontScale = s.FontScale;
        ApplyTheme(s.DarkTheme);
        var idx = Math.Clamp(s.TextColorIndex, 0, TextChoices.Length - 1);
        // 深色主题下默认用白字，避免黑字看不见
        if (s.DarkTheme && idx < 4)
            idx += 4;
        ApplyTextColor(TextChoices[idx]);
    }
}
