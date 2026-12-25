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
            // 不走 ANGLE：发布产物据此剔除 av_libglesv2.dll（5.4MB）。优先系统 OpenGL（WGL）GPU 渲染，
            // 驱动不支持 OpenGL 4.0/3.2 的机器退回软件渲染；两种模式都不需要 ANGLE。
            .With(new Win32PlatformOptions
            {
                RenderingMode = new[] { Win32RenderingMode.Wgl, Win32RenderingMode.Software },
            })
            .LogToTrace();
}
