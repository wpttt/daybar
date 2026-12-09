p='src/DayBar/Views/MainWindow.cs'
s=open(p,encoding='utf-8').read()

# 1) 收起/展开图标：用舒适的「面板折叠」图标，放在侧栏底部
old_fold = '''        row.Children.Add(Ui.Icon(_collapsed ? "右" : "左", Palette.Text3, 14));
        if (!_collapsed) row.Children.Add(Ui.Txt("收起侧栏", 12, Palette.Text3));'''
new_fold = '''        row.Children.Add(Ui.Icon(_collapsed ? "展开" : "收起", Palette.Text3, 15, 1.5));
        if (!_collapsed) row.Children.Add(Ui.Txt("收起侧栏", 12, Palette.Text3));'''
assert old_fold in s
s = s.replace(old_fold, new_fold)

# 2) 左右切换：上月在左、下月在右
old_nav = '''        var prev = Ui.Btn("‹", () => { _monthOffset--; Render(); }, false, 14);
        var next = Ui.Btn("›", () => { _monthOffset++; Render(); }, false, 14);'''
new_nav = '''        var prev = Ui.Btn("‹", () => { _monthOffset--; Render(); }, false, 14);
        var next = Ui.Btn("›", () => { _monthOffset++; Render(); }, false, 14);
        ToolTip.SetTip(prev, "上个月");
        ToolTip.SetTip(next, "下个月");'''
assert old_nav in s
s = s.replace(old_nav, new_nav)

# 3) 日历格子：悬停反馈更明显，任务块悬停也有反馈；勾选不冒泡
old_cell = '''        cell.PointerEntered += (_, _) => cell.Background = Palette.BA(Palette.Accent, 0.13);
        cell.PointerExited += (_, _) => cell.Background = Palette.B(bg);'''
new_cell = '''        var baseBg = Palette.B(bg);
        cell.PointerEntered += (_, _) =>
        {
            cell.Background = Palette.BA(Palette.Accent, 0.16);
            cell.BorderThickness = new Thickness(1);
            cell.BorderBrush = Palette.BA(Palette.Accent, 0.55);
        };
        cell.PointerExited += (_, _) =>
        {
            cell.Background = baseBg;
            cell.BorderThickness = new Thickness(1);
            cell.BorderBrush = Palette.B(isToday ? Palette.Accent : Palette.Line);
        };'''
assert old_cell in s
s = s.replace(old_cell, new_cell)

old_chip = '''            var chipBg = chip.Background;
            chip.PointerEntered += (_, _) => chip.BorderThickness = new Thickness(1);
            chip.PointerExited += (_, _) => chip.BorderThickness = new Thickness(0);
            chip.BorderBrush = Palette.BA(Palette.Accent, 0.8);'''
new_chip = '''            chip.PointerEntered += (_, _) =>
            {
                chip.Background = Palette.BA(Palette.Accent, 0.20);
                chip.BorderThickness = new Thickness(1);
            };
            chip.PointerExited += (_, _) =>
            {
                chip.Background = Palette.B(t.IsDone ? Palette.GrayLight : Palette.CategoryLight(t.Category));
                chip.BorderThickness = new Thickness(0);
            };
            chip.BorderBrush = Palette.BA(Palette.Accent, 0.55);'''
assert old_chip in s
s = s.replace(old_chip, new_chip)

# 4) 全部视图：勾选框缩到 14px，点击行不再误开编辑窗
s = s.replace('''        var cb = Ui.Check(t.IsDone, _ => _vm.ToggleDone(t), 18);''',
              '''        var cb = Ui.Check(t.IsDone, _ => _vm.ToggleDone(t), 14);''')

old_rowclick = '''        row.PointerEntered += (_, _) => row.Background = Palette.BA(Palette.Accent, 0.06);
        row.PointerExited += (_, _) => row.Background = Palette.B(Palette.Card);
        title.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };
        date.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };
        chev.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };'''
new_rowclick = '''        row.PointerEntered += (_, _) =>
        {
            row.Background = Palette.BA(Palette.Accent, 0.07);
            chev.Foreground = Palette.B(Palette.Accent);
        };
        row.PointerExited += (_, _) =>
        {
            row.Background = Palette.B(Palette.Card);
            chev.Foreground = Palette.B(Palette.Text3);
        };
        // 点行任意位置（勾选框除外）都能打开编辑窗；勾选只切换完成状态
        async void Open(TaskItem item) { try { await OpenEditor(item); } catch { } }
        row.PointerReleased += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            if (Ui.IsInsideCheck(e.Source)) return;
            e.Handled = true;
            Open(t);
        };
        title.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };
        date.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };
        chev.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };'''
assert old_rowclick in s
s = s.replace(old_rowclick, new_rowclick)

# 5) 打开编辑窗加保护，任何异常都不再让程序整体退出
old_open = '''    private async System.Threading.Tasks.Task OpenEditor(TaskItem? t, DateTime? date = null)
    {
        var w = new TaskEditorWindow(_vm, t, date);
        await w.ShowDialog<bool>(this);
        Render();
    }'''
new_open = '''    private async System.Threading.Tasks.Task OpenEditor(TaskItem? t, DateTime? date = null)
    {
        try
        {
            var w = new TaskEditorWindow(_vm, t, date) { Icon = Icon };
            await w.ShowDialog<bool>(this);
        }
        catch (Exception ex) { Log.Err("OpenEditor", ex); }
        Render();
    }'''
assert old_open in s
s = s.replace(old_open, new_open)

open(p,'w',encoding='utf-8').write(s)
print("ok")