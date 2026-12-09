p = 'src/DayBar/Models/TaskItem.cs'
try:
    s = open(p, encoding='utf-8').read()
except FileNotFoundError:
    import glob
    print(glob.glob('src/DayBar/**/*.cs', recursive=True))
    raise SystemExit

old = '''    public bool IsDone { get; set; }'''
assert old in s, 'IsDone not found'
new = '''    public bool IsDone { get; set; }

    /// <summary>完成时刻（勾选时写入；用于「已完成」按完成时间倒序，而不是按创建顺序）。</summary>
    public DateTime? DoneAt { get; set; }'''
s = s.replace(old, new, 1)
open(p, 'w', encoding='utf-8').write(s)
print('ok', p)