import io

p = r"src\DayBar\Views\TaskEditorWindow.cs"
s = open(p, encoding="utf-8").read()

s = s.replace(
    'var form = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 12, 6) };',
    'var form = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 10, 4) };',
)
s = s.replace('            Height = Palette.F(58),', '            Height = Palette.F(46),')
s = s.replace(
    '''        var two = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        var fc = Field("分类", _category);
        var p2 = Field("优先级", _priority);
        Grid.SetColumn(fc, 0);
        Grid.SetColumn(p2, 2);
        two.Children.Add(fc);
        two.Children.Add(p2);
        form.Children.Add(two);''',
    '''        _project = new TextBox { Watermark = "项目标签（可选）", FontSize = Palette.F(12), FontFamily = Ui.Font, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var two = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*,10,*") };
        var fc = Field("分类", _category);
        var p2 = Field("优先级", _priority);
        var pj = Field("项目", _project);
        Grid.SetColumn(fc, 0);
        Grid.SetColumn(p2, 2);
        Grid.SetColumn(pj, 4);
        two.Children.Add(fc);
        two.Children.Add(p2);
        two.Children.Add(pj);
        form.Children.Add(two);''',
)
s = s.replace(
    '''        _project = new TextBox { Watermark = "项目标签（可选，如：预算 / 交互）", FontSize = Palette.F(12), FontFamily = Ui.Font };
        form.Children.Add(Field("项目", _project));

''',
    "",
)
s = s.replace(
    '''        var softRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        softRow.Children.Add(_softOn);
        var sfd = Field("软期限", _softDate);
        sfd.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(sfd, 1);
        softRow.Children.Add(sfd);
        form.Children.Add(softRow);''',
    '''        var softRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        _softOn.VerticalAlignment = VerticalAlignment.Center;
        softRow.Children.Add(_softOn);
        Grid.SetColumn(_softDate, 1);
        _softDate.Margin = new Thickness(8, 0, 0, 0);
        softRow.Children.Add(_softDate);
        form.Children.Add(softRow);''',
)
s = s.replace(
    "Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(96) },",
    "Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(72) },",
)
open(p, "w", encoding="utf-8").write(s)
print("patched")
