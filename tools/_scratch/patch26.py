p = 'src/DayBar/Services/MainViewModel.cs'
s = open(p, encoding='utf-8').read()
old = '''    public IEnumerable<TaskItem> Done => Tasks.Where(t => t.IsDone);'''
new = '''    /// <summary>已完成：最近完成的排最前（没有完成时刻的老数据退回按创建时间）。</summary>
    public IEnumerable<TaskItem> Done => Tasks.Where(t => t.IsDone)
        .OrderByDescending(t => t.DoneAt ?? t.CreatedAt);'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)
print('ok')