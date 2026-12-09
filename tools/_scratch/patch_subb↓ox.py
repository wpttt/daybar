p = r"src\DayBar\Views\TaskEditorWindow.cs"
s = open(p, encoding="utf-8").read()

# 1) 空的子任务列表块不再显示（否则看起来像输入框却打不了字）
old = '''        var subBox = new Border
        {
            Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(72) },'''
new = '''        _subBox = new Border
        {
            IsVisible = false,
            Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(72) },'''
assert old in s
s = s.replace(old, new)

s = s.replace('        form.Children.Add(subBox);', '        form.Children.Add(_subBox);')

# 2) 字段声明
old_field = "    private readonly List<Subtask> _subs = new();"
new_field = "    private readonly List<Subtask> _subs = new();\n    private readonly Border _subBox;"
assert old_field in s
s = s.replace(old_field, new_field)

# 3) 增删子任务后刷新可见性
old_add = '''        _subs.Add(s);
        _subList.Children.Add(SubRow(s));
        _subInput.Text = "";'''
new_add = '''        _subs.Add(s);
        _subList.Children.Add(SubRow(s));
        _subInput.Text = "";
        _subBox.IsVisible = true;'''
assert old_add in s
s = s.replace(old_add, new_add)

old_del = '''        del.Click += (_, _) => { _subs.Remove(s); _subList.Children.Remove(g); };'''
new_del = '''        del.Click += (_, _) =>
        {
            _subs.Remove(s);
            _subList.Children.Remove(g);
            _subBox.IsVisible = _subs.Count > 0;
        };'''
assert old_del in s
s = s.replace(old_del, new_del)

# 4) 有存量子任务时打开就显示
old_init = '''        foreach (var s in _subs) _subList.Children.Add(SubRow(s));'''
new_init = '''        foreach (var s in _subs) _subList.Children.Add(SubRow(s));
        _subBox.IsVisible = _subs.Count > 0;'''
assert old_init in s
s = s.replace(old_init, new_init)

# 5) 输入框提示更明确
s = s.replace('Watermark = "添加子任务，回车确认"', 'Watermark = "输入子任务后回车（或点 + 添加）"')

open(p, "w", encoding="utf-8").write(s)
print("subbox patched")
