p='src/DayBar/Views/Charts.cs'
s=open(p,encoding='utf-8').read()
helper = '''
    private static FormattedText Ft(string text, Color color, double size, FontWeight? weight = null)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal), size, Palette.B(color));
    }
'''
# insert helper just before BarChart class declaration (i.e. after GanttChart ends)
marker = "public class BarChart : Control"
i = s.index(marker)
# backtrack to the end of previous '}' line
j = s.rindex("\n}", 0, i)
s = s[:j+2] + helper + s[j+2:]
open(p,'w',encoding='utf-8').write(s)
print("ok")