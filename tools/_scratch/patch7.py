p='src/DayBar/Views/Charts.cs'
s=open(p,encoding='utf-8').read()
a='var mx = Math.Clamp(x + 2, 0, Math.Max(0, w - mft.Width - todayX));'
b='var mx = Math.Clamp(x + 2, 0, Math.Max(0, w - mft.Width));'
assert a in s
s=s.replace(a,b)
old='''            var sx = Math.Clamp(X(bs!.Value), 0, w - 6);
            var ex = Math.Clamp(X(be!.Value) + pxPerDay, sx + Math.Max(18, pxPerDay * 0.6), w);'''
new='''            var sx = Math.Clamp(X(bs!.Value), 0, Math.Max(0, w - 6));
            // 先算右端再回推左端，保证 clamp 的 min <= max（min>max 会抛异常，导致切到甘特视图时整体退出）
            var ex = Math.Clamp(X(be!.Value) + pxPerDay, Math.Min(sx + 6, w), w);
            sx = Math.Min(sx, Math.Max(0, ex - 14));'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)

p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()
a='var item = t;\n            tb.Tapped += async (_, e) => { e.Handled = true; await Edit(item); };'
if a not in s:
    print("WARN tb tap not found")
else:
    s=s.replace(a,'var item = t;\n            tb.Tapped += async (_, e) => { e.Handled = true; await EditDialog(item); };')
old='''    private async Task Edit(TaskItem? t, DateTime? date = null)
    {
        try
        {
            _menu.IsOpen = false;
        }
        catch { }
        var w = new TaskEditorWindow(_vm, t, date) { Icon = Icon };
        try { await w.ShowDialog<bool>(this); }
        catch (Exception ex) { Log.Err("EditDialog", ex); }
        Rebuild();
        KeepDown();
    }'''
new='''    /// <summary>打开编辑窗（常驻条是不激活窗口，弹窗先临时允许激活，关闭后恢复）。</summary>
    private async Task Edit(TaskItem? t, DateTime? date = null)
    {
        try
        {
            _menu.IsOpen = false;
            Win32.ClearNonActivating(this);
        }
        catch { }
        await EditDialog(t, date);
    }

    private async Task EditDialog(TaskItem? t, DateTime? date = null)
    {
        try
        {
            var w = new TaskEditorWindow(_vm, t, date) { Icon = Icon };
            await w.ShowDialog<bool>(this);
        }
        catch (Exception ex) { Log.Err("EditDialog", ex); }
        finally
        {
            try { Win32.MakeNonActivating(this); Win32.Sink(this); } catch { }
        }
        Rebuild();
        KeepDown();
    }'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)
print("ok")