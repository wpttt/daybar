using System;
using Avalonia.Media;

namespace DayBar.Services;

/// <summary>
/// 全局调色板。语义色与 macOS 版（Shared/Palette.swift）一一对应：每个令牌都有浅色/深色一对，
/// 主题切换时由 <see cref="ApplyTheme"/> 一次性换值；控件在构建时读取，所以外观变化要重建才会显示。
/// </summary>
public static class Palette
{
    // ── 与主题无关的浅色底（常驻条等场景仍在用）──
    public static readonly Color RedLight = Color.Parse("#FDECEC");
    public static readonly Color OrangeLight = Color.Parse("#FDF1E8");
    public static readonly Color GreenLight = Color.Parse("#E9F6EF");
    public static readonly Color PurpleLight = Color.Parse("#F0EDFE");
    public static readonly Color Dark = Color.Parse("#1C1F27");

    /// <summary>字体缩放倍率（设置页可调）。</summary>
    public static double FontScale = 1.0;
    public static bool IsDark;

    // ── 语义色（浅 / 深）──
    public static Color Accent { get; private set; } = Color.Parse("#4365F0");
    public static Color Red { get; private set; } = Color.Parse("#E24A4A");
    public static Color Orange { get; private set; } = Color.Parse("#F08A3C");
    public static Color Green { get; private set; } = Color.Parse("#2FA36B");
    public static Color Purple { get; private set; } = Color.Parse("#7A5AF8");

    // ── 配色方案（设置-外观）：沿用原「字体颜色」的 8 个色板 ──
    /// <summary>当前配色方案色（选中的色板颜色）：只用于选中/强调态（选中的选项、滑块、导航激活项、热力图、常驻条任务标题等）。</summary>
    public static Color Scheme { get; private set; } = Color.Parse("#4365F0");
    /// <summary>压在配色方案色上的文字/图标色（浅色方案上用深字，深色方案上用白字）。</summary>
    public static Color OnScheme { get; private set; } = Colors.White;
    /// <summary>页面/板块标题固定文字色：不随配色方案改变，始终跟随明暗主题。</summary>
    public static Color Title { get; private set; } = Color.Parse("#1C1F27");

    // ── 表面（浅 / 深）──
    public static Color Bg { get; private set; } = Color.Parse("#F6F7FA");
    public static Color Card { get; private set; } = Colors.White;
    public static Color Line { get; private set; } = Color.Parse("#E4E7EE");
    public static Color GrayLight { get; private set; } = Color.Parse("#EFF1F6");
    public static Color SidebarTint { get; private set; } = Color.Parse("#F7F8FD");
    public static Color AccentLight { get; private set; } = Color.Parse("#E9EDFE");
    public static Color Hover { get; private set; } = Color.Parse("#F0F2F7");

    // ── 字体颜色候选：与 macOS 的 Palette.textChoices 同名同序同色（每项都有浅/深一对）──
    public static readonly string[] TextChoiceNames =
    {
        "墨黑", "藏蓝", "朱红", "暖橙", "松绿", "黛紫", "中灰", "浅灰", "黄", "青", "粉", "棕",
    };

    // 存储索引保持与历史版本一致（旧配置里的 textColorIndex 不会因为重排换色）：
    // 0墨黑 1藏蓝 2朱红 3暖橙 4松绿 5黛紫 6中灰 7浅灰；新增颜色追加在末尾。
    // 界面展示顺序由实际色相决定，见 DisplayOrder。
    private static readonly (string Light, string Dark)[] _textChoices =
    {
        ("#1C1F27", "#F2F4FA"), // 0 墨黑
        ("#4365F0", "#6E8BFF"), // 1 藏蓝/蓝
        ("#E24A4A", "#FF6B6B"), // 2 朱红/红
        ("#F08A3C", "#FFA45C"), // 3 暖橙/橙
        ("#2FA36B", "#4FC98C"), // 4 松绿/绿
        ("#7A5AF8", "#9B83FF"), // 5 黛紫/紫
        ("#4A5163", "#A8AFC0"), // 6 中灰
        ("#8B92A4", "#767D91"), // 7 浅灰
        ("#EAB308", "#FACC15"), // 8 黄
        ("#14B8A6", "#2DD4BF"), // 9 青
        ("#EC4899", "#F472B6"), // 10 粉
        ("#92400E", "#C08552"), // 11 棕
    };

    // 设置页里圆饼的展示顺序（色相排列）：墨黑 / 红 / 橙 / 黄 / 绿 / 青 / 蓝 / 紫 / 粉 / 棕 / 中灰 / 浅灰。
    public static readonly int[] TextChoiceDisplayOrder = { 0, 2, 3, 8, 4, 9, 1, 5, 10, 11, 6, 7 };
    public static int TextChoiceCount => _textChoices.Length;

    /// <summary>第 index 个字体颜色候选（0 起）；dark 决定取深色对里的那一半。</summary>
    public static Color TextChoiceColor(int index, bool dark)
    {
        var i = Math.Clamp(index, 0, _textChoices.Length - 1);
        var pair = _textChoices[i];
        return Color.Parse(dark ? pair.Dark : pair.Light);
    }

    private static Color _text = Color.Parse("#1C1F27");
    private static Color _text2 = Color.Parse("#4A5163");
    private static Color _text3 = Color.Parse("#8B92A4");

    public static Color Text => _text;
    public static Color Text2 => _text2;
    public static Color Text3 => _text3;

    private static Color Text2For(bool dark) => Color.Parse(dark ? "#A8AFC0" : "#4A5163");
    private static Color Text3For(bool dark) => Color.Parse(dark ? "#767D91" : "#8B92A4");

    /// <summary>相对亮度（sRGB 线性化），用来给方案色挑选对比文字色。</summary>
    private static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    // ── 常驻条专用配色（可以独立于工作台，按桌面壁纸深浅选亮底/暗底）──
    public static bool SidebarDark { get; private set; }
    public static Color SidebarText { get; private set; } = Color.Parse("#1A1D24");
    public static Color SidebarText2 { get; private set; } = Color.Parse("#454B5C");
    public static Color SidebarText3 { get; private set; } = Color.Parse("#767D91");
    public static Color SidebarSurface { get; private set; } = Color.Parse("#F4F6FB");

    /// <param name="dark">常驻条是否为暗底（卡片用深色玻璃）。</param>
    /// <param name="textOverride">用户在设置里挑的配色方案颜色；null 表示自动。</param>
    public static void ApplySidebar(bool dark, Color? textOverride)
    {
        SidebarDark = dark;
        var t = textOverride ?? (dark ? Color.Parse("#F2F4FA") : Color.Parse("#1A1D24"));
        SidebarText = t;
        // 次级文字固定取默认色，不随配色方案染色；只有任务标题用 SidebarText。
        SidebarText2 = Text2For(dark);
        SidebarText3 = Text3For(dark);
        SidebarSurface = dark ? Color.Parse("#161A21") : Color.Parse("#F2F4FA");
    }

    /// <summary>常驻条分类标题色：与分类颜色同一色系的深色（暗底则提亮），不随配色方案变化。</summary>
    public static Color SidebarCategoryTitle(Color color, bool dark)
        => dark ? Blend(color, Colors.White, 0.22) : Blend(color, Colors.Black, 0.28);

    public static void ApplyTheme(bool dark)
    {
        IsDark = dark;
        if (dark)
        {
            Accent = Color.Parse("#6E8BFF");
            Red = Color.Parse("#FF6B6B");
            Orange = Color.Parse("#FFA45C");
            Green = Color.Parse("#4FC98C");
            Purple = Color.Parse("#9B83FF");
            Bg = Color.Parse("#1A1D24");
            Card = Color.Parse("#232830");
            Line = Color.Parse("#333845");
            GrayLight = Color.Parse("#2A2F3A");
            SidebarTint = Color.Parse("#12151B");
            AccentLight = Color.Parse("#2A3450");
            Hover = Color.Parse("#2E3440");
            Title = Color.Parse("#F2F4FA");
        }
        else
        {
            Accent = Color.Parse("#4365F0");
            Red = Color.Parse("#E24A4A");
            Orange = Color.Parse("#F08A3C");
            Green = Color.Parse("#2FA36B");
            Purple = Color.Parse("#7A5AF8");
            Bg = Color.Parse("#F6F7FA");
            Card = Colors.White;
            Line = Color.Parse("#E4E7EE");
            GrayLight = Color.Parse("#EFF1F6");
            SidebarTint = Color.Parse("#F7F8FD");
            AccentLight = Color.Parse("#E9EDFE");
            Hover = Color.Parse("#F0F2F7");
            Title = Color.Parse("#1C1F27");
        }
        _text = Color.Parse(dark ? "#F2F4FA" : "#1C1F27");
        _text2 = Text2For(dark);
        _text3 = Text3For(dark);
    }

    /// <summary>
    /// 设置配色方案色：只影响选中/强调状态（选中的选项、滑块、导航激活项等），
    /// 正文与次级文字不跟着配色变——它们只跟随明暗主题（见 <see cref="ApplyTheme"/>）。
    /// </summary>
    public static void ApplyTextColor(Color c)
    {
        Scheme = c;
        OnScheme = Luminance(c) > 0.30 ? Color.Parse("#1C1F27") : Colors.White;
    }

    /// <summary>按字号缩放。字号类保留一位小数。</summary>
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

    public static Color CategoryColor(string category) => CategoryColorFor(category, IsDark);

    public static Color CategoryColorFor(string category, bool dark) => category switch
    {
        "工作" => Color.Parse(dark ? "#5B8DEF" : "#2563EB"),
        "学习" => Color.Parse(dark ? "#F07A72" : "#D9534F"),
        "生活" => Color.Parse(dark ? "#3FC192" : "#0E9F6E"),
        "个人" => Color.Parse(dark ? "#FFA45C" : "#F08A3C"),
        _ => Text3For(dark),
    };

    public static Color CategoryLight(string category) => CategoryLightFor(category, IsDark);

    public static Color CategoryLightFor(string category, bool dark) => category switch
    {
        "工作" => Color.Parse(dark ? "#2A3450" : "#C6D9FF"),
        "学习" => Color.Parse(dark ? "#4A2A2A" : "#F5CAC6"),
        "生活" => Color.Parse(dark ? "#1E4237" : "#D3F0E4"),
        "个人" => Color.Parse(dark ? "#4A3722" : "#FBE7CE"),
        _ => Color.Parse(dark ? "#2A2F3A" : "#EFF1F6"),
    };

    public static Color PriorityColor(int p) => PriorityColorFor(p, IsDark);

    public static Color PriorityColorFor(int p, bool dark) => p switch
    {
        0 => dark ? Color.Parse("#FF6B6B") : Color.Parse("#E24A4A"),
        1 => Color.Parse(dark ? "#E8B45A" : "#D69A2D"),
        _ => Text3For(dark),
    };

    public static string PriorityLabel(int p) => TaskLabels.PriorityLabel(p);

    public static string[] Categories => TaskLabels.Categories;

    /// <summary>「跟随系统」时由 UI 层注入：当前系统是否处于深色外观。</summary>
    public static Func<bool> SystemDarkProbe = static () => false;

    /// <summary>把主题模式（system / light / dark）解析成实际是否深色。</summary>
    public static bool ResolveDark(string? themeMode) => themeMode switch
    {
        "light" => false,
        "dark" => true,
        _ => SystemDarkProbe(),
    };

    /// <summary>字号下限/上限：与常驻条（SidebarWindow）和 macOS 端 ThemeRuntime.fontScaleRange 对齐。</summary>
    public const double FontScaleMin = 0.85;
    public const double FontScaleMax = 1.5;

    private static double _appliedFontScale = -1;
    private static bool? _appliedDark;
    private static int _appliedTextIndex = int.MinValue;

    /// <summary>
    /// 把 AppSettings 套到调色板上。
    /// UI 层注入给 Core 的「主题落地回调」——Core 不认识 Avalonia 的 Color，
    /// 具体怎么上色由这一侧决定（见 DayBar.Core.Services.AppSettings.ThemeApplier）。
    /// </summary>
    public static void ApplySettings(AppSettings s)
    {
        // 旧版本可能存了越界字号（滑块范围或导入值），这里统一夹到合法区间。
        var scale = Math.Clamp(s.FontScale, FontScaleMin, FontScaleMax);
        var dark = ResolveDark(s.ThemeMode);
        var idx = Math.Clamp(s.TextColorIndex, 0, TextChoiceCount - 1);

        // 幂等：同步刷新、设置页重建都会再调一次；三项解析结果都没变就不重设整套语义色，避免整窗闪动。
        if (_appliedDark == dark && _appliedTextIndex == idx && Math.Abs(_appliedFontScale - scale) < 1e-6)
            return;

        FontScale = scale;
        ApplyTheme(dark);
        ApplyTextColor(TextChoiceColor(idx, dark));
        _appliedDark = dark;
        _appliedTextIndex = idx;
        _appliedFontScale = scale;
    }
}
