p = 'src/DayBar/Services/MainViewModel.cs'
s = open(p, encoding='utf-8').read()
old = '''    public void ToggleDone(TaskItem t)
    {
        Store.SetDone(t, !t.IsDone);
        Changed?.Invoke();
    }'''
new = '''    public void ToggleDone(TaskItem t)
    {
        var done = !t.IsDone;
        // 勾选时记下完成时刻：已完成列表按它倒序，回看时最近做完的排在最前
        t.DoneAt = done ? DateTime.Now : null;
        Store.SetDone(t, done);
        Changed?.Invoke();
    }'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)
print('vm ok')