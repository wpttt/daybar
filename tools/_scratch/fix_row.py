import io
p = r'src/DayBar/Views/MainWindow.cs'
s = io.open(p, encoding='utf-8-sig').read()
a = s
s = s.replace('Grid.SetColumn(exp, 1);', 'Grid.SetColumn(exp, 2);')
s = s.replace('Grid.SetColumn(title, 2);', 'Grid.SetColumn(title, 1);')
s = s.replace('Content = Ui.Txt(open ? "\u25be" : "\u25b8", 12, Palette.Text2),',
              'Content = Ui.Txt((open ? "\u25be " : "\u25b8 ") + t.Subtasks.Count, 11, Palette.Text2),')
s = s.replace('            ToolTip.SetTip(exp, open ? "\u6536\u8d77\u5b50\u4efb\u52a1" : ',
              '            exp.Margin = new Thickness(8, 0, 0, 0);\n            ToolTip.SetTip(exp, open ? "\u6536\u8d77\u5b50\u4efb\u52a1" : ')
io.open(p, 'w', encoding='utf-8').write(s)
print('changed', s != a)