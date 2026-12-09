import re
p='src/DayBar/Views/Ui.cs'
s=open(p,encoding='utf-8').read()
s=s.replace("        t.TextShadow = null;\n","")
open(p,'w',encoding='utf-8').write(s)

p='src/DayBar/Views/Charts.cs'
s=open(p,encoding='utf-8').read()
s=s.replace("new FormattedText(d.ToString(\"M月\"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,\n                    new Typeface(Ui.Font), Palette.F(9.5), Palette.B(Palette.Text2), FontWeight.SemiBold)",
            "Ft(d.ToString(\"M月\"), Palette.Text2, Palette.F(9.5), FontWeight.SemiBold)")
s=s.replace("new FormattedText(d.ToString(\"M/d\"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,\n                new Typeface(Ui.Font), Palette.F(9.5), Palette.B(Palette.Text3))",
            "Ft(d.ToString(\"M/d\"), Palette.Text3, Palette.F(9.5))")
s=s.replace("new FormattedText(\"今天 \" + DateTime.Today.ToString(\"M/d\"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,\n                new Typeface(Ui.Font), Palette.F(9.5), Palette.B(Palette.Red), FontWeight.SemiBold)",
            "Ft(\"今天 \" + DateTime.Today.ToString(\"M/d\"), Palette.Red, Palette.F(9.5), FontWeight.SemiBold)")
helper = '''
    private static FormattedText Ft(string text, Color color, double size, FontWeight? weight = null)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal), size, Palette.B(color));
    }
'''
idx = s.rstrip().rfind('}')
s = s[:idx] + helper + s[idx:]
open(p,'w',encoding='utf-8').write(s)

p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()
s=s.replace("isToday ? Palette.Accent : inMonth ? Palette.SidebarText2 : Palette.BA(Palette.SidebarText3, 0.8),",
            "isToday ? Palette.Accent : inMonth ? Palette.SidebarText2 : Palette.SidebarText3,")
s=s.replace('var st = new Grid { RowDefinitions = new RowDefinitions($"Auto,{Palette.F(WeekH)}*"), ClipToBounds = true };\n        st.RowDefinitions = new RowDefinitions("Auto,*");',
            'var st = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), ClipToBounds = true };')
open(p,'w',encoding='utf-8').write(s)
print("ok")