p='src/DayBar/App.axaml.cs'
s=open(p,encoding='utf-8').read()

old='''        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Err("Task", e.Exception);
            e.SetObserved();
        };'''
new='''        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Err("Task", e.Exception);
            e.SetObserved();
        };
        // UI 线程上的异常一律记录后吞掉：之前从常驻条右键菜单打开工作台/设置会出现整体退出
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Err("UI", e.Exception);
            e.Handled = true;
        };'''
assert old in s
s=s.replace(old,new)

# 启动后不要再 Activate 常驻条（会把桌面小部件抢到前台/焦点）
s=s.replace('''                main.Show();
                bar.Show();
                bar.Activate();''','''                main.Show();
                bar.Show();''')
open(p,'w',encoding='utf-8').write(s)
print("ok")