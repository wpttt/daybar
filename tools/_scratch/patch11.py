p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()
old='''        var row = new Border
        {
            Child = g,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(Palette.F(9), Palette.F(6)),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };'''
new='''        var row = new Border
        {
            Child = g,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(Palette.F(9), Palette.F(6)),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            // 未命中测试也能收到指针事件：Popup 里悬停后第一次点击不会落空
            Background = Brushes.Transparent,
        };'''
assert old in s
found = old in s
if found:
    s = s.replace(old, old.replace('            Background = Brushes.Transparent,\n            Cursor = new Cursor(StandardCursorType.Hand),\n        };',
                                   '            Background = Brushes.Transparent,\n            Cursor = new Cursor(StandardCursorType.Hand),\n            // 透明底色也参与命中测试：Popup 内悬停后的第一次点击不会丢失\n        };'))

# 菜单打开时把焦点交给菜单窗口，确保第一次点击就落到 Popup 上
old2='''        _menu.IsOpen = false;
        _menu.IsOpen = true;
    }'''
new2='''        _menu.IsOpen = false;
        _menu.IsOpen = true;
        // 不激活的常驻窗没有键盘/指针焦点，Popup 打开后主动把焦点送进去
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _menu.Focus();
                if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1")
                    Log.Err("MenuDebug", new Exception($"isOpen={_menu.IsOpen} focus={FocusManager?.GetFocusedElement()?.GetType().Name}"));
            }
            catch (Exception ex) { Log.Err("MenuFocus", ex); }
        }, DispatcherPriority.Background);
    }'''
assert old2 in s
s=s.replace(old2,new2)
open(p,'w',encoding='utf-8').write(s)
print("ok")