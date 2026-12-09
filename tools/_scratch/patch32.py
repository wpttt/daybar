p = 'src/DayBar/Views/SidebarWindow.cs'
s = open(p, encoding='utf-8').read()

old = '''    /// <summary>把窗口压到桌面底层，并且不抢焦点。</summary>
    private void KeepDown()
    {
        if (_sinking) return;
        _sinking = true;
        try { Dispatcher.UIThread.Post(() => { try { Win32.Sink(this); } catch { } finally { _sinking = false; } }, DispatcherPriority.Background); }
        catch { _sinking = false; }
    }'''
new = '''    /// <summary>常驻条要一直浮在最上层：每 3 秒、以及任何位置/尺寸变化后重新声明置顶。</summary>
    private void KeepDown()
    {
        if (_sinking) return;
        _sinking = true;
        try { Dispatcher.UIThread.Post(() => { try { Topmost = true; } catch { } finally { _sinking = false; } }, DispatcherPriority.Background); }
        catch { _sinking = false; }
    }'''
assert old in s
s = s.replace(old, new)

old = '''        // 定期重新声明置顶：WIN+D、显示桌面等操作会清掉置顶状态
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            if (!IsVisible || Locked) return;
            KeepDown();
        };
        timer.Start();'''
new = '''        // 定期重新声明置顶：WIN+D、显示桌面、全屏应用等会清掉置顶状态（锁定状态下同样需要）
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            KeepDown();
        };
        timer.Start();'''
assert old in s
s = s.replace(old, new)

old = '''        PositionChanged += (_, _) => { if (Locked) KeepDown(); };'''
new = '''        PositionChanged += (_, _) => KeepDown();'''
assert old in s
s = s.replace(old, new)

old = '''            try { Win32.MakeNonActivating(this); Win32.Sink(this); } catch { }'''
new = '''            try { Win32.MakeNonActivating(this); Topmost = true; } catch { }'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)
print('ok')