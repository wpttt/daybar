p='src/DayBar/Views/MainWindow.cs'
s=open(p,encoding='utf-8').read()
old='''        Closing += (_, e) =>
        {
            if (_allowClose) return;'''
new='''        // 工作台永远在常驻条之上（常驻条会被压到最底层）
        Topmost = true;
        Closing += (_, e) =>
        {
            if (_allowClose) return;'''
assert old in s
s=s.replace(old,new,1)
open(p,'w',encoding='utf-8').write(s)
print('ok')