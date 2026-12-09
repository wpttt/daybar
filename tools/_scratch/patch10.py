p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()

old='''            try { Win32.ClearNonActivating(this); } catch { }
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
            }, DispatcherPriority.Background);'''
new='''            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("MenuDebug", new Exception("menu action fired"));
            try { Win32.ClearNonActivating(this); } catch { }
            try
            {
                act();
                if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("MenuDebug", new Exception("menu action done"));
            }
            catch (Exception ex) { Log.Err("MenuAction", ex); }
            // 动作完成后再恢复「不抢焦点」，延后一帧避免和对话框/主窗激活打架
            Dispatcher.UIThread.Post(() =>
            {
                try { Win32.MakeNonActivating(this); Win32.Sink(this); } catch { }
                if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("MenuDebug", new Exception("menu restored"));
            }, DispatcherPriority.Background);'''
assert old in s
s=s.replace(old,new)

# Close 菜单项直接触发 PointerReleased 时也安全
old2='''        row.PointerReleased += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;'''
new2='''        row.PointerReleased += (_, e) =>
        {
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1") Log.Err("MenuDebug", new Exception($"row release btn={e.InitialPressMouseButton}"));
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;'''
assert old2 in s
s=s.replace(old2,new2)
open(p,'w',encoding='utf-8').write(s)
print("ok")