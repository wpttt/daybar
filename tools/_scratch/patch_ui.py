p = r"src\DayBar\Views\Ui.cs"
s = open(p, encoding="utf-8").read()

old_head = '''    public static Control Icon(string kind, Color color, double size = 15, double thickness = 1.6)
    {
        var data = kind switch
        {'''
new_head = '''    public static Control Icon(string kind, Color color, double size = 15, double thickness = 1.6)
    {
        // 齿轮用系统自带图标字体：一个干净的实心齿轮，比自己拼线条更简洁
        if (kind == "设置")
        {
            return new TextBlock
            {
                Text = "\\uE713",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = Palette.F(size) * 1.16,
                Foreground = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        var data = kind switch
        {'''
assert old_head in s
s = s.replace(old_head, new_head)

s = s.replace('            "设置" => GearData(),\n', '')

old_gear = '''    /// <summary>简单的齿轮：中心圆 + 8 根短齿，够识别又不花。</summary>
    private static string GearData() =>
        "M9.4 12 a2.6 2.6 0 1 0 5.2 0 a2.6 2.6 0 1 0 -5.2 0 Z " +
        "M12 4.2 V6.4 M12 17.6 V19.8 M4.2 12 H6.4 M17.6 12 H19.8 " +
        "M6.5 6.5 L8.1 8.1 M15.9 15.9 L17.5 17.5 M17.5 6.5 L15.9 8.1 M8.1 15.9 L6.5 17.5";

'''
assert old_gear in s
s = s.replace(old_gear, '')

if "using Avalonia.Media;" not in s:
    s = s.replace("using Avalonia.Media;\n", "")
open(p, "w", encoding="utf-8").write(s)
print("ui patched")
