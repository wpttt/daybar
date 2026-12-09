p = 'src/DayBar/Models/TaskItem.cs'
s = open(p, encoding='utf-8-sig').read()
old = '''set { if (_isDone == value) return; _isDone = value; DoneAt = value ? DateTime.Now : null; OnPropertyChanged(); OnPropertyChanged(nameof(Progress)); }'''
assert old in s, 'pattern missing'
new = '''set { if (_isDone == value) return; _isDone = value; if (DoneAt == null && value) DoneAt = DateTime.Now; OnPropertyChanged(); OnPropertyChanged(nameof(Progress)); }'''
s = s.replace(old, new)
open(p, 'w', encoding='utf-8-it').write(s) if False else open(p, 'w', encoding='utf-8').write(s)
print('ok')