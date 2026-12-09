p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()
old='''        row.PointerEntered += (_, _) => row.Background = Palette.BA(Palette.Text3, 0.16);
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerReleased += (_, e) =>
        {
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("MenuDebug", new Exception($"row release btn={e.InitialPressMouseButton}"));
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            EditFromMenu(act);
        };'''
new='''        row.PointerEntered += (_, _) => row.Background = Palette.BA(Palette.Text3, 0.16);
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        // Tapped 比 PointerReleased 可靠：不依赖指针焦点，也不会被「鼠标已在别处按下」影响
        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            EditFromMenu(act);
        };
        // Tapped 偶尔会被 Popup 的轻触关闭吞掉时兜底（同一轮只执行一次）
        row.PointerReleased += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            if (Ui.WithinMs(row, 220)) return;
            e.Handled = true;
            EditFromMenu(act);
        };'''
assert old in s
s=s.replace(old,new)
# EditFromMenu 去重：防止同一次点击触发两次
old2='''    private void EditFromMenu(Action act)
    {
        try
        {'''
new2='''    private DateTime _menuActionAt = DateTime.MinValue;

    private void EditFromMenu(Action act)
    {
        var now = DateTime.UtcNow;
        if ((now - _menuActionAt).TotalMilliseconds < 200) return;
        _menuActionAt = now;
        try
        {'''
assert old2 in s
s=s.replace(old2,new2)
open(p,'w',encoding='utf-8').write(s)
print('ok')