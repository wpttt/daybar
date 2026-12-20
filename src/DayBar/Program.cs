using System;
using Avalonia;
using DayBar.Services;
using Velopack;

namespace DayBar;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack 安装器钩子：安装/更新/卸载时先执行钩子再退出，正常启动才走 Avalonia。
        //
        // ⚠️ 4.1.3 及更早把 daybar.db 放在安装根目录 %LOCALAPPDATA%\DayBar 里，覆盖安装时
        // 安装器把整个根目录改名成 DayBar.<随机> 作回滚目录、装完就删——数据跟着一起没了。
        // 现在数据在根目录之外的 DayBarData（见 AppPaths），但升级到这一版的那一刻旧库还在
        // 回滚目录里，必须抢在安装器删除之前救出来。钩子只搬一个 SQLite 文件，耗时可忽略。
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => { DataDirMigration.MigrateIfNeeded(); })
            .OnAfterUpdateFastCallback(_ => { DataDirMigration.MigrateIfNeeded(); })
            .Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
