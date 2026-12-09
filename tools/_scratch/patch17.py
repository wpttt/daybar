p='src/DayBar/Views/Ui.cs'
s=open(p,encoding='utf-8').read()
old='''        box.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            toggle(!done);
        };
        return box;'''
new='''        // 用 Tapped（按下+抬起同一控件）切换，避免与父级行的 PointerReleased 抢事件，也避免拖动误触
        box.Tapped += (_, e) =>
        {
            e.Handled = true;
            MarkTap(box, e);
            toggle(!done);
        };
        return box;'''
assert old in s
s=s.replace(old,new)

old2='''    [ThreadStatic] private static System.WeakReference<Control>? _lastTapOwner;
    [ThreadStatic] private static DateTime _lastTapAt;

    /// <summary>记录一次点击，供同一轮内 PointerReleased 兜底去重。</summary>
    public static void MarkTap(Control owner)
    {
        _lastTapOwner = new System.WeakReference<Control>(owner);
        _lastTapAt = DateTime.UtcNow;
    }
'''
new2='''    [ThreadStatic] private static System.WeakReference<Control>? _lastTapOwner;
    [ThreadStatic] private static DateTime _lastTapAt;

    /// <summary>记录一次点击，供父级 PointerReleased 判断“这次点击已经被子控件消费”。</summary>
    public static void MarkTap(Control owner)
    {
        _lastTapOwner = new System.WeakReference<Control>(owner);
        _lastTapAt = DateTime.UtcNow;
    }

    /// <summary>记录一次点击（使用事件时间戳，比当前时间更贴近真实点击）。</summary>
    public static void MarkTap(Control owner, PointerEventArgs e)
    {
        _lastTapOwner = new System.WeakReference<Control>(owner);
        _lastTapAt = e.GetTimeStamp().UtcTicks > 0 ? new DateTime(e.GetTimeStamp().UtcTicks, DateTimeKind.Utc) : DateTime.UtcNow;
    }

    /// <summary>ms 毫秒内是否有子控件刚处理过点击（用于避免父级 PointerReleased 重复响应）。</summary>
    public static bool RecentTap(int ms) => _lastTapOwner != null && (DateTime.UtcNow - _lastTapAt).TotalMilliseconds < ms;
'''
assert old2 in s
s=s.replace(old2,new2)

old3='''    /// <summary>点击源是否落在勾选框内部（用于避免行点击误开编辑窗）。</summary>
    public static bool IsInsideCheck(object? source)
    {
        var cur = source as StyledElement;
        while (cur != null)
        {
            if (cur is Control c && (c.Tag as string) == "check") return true;
            cur = cur.Parent;
        }
        return false;
    }'''
new3='''    /// <summary>点击源是否落在勾选框内部（用于避免行点击误开编辑窗）。</summary>
    public static bool IsInsideCheck(object? source) => IsInsideTag(source, "check");

    /// <summary>点击源是否落在指定 Tag 的控件内部（例如行右侧的箭头/删除按钮）。</summary>
    public static bool IsInsideTag(object? source, string tag)
    {
        var cur = source as StyledElement;
        while (cur != null)
        {
            if (cur is Control c && c.Tag is string s && s == tag) return true;
            cur = cur.Parent;
        }
        return false;
    }'''
assert old3 in s
s=s.replace(old3,new3)
open(p,'w',encoding='utf-8').write(s)

p='src/DayBar/Views/MainWindow.cs'
s=open(p,encoding='utf-8').read()
old='''        row.PointerReleased += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            if (Ui.IsInsideCheck(e.Source)) return;
            e.Handled = true;
            Open(t);
        };'''
new='''        row.PointerReleased += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            if (Ui.IsInsideCheck(e.Source)) return;
            if (Ui.RecentTap(120)) return; // 勾选框等子控件已经处理过这次点击
            e.Handled = true;
            Open(t);
        };'''
assert old in s
s=s.replace(old,new)
old2='''        title.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };
        date.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };
        chev.Tapped += async (_, e) => { e.Handled = true; await OpenEditor(t); };'''
new2='''        foreach (var c in new[] { title, date, chev })
            c.Tapped += async (_, e) => { e.Handled = true; Ui.MarkTap(row); await OpenEditor(t); };'''
assert old2 in s
s=s.replace(old2,new2)
open(p,'w',encoding='utf-8').write(s)
print('ok')