p = 'src/DayBar/Views/SidebarWindow.cs'
s = open(p, encoding='utf-8').read()

old = '''            // 常驻条永远压在最底层：不能置顶，也不进任务栏（否则会把主窗盖住）
            try { Topmost = false; } catch { }'''
new = '''            // 常驻条要浮在其他窗口之上：之前沉到最底层，结果被工作台/浏览器整块盖住（表现为"常驻条不见了"）
            try { Topmost = true; } catch { }'''
assert old in s
s = s.replace(old, new)

old = '''        // 定期确认仍在底层：别的程序新建窗口不会把我们顶上来'''
new = '''        // 定期重新声明置顶：WIN+D、显示桌面等操作会清掉置顶状态'''
assert old in s
s = s.replace(old, new)

old = '''        // 右下角同时是缩放手柄'''
new = '''        // 未锁定时右下角同时是缩放手柄'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)
print('ok')