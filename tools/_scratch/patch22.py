p = 'src/DayBar/Views/SidebarWindow.cs'
s = open(p, encoding='utf-8').read()

# 1) 日历视图顶栏不再重复画 logo（左上是视图切换，和待办视图一致）
old_logo = '''        _top.Children.Clear();
        var logo = Logo.Sketch(15, Palette.SidebarText);
        logo.Margin = new Thickness(1, 0, 8, 0);
        logo.VerticalAlignment = VerticalAlignment.Center;
        _top.Children.Add(logo);
'''
assert old_logo in s
s = s.replace(old_logo, '''        _top.Children.Clear();
''')

# 2) 尺寸：字号变化时不再是“只加宽不减宽”（1.5× 时窗口会被撑到屏幕外），改为乘系数并限制在工作区内
old_cal = '''            w = Math.Clamp(sw / 3.0, 430, 900) + (s.FontScale - 1) * 200;
            var dayH = Math.Clamp(w / 7.0 * 1.02, 62, 118) * Math.Min(1.25, s.FontScale);'''
new_cal = '''            var f = Math.Clamp(s.FontScale, 0.85, 1.5);
            w = Math.Clamp(sw / 3.0, 430, 900) * (0.9 + 0.1 * f);
            var dayH = Math.Clamp(w / 7.0 * 1.02, 62, 118) * (0.88 + 0.12 * f);'''
assert old_cal in s
s = s.replace(old_cal, new_cal)

old_todo = '''            w = Math.Clamp(sw / 6.0, 300, 460) + (s.FontScale - 1) * 150;
            h = Math.Clamp(sh * 0.62, 420, sh * 0.94) + (s.FontScale - 1) * 90;'''
new_todo = '''            var f = Math.Clamp(s.FontScale, 0.85, 1.5);
            w = Math.Clamp(sw / 6.0, 300, 460) * (0.85 + 0.15 * f);
            h = Math.Clamp(sh * 0.62, 420, sh * 0.94) * (0.88 + 0.12 * f);'''
assert old_todo in s
s = s.replace(old_todo, new_todo)

# 3) 永不超出工作区（留 16 的安全边），并保证不超出拖动时的最小宽度
old_clamp = '''        // 永不超出工作区
        w = Math.Clamp(w, 260, sw - 24);
        h = Math.Clamp(h, 220, sh - 24);'''
new_clamp = '''        // 永不超出工作区：之前 1.5 倍字号时窗口会比屏幕还宽
        w = Math.Clamp(w, 260, Math.Max(260, sw - 16));
        h = Math.Clamp(h, 220, Math.Max(220, sh - 16));'''
assert old_clamp in s
s = s.replace(old_clamp, new_clamp)

open(p, 'w', encoding='utf-8').write(s)
print('ok')