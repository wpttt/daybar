p = r"src\DayBar\Views\TaskEditorWindow.cs"
s = open(p, encoding="utf-8").read()

old = '''        var subBox = new Border
        {
            Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(72) },'''
new = '''        _subBox = new Border
        {
            IsVisible = false,
            Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(72) },'''
assert old in s, "subBox decl"
s = s.replace(old, new)

s = s.replace("        form.Children.Add(subBox);", "        form.Children.Add(_subBox);")

old_field = "    private readonly List<Subtask> _subs = new();"
assert old_field in s, "field"
s = s.replace(old_field, "    private readonly List<Subtask> _subs = new();\n    private readonly Border _subBox;")

old_add = '''        _subs.Add(s);
        _subList.Children.Add(SubRow(s));
        _subInput.Text = "";'''
assert old_add in s, "add"
s = s.replace(old_add, '''        _subs.Add(s);
        _subList.Children.Add(SubRow(s));
        _subInput.Text = "";
        _subBox.IsVisible = true;''')

old_del = "        del.Click += (_, _) => { _subs.Remove(s); _subList.Children.Remove(g); };"
assert old_del in s, "del"
s = s.replace(old_del, '''        del.Click += (_, _) =>
        {
            _subs.Remove(s);
            _subList.Children.Remove(g);
            _subBox.IsVisible = _subs.Count > 0;
        };''')

old_init = "        foreach (var s in _subs) _subList.Children.Add(SubRow(s));"
assert old_init in s, "init"
s = s.replace(old_init, '''        foreach (var s in _subs) _subList.Children.Add(SubRow(s));
        _subBox.IsVisible = _subs.Count > 0;''')

s = s.replace('Watermark = "添加子任务，回车确认"', 'Watermark = "输入子任务后回车（或点 + 添加）"')
open(p, "w", encoding="utf-8").write(s)
print("subbox patched")
