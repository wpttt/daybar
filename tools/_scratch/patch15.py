p=r'src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()
old='''            Win32.MakeNonActivating(this);
            Win32.Sink(this);
            var level = _vm.Settings.SidebarOpacity < 0.99 ? 2 : 0;
            Win32.ApplyBlur(this, level, (int)_vm.Settings.SidebarBlur);'''
new='''            Win32.MakeNonActivating(this);
            // 常驻条永远压在最底层：不能置顶，也不进任务栏（否则会把主窗盖住）
            try { Topmost = false; } catch { }
            Win32.Sink(this);
            var level = _vm.Settings.SidebarOpacity < 0.99 ? 2 : 0;
            Win32.ApplyBlur(this, level, (int)_vm.Settings.SidebarBlur);'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)

p2=r'src/DayBar/Views/MainWindow.cs'
s=open(p2,encoding='utf-8').read()
import re
print(re.findall(r'.*Topmost.*', s)[:5])