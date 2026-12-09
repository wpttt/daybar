import re
p='src/DayBar/Views/MainWindow.cs'
s=open(p,encoding='utf-8').read()
old='''            Open(t);
        };'''
new='''            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("RowDebug", new Exception("row release"));
            Open(t);
        };'''
assert s.count(old)==1
s=s.replace(old,new)
old2='''            MarkTap(box, e);
            toggle(!done);'''
new2='''            MarkTap(box, e);
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("RowDebug", new Exception("check tapped"));
            toggle(!done);'''
s=s.replace(old2,new2)
open(p,'w',encoding='utf-8').write(s)

p='src/DayBar/Views/Ui.cs'
s=open(p,encoding='utf-8').read()
s=s.replace('''        box.Tapped += (_, e) =>
        {
            e.Handled = true;
            MarkTap(box, e);''','''        box.Tapped += (_, e) =>
        {
            e.Handled = true;
            MarkTap(box, e);''')
open(p,'w',encoding='utf-8').write(s)
print('ok')