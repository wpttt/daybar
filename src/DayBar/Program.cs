using System;
using Avalonia;
using Velopack;

namespace DayBar;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack 安装器钩子：安装/更新/卸载时先执行钩子再退出，正常启动才走 Avalonia。
        VelopackApp.Build().Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
