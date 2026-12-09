p='src/DayBar/Views/Ui.cs'
s=open(p,encoding='utf-8').read()
old='''    /// <summary>记录一次点击（使用事件时间戳，比当前时间更贴近真实点击）。</summary>
    public static void MarkTap(Control owner, PointerEventArgs e)
    {
        _lastTapOwner = new System.WeakReference<Control>(owner);
        _lastTapAt = e.GetTimeStamp().UtcTicks > 0 ? new DateTime(e.GetTimeStamp().UtcTicks, DateTimeKind.Utc) : DateTime.UtcNow;
    }
'''
new='''    /// <summary>记录一次点击（Tapped 与 PointerReleased 同一轮内到达，共用当前时间戳即可）。</summary>
    public static void MarkTap(Control owner, RoutedEventArgs e) => MarkTap(owner);
'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)
print('ok')