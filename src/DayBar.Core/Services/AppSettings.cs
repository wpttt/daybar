using System;
using System.Collections.Generic;
using System.Globalization;

namespace DayBar.Services;

public class AppSettings
{
    /// <summary>工作台默认字号倍率（1.10×）；已保存过 fontScale 的老用户沿用自己设置的值。</summary>
    public double FontScale { get; set; } = 1.10;
    public double SidebarOpacity { get; set; } = 0.72;
    public bool SidebarLocked { get; set; } = true;
    public int TextColorIndex { get; set; } = 0;
    public bool DarkTheme { get; set; }

    /// <summary>
    /// macOS 端的外观模式：system（跟随系统）/ light / dark。
    /// Windows 端仍用 DarkTheme 布尔量，两套并存互不影响。
    /// </summary>
    public string ThemeMode { get; set; } = "system";
    public bool SidebarCalendarMode { get; set; }
    public bool LeftNavCollapsed { get; set; }

    /// <summary>工作台左侧导航宽度（逻辑像素）。可拖拽范围与 macOS 版一致：168–220。</summary>
    public const double LeftNavWidthMin = 168;
    public const double LeftNavWidthMax = 220;
    public double LeftNavWidth { get; set; } = 176;
    public double SidebarWidthTodo { get; set; }
    public double SidebarHeightTodo { get; set; }
    public double SidebarWidthCalendar { get; set; }
    public double SidebarHeightCalendar { get; set; }

    /// <summary>常驻条背后模糊强度（0–100，0 为不模糊）。</summary>
    public double SidebarBlur { get; set; } = 0;
    /// <summary>用户手动拖出来的位置（-1 表示还没拖过，按默认右侧居中摆放）。</summary>
    /// <summary>常驻条卡片底色：0 = 跟随主题，1 = 亮底（浅色玻璃），2 = 暗底（深色玻璃）。</summary>
    public int SidebarTintMode { get; set; }
    /// <summary>常驻条任务列表的行间距（0–12 逻辑像素，默认 6）。</summary>
    public double SidebarRowGap { get; set; } = 6;
    public bool RemindEnabled { get; set; } = true;
    public int SidebarX { get; set; } = -1;
    public int SidebarY { get; set; } = -1;

    public void Load(Store store)
    {
        var d = store.LoadSettings();
        FontScale = GetD(d, "fontScale", FontScale);
        SidebarOpacity = GetD(d, "sidebarOpacity", SidebarOpacity);
        SidebarLocked = GetB(d, "sidebarLocked", SidebarLocked);
        TextColorIndex = GetI(d, "textColorIndex", TextColorIndex);
        DarkTheme = GetB(d, "darkTheme", DarkTheme);
        ThemeMode = GetS(d, "themeMode", ThemeMode);
        SidebarCalendarMode = GetB(d, "sidebarCalendarMode", SidebarCalendarMode);
        LeftNavCollapsed = GetB(d, "leftNavCollapsed", LeftNavCollapsed);
        LeftNavWidth = Math.Clamp(GetD(d, "leftNavWidth", LeftNavWidth), LeftNavWidthMin, LeftNavWidthMax);
        SidebarWidthTodo = GetD(d, "sidebarWidthTodo", SidebarWidthTodo);
        SidebarHeightTodo = GetD(d, "sidebarHeightTodo", SidebarHeightTodo);
        SidebarWidthCalendar = GetD(d, "sidebarWidthCalendar", SidebarWidthCalendar);
        SidebarHeightCalendar = GetD(d, "sidebarHeightCalendar", SidebarHeightCalendar);
        SidebarBlur = GetD(d, "sidebarBlur", SidebarBlur);
        SidebarTintMode = GetI(d, "sidebarTintMode", SidebarTintMode);
        SidebarRowGap = Math.Clamp(GetD(d, "sidebarRowGap", SidebarRowGap), 0, 12);
        RemindEnabled = GetB(d, "remindEnabled", RemindEnabled);
        SidebarX = GetI(d, "sidebarX", SidebarX);
        SidebarY = GetI(d, "sidebarY", SidebarY);
    }

    public void Save(Store store)
    {
        store.SaveSettings(new Dictionary<string, string>
        {
            ["fontScale"] = FontScale.ToString("0.##", CultureInfo.InvariantCulture),
            ["sidebarOpacity"] = SidebarOpacity.ToString("0.##", CultureInfo.InvariantCulture),
            ["sidebarLocked"] = SidebarLocked ? "1" : "0",
            ["textColorIndex"] = TextColorIndex.ToString(CultureInfo.InvariantCulture),
            ["darkTheme"] = DarkTheme ? "1" : "0",
            ["themeMode"] = ThemeMode,
            ["sidebarCalendarMode"] = SidebarCalendarMode ? "1" : "0",
            ["leftNavCollapsed"] = LeftNavCollapsed ? "1" : "0",
            ["leftNavWidth"] = LeftNavWidth.ToString("0.##", CultureInfo.InvariantCulture),
            ["sidebarWidthTodo"] = SidebarWidthTodo.ToString("0", CultureInfo.InvariantCulture),
            ["sidebarHeightTodo"] = SidebarHeightTodo.ToString("0", CultureInfo.InvariantCulture),
            ["sidebarWidthCalendar"] = SidebarWidthCalendar.ToString("0", CultureInfo.InvariantCulture),
            ["sidebarHeightCalendar"] = SidebarHeightCalendar.ToString("0", CultureInfo.InvariantCulture),
            ["sidebarBlur"] = SidebarBlur.ToString("0", CultureInfo.InvariantCulture),
            ["sidebarTintMode"] = SidebarTintMode.ToString(CultureInfo.InvariantCulture),
            ["sidebarRowGap"] = SidebarRowGap.ToString("0.##", CultureInfo.InvariantCulture),
            ["remindEnabled"] = RemindEnabled ? "1" : "0",
            ["sidebarX"] = SidebarX.ToString(CultureInfo.InvariantCulture),
            ["sidebarY"] = SidebarY.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>
    /// 主题落地回调，由 UI 层注入（把设置套到调色板上）。
    /// Core 不引用 Avalonia，因此这里只负责「通知」，具体怎么上色由 UI 决定；
    /// agent 这类无 UI 的宿主留空即可（它只需要设置的数据本身）。
    /// </summary>
    public Action<AppSettings>? ThemeApplier { get; set; }

    /// <summary>应用主题（转发给 UI 层注入的 ThemeApplier）。</summary>
    public void Apply() => ThemeApplier?.Invoke(this);

    private static double GetD(Dictionary<string, string> d, string k, double f)
        => d.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : f;

    private static int GetI(Dictionary<string, string> d, string k, int f)
        => d.TryGetValue(k, out var v) && int.TryParse(v, out var r) ? r : f;

    private static bool GetB(Dictionary<string, string> d, string k, bool f)
        => d.TryGetValue(k, out var v) ? v == "1" : f;

    private static string GetS(Dictionary<string, string> d, string k, string f)
        => d.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : f;
}
