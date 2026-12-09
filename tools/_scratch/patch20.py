p='src/DayBar/Views/MainWindow.cs'
s=open(p,encoding='utf-8').read()
old='''            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("RowDebug", new Exception("row release"));
'''
assert old in s
s=s.replace(old,'')
old2='''            MarkTap(box, e);
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("RowDebug", new Exception("check tapped"));'''
assert old2 in s
s=s.replace(old2,'''            MarkTap(box, e);''')
open(p,'w',encoding='utf-8').write(s)
print('ok')