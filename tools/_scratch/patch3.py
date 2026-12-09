p='src/DayBar/Views/Charts.cs'
s=open(p,encoding='utf-8').read()
helper = '''    private static FormattedText Ft(string text, Color color, double size, FontWeight? weight = null)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal), size, Palette.B(color));
    }
'''
s = s.replace("}\n" + helper + "\n\n/// <summary>每日完成柱状图", helper + "}\n\n/// <summary>每日完成柱状图")
open(p,'w',encoding='utf-8').write(s)
print(s[s.index("private static DateTime? BarEnd"):s.index("public class BarChart")])