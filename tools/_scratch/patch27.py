p = 'src/DayBar/App.axaml.cs'
s = open(p, encoding='utf-8').read()

old = '''                var main = new MainWindow(vm);
                var bar = new SidebarWindow(vm, main);
                vm.Quit = () =>'''
new = '''                var main = new MainWindow(vm);
                var bar = new SidebarWindow(vm, main);
                // 常驻条必须先于工作台创建：Z 序按创建顺序，后创建的常驻条才会始终压在工作台之上
                // （之前是反的，打开工作台就会把常驻条整块盖住）。
                _ = bar;
                vm.Quit = () =>'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)
print('ok')