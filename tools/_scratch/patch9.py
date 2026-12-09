p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()

# 1) 菜单里执行动作时统一允许激活（NOACTIVATE 窗口无法激活主窗，ShowDialog 也会因此失败）
old='''    private void EditFromMenu(Action act)
    {
        try
        {
            _menu.IsOpen = false;
            Dispatcher.UIThread.Post(() =>
            {
                try { act(); }
                catch (Exception ex) { Log.Err("MenuAction", ex); }
            }, DispatcherPriority.Background);
        }
        catch (Exception ex) { Log.Err("MenuClose", ex); }
    }'''
new='''    private void EditFromMenu(Action act)
    {
        try
        {
            _menu.IsOpen = false;
            // 常驻条是「不激活」窗口，如果不能让出激活权，主窗/对话框无法被激活；
            // 菜单动作都发生在点击之后的下一帧，这里临时恢复可激活，动作结束后再恢复。
            try { Win32.ClearNonActivating(this); } catch { }
            Dispatcher.UIThread.Post(() =>
            {
                try { act(); }
                catch (Exception ex) { Log.Err("MenuAction", ex); }
                finally
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        try { Win32.MakeNonActivating(this); Win32.Sink(this); } catch { }
                    }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Background);
        }
        catch (Exception ex) { Log.Err("MenuClose", ex); }
    }'''
assert old in s
s=s.replace(old,new)

# 2) 悬停气泡 + 手型光标（NOACTIVATE 窗口下 ToolTip 需要显式给 timings 才稳定）
old='''        if (Locked) return;
            if (!e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return;
            _dragging = true;
            _dragStart = e.GetPosition(this);'''
if old not in s:
    print("drag marker missing")

# 3) 点击任务标题/日期不打开对话框时（理论上不会），保证至少能看到提示
open(p,'w',encoding='utf-8').write(s)
print("ok")