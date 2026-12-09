using System;
using System.Collections.Generic;
using System.Globalization;

namespace DayBar.Services;

public class AppSettings
{
    public double FontScale { get; set; } = 1.0;
    public double SidebarOpacity { get; set; } = 0.72;
    public bool SidebarLocked { get; set; } = true;
    public int TextColorIndex { get; set; } = 0;
    public bool DarkTheme { get; set; }
    public bool SidebarCalendarMode { get; set; }
    public bool LeftNavCollapsed { get; set; }
    public double SidebarWidthTodo { get; set; }
    public double SidebarHeightTodo { get; set; }
    public double SidebarWidthCalendar { get; set; }
    public double SidebarHeightCalendar { get; set; }

    /// <summary>常驻条背后模糊强度（0–30，Windows 亚克力模糊半径）。</summary>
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
        SidebarCalendarMode = GetB(d, "sidebarCalendarMode", SidebarCalendarMode);
        LeftNavCollapsed = GetB(d, "leftNavCollapsed", LeftNavCollapsed);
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
        store.SaveSetting("fontScale", FontScale.ToString("0.##", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarOpacity", SidebarOpacity.ToString("0.##", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarLocked", SidebarLocked ? "1" : "0");
        store.SaveSetting("textColorIndex", TextColorIndex.ToString());
        store.SaveSetting("darkTheme", DarkTheme ? "1" : "0");
        store.SaveSetting("sidebarCalendarMode", SidebarCalendarMode ? "1" : "0");
        store.SaveSetting("leftNavCollapsed", LeftNavCollapsed ? "1" : "0");
        store.SaveSetting("sidebarWidthTodo", SidebarWidthTodo.ToString("0", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarHeightTodo", SidebarHeightTodo.ToString("0", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarWidthCalendar", SidebarWidthCalendar.ToString("0", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarHeightCalendar", SidebarHeightCalendar.ToString("0", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarBlur", SidebarBlur.ToString("0", CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarTintMode", SidebarTintMode.ToString(CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarRowGap", SidebarRowGap.ToString("0.##", CultureInfo.InvariantCulture));
        store.SaveSetting("remindEnabled", RemindEnabled ? "1" : "0");
        store.SaveSetting("sidebarX", SidebarX.ToString(CultureInfo.InvariantCulture));
        store.SaveSetting("sidebarY", SidebarY.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>把主题、字号、字体颜色套用到全局调色板（重建 UI 前调用）。</summary>
    public void Apply()
    {
        Palette.FontScale = FontScale;
        Palette.ApplyTheme(DarkTheme);
        var idx = Math.Clamp(TextColorIndex, 0, Palette.TextChoices.Length - 1);
        // 深色主题下默认用白字，避免黑字看不见
        if (DarkTheme && idx < 4) idx += 4;
        Palette.ApplyTextColor(Palette.TextChoices[idx]);
    }

    private static double GetD(Dictionary<string, string> d, string k, double f)
        => d.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : f;

    private static int GetI(Dictionary<string, string> d, string k, int f)
        => d.TryGetValue(k, out var v) && int.TryParse(v, out var r) ? r : f;

    private static bool GetB(Dictionary<string, string> d, string k, bool f)
        => d.TryGetValue(k, out var v) ? v == "1" : f;
}