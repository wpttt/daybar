using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using DayBar.Services;
using DayBar.Views;

namespace DayBar;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>当前系统外观是否为深色（「跟随系统」用）。</summary>
    private static bool SystemIsDark()
    {
        try
        {
            var values = Application.Current?.PlatformSettings?.GetColorValues();
            return values?.ThemeVariant == PlatformThemeVariant.Dark;
        }
        catch (Exception ex)
        {
            Log.Err("SystemTheme", ex);
            return false;
        }
    }

    /// <summary>
    /// 让 Fluent 控件（TextBox / ComboBox / CheckBox / Slider / DatePicker）跟着调色板走深浅色。
    /// App.axaml 里钉死的是 Light，这里按实际主题改写。
    /// </summary>
    private void ApplyChromeTheme()
    {
        try
        {
            var want = Palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            if (RequestedThemeVariant != want)
                RequestedThemeVariant = want;
        }
        catch (Exception ex) { Log.Err("ThemeVariant", ex); }
    }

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
                Palette.SystemDarkProbe = SystemIsDark;
                var vm = new MainViewModel(store, s =>
                {
                    Palette.ApplySettings(s);
                    ApplyChromeTheme();
                });
                var themeEnv = Environment.GetEnvironmentVariable("DAYBAR_THEME");
                if (themeEnv == "dark" || themeEnv == "light")
                {
                    vm.Settings.ThemeMode = themeEnv;
                }
                else if (vm.Settings.ThemeMode == "system" && vm.Settings.DarkTheme)
                {
                    // 旧版只有「深色」布尔量：一次性迁移成显式 dark，免得老用户被「跟随系统」翻回浅色。
                    vm.Settings.ThemeMode = "dark";
                    try
                    { vm.Settings.Save(store); }
                    catch (Exception ex) { Log.Err("ThemeMigrate", ex); }
                }
                vm.Settings.Apply();

                if (Environment.GetEnvironmentVariable("DAYBAR_SIDEBAR_CAL") == "1")
                    vm.Settings.SidebarCalendarMode = true;

                // 4.0 云同步：服务先建好，会话恢复延后到窗口出现后，避免网络/存储等待挡住首屏。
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
                }
                catch (Exception ex) { Log.Err("Sync", ex); }

                var main = new MainWindow(vm);
                SidebarWindow? bar = null;

                // 「跟随系统」时，系统外观一变就重新落地调色板与 Fluent 控件外观。
                try
                {
                    if (PlatformSettings is { } platformSettings)
                        platformSettings.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(() =>
                        {
                            try
                            {
                                if (vm.Settings.ThemeMode != "system")
                                    return;
                                vm.Settings.Apply();
                                vm.NotifySettings();
                            }
                            catch (Exception ex) { Log.Err("SystemTheme", ex); }
                        });
                }
                catch (Exception ex) { Log.Err("SystemTheme", ex); }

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
                vm.RevealMain = () => RevealMain("概览");
                vm.RevealCalendar = () => RevealMain("日历");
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

                vm.RevealQuickAdd = () => OpenQuickAdd();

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

                desktop.MainWindow = main;
                main.Show();

                // 首帧先只显示空壳；内容、常驻条、同步和托盘按 Background 队列依次补齐。
                // 这样窗口出现前不必等整页构建、Logo 解码和 SidebarWindow 构造。
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    { main.RenderNow(); }
                    catch (Exception ex) { Log.Err("Content", ex); }
                }, DispatcherPriority.Background);
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        bar = new SidebarWindow(vm);
                        bar.Show();
                    }
                    catch (Exception ex) { Log.Err("Sidebar", ex); }
                    try
                    { sync?.ResumeSession(); }
                    catch (Exception ex) { Log.Err("Sync", ex); }
                }, DispatcherPriority.Background);
                Dispatcher.UIThread.Post(() =>
                {
                    // 系统托盘：常驻条「关闭桌面常驻」后仍可从托盘图标重新启用。
                    try
                    {
                        var trayMenu = new NativeMenu();
                        var openItem = new NativeMenuItem("打开工作台");
                        openItem.Click += (_, _) => RevealMain("概览");
                        var calendarItem = new NativeMenuItem("打开日历");
                        calendarItem.Click += (_, _) => RevealMain("日历");
                        var showBar = new NativeMenuItem("启用桌面常驻");
                        showBar.Click += (_, _) => bar?.BarShow();
                        var quickItem = new NativeMenuItem("快速录入");
                        quickItem.Click += (_, _) => OpenQuickAdd();
                        var quitItem = new NativeMenuItem("退出 DayBar");
                        quitItem.Click += (_, _) => vm.Quit?.Invoke();
                        trayMenu.Add(openItem);
                        trayMenu.Add(calendarItem);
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
                }, DispatcherPriority.Background);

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
