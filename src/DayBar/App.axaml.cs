using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DayBar.Services;
using DayBar.Views;

namespace DayBar;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Log.Err("AppDomain", ex);
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Err("Task", e.Exception);
            e.SetObserved();
        };
        // 不再全局吞掉 UI 异常。具体异步命令由 Ui.Guard 记录并向用户反馈；
        // 未预期异常仍保持未处理，避免带着未知状态继续运行。
        Dispatcher.UIThread.UnhandledException += (_, e) => Log.Err("UI", e.Exception);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
            try
            {
                var store = new Store();
                // 主题落地回调由 UI 层注入：Core 不依赖 Avalonia，调色板怎么上色在这一侧决定。
                var vm = new MainViewModel(store, Palette.ApplySettings);
                if (Environment.GetEnvironmentVariable("DAYBAR_THEME") == "dark")
                    vm.Settings.DarkTheme = true;
                if (Environment.GetEnvironmentVariable("DAYBAR_THEME") == "light")
                    vm.Settings.DarkTheme = false;
                vm.Settings.Apply();

                if (Environment.GetEnvironmentVariable("DAYBAR_SIDEBAR_CAL") == "1")
                    vm.Settings.SidebarCalendarMode = true;

                // 4.0 云同步：启动即恢复会话（token 有效则进后台循环）；事件调度回 UI 线程。
                SyncService? sync = null;
                try
                {
                    sync = new SyncService(new SyncStore(store), store);
                    vm.Sync = sync;
                    sync.Events.DataChanged += () => Dispatcher.UIThread.Post(() =>
                    {
                        try
                        { vm.SyncReload(); }
                        catch (Exception ex) { Log.Err("SyncApply", ex); }
                    });
                    sync.Events.ConflictOccurred += (entity, id, reason) =>
                        Dispatcher.UIThread.Post(() => Log.Info($"sync conflict: {entity}/{id} ({reason})"));
                    sync.ResumeSession();
                }
                catch (Exception ex) { Log.Err("Sync", ex); }

                var main = new MainWindow(vm);
                var bar = new SidebarWindow(vm);

                // 常驻条菜单与托盘的统一入口：从「已关闭（Hide）」或「已最小化」状态恢复工作台。
                void RevealMain(string? view)
                {
                    try
                    {
                        if (view != null)
                            main.GoTo(view);
                        if (!main.IsVisible)
                            main.Show();
                        if (main.WindowState == Avalonia.Controls.WindowState.Minimized)
                            main.WindowState = Avalonia.Controls.WindowState.Normal;
                        main.Activate();
                    }
                    catch (Exception ex) { Log.Err("RevealMain", ex); }
                }

                vm.Quit = () =>
                {
                    try
                    { main.RequestQuit(); }
                    catch (Exception ex) { Log.Err("Quit", ex); }
                    desktop.Shutdown();
                };
                vm.RevealMain = () => RevealMain("日历");
                vm.RevealSettings = () => RevealMain("设置");

                // 快速录入窗：全局热键 / 托盘入口共用；单实例，关闭后置空。
                QuickAddWindow? quick = null;
                void OpenQuickAdd()
                {
                    try
                    {
                        if (quick != null && quick.IsVisible)
                        { quick.Activate(); return; }
                        quick = new QuickAddWindow(vm);
                        quick.Closed += (_, _) => quick = null;
                        quick.Show();
                        quick.Activate();
                    }
                    catch (Exception ex) { Log.Err("QuickAdd", ex); }
                }

                // 全局热键 Ctrl+Alt+D
                GlobalKeyHook? hotkey = null;
                try
                {
                    hotkey = new GlobalKeyHook(0x44);
                    hotkey.Triggered += () => Avalonia.Threading.Dispatcher.UIThread.Post(OpenQuickAdd);
                }
                catch (Exception ex) { Log.Err("Hotkey", ex); }

                // 任务提醒（到期弹右下角小卡；点标题可打开任务）
                ReminderService? reminder = null;
                try
                { reminder = new ReminderService(vm, main.OpenTaskFromOutside); }
                catch (Exception ex) { Log.Err("Reminder", ex); }

                // 系统托盘：常驻条「关闭桌面常驻」后仍可从托盘图标重新启用。
                try
                {
                    var trayMenu = new NativeMenu();
                    var openItem = new NativeMenuItem("打开工作台");
                    openItem.Click += (_, _) => RevealMain("日历");
                    var showBar = new NativeMenuItem("启用桌面常驻");
                    showBar.Click += (_, _) => bar.BarShow();
                    var quickItem = new NativeMenuItem("快速录入");
                    quickItem.Click += (_, _) => OpenQuickAdd();
                    var quitItem = new NativeMenuItem("退出 DayBar");
                    quitItem.Click += (_, _) => vm.Quit?.Invoke();
                    trayMenu.Add(openItem);
                    trayMenu.Add(quickItem);
                    trayMenu.Add(showBar);
                    trayMenu.Add(new NativeMenuItemSeparator());
                    trayMenu.Add(quitItem);
                    var tray = new TrayIcon
                    {
                        Icon = Logo.Icon,
                        ToolTipText = "DayBar 桌面日历",
                        Menu = trayMenu,
                    };
                    tray.Clicked += (_, _) => RevealMain(null);
                    TrayIcon.SetIcons(this, new TrayIcons { tray });
                }
                catch (Exception ex) { Log.Err("Tray", ex); }

                desktop.MainWindow = main;
                main.Show();
                bar.Show();

                if (Environment.GetEnvironmentVariable("DAYBAR_QUICKADD") == "1")
                    Avalonia.Threading.Dispatcher.UIThread.Post(OpenQuickAdd);

                desktop.ShutdownRequested += (_, _) =>
                {
                    try
                    { hotkey?.Dispose(); }
                    catch { }
                    try
                    { reminder?.Dispose(); }
                    catch { }
                    try
                    { sync?.Dispose(); }
                    catch { }
                };
            }
            catch (Exception ex)
            {
                Log.Err("Startup", ex);
                throw;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
