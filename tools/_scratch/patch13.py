p=r'src/DayBar/Views/Ui.cs'
s=open(p,encoding='utf-8').read()
old='''    /// <summary>点击源是否落在勾选框内部（用于避免行点击误开编辑窗）。</summary>'''
new='''    [ThreadStatic] private static System.WeakReference<Control>? _lastTapOwner;
    [ThreadStatic] private static DateTime _lastTapAt;

    /// <summary>记录一次点击，供同一轮内 PointerReleased 兜底去重。</summary>
    public static void MarkTap(Control owner)
    {
        _lastTapOwner = new System.WeakReference<Control>(owner);
        _lastTapAt = DateTime.UtcNow;
    }

    /// <summary>同一控件在 ms 毫秒内已经处理过 Tapped。</summary>
    public static bool WithinMs(Control owner, int ms)
    {
        return _lastTapOwner != null && _lastTapOwner.TryGetTarget(out var c) && ReferenceEquals(c, owner)
               && (DateTime.UtcNow - _lastTapAt).TotalMilliseconds < ms;
    }

    /// <summary>点击源是否落在勾选框内部（用于避免行点击误开编辑窗）。</summary>'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)

p2=r'src/DayBar/Views/SidebarWindow.cs'
s=open(p2,encoding='utf-8').read()
old2='''        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            EditFromMenu(act);
        };'''
new2='''        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            Ui.MarkTap(row);
            EditFromMenu(act);
        };'''
assert old2 in s
s=s.replace(old2,new2)
open(p2,'w',encoding='utf-8').write(s)
print('ok')