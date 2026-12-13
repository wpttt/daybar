using System;
using System.IO;
using DayBar.Services;

namespace DayBar.Agent;

/// <summary>
/// agent 用到的路径。集中在一处，避免各处拼路径拼错。
/// </summary>
internal static class AgentPaths
{
    /// <summary>主 bundle id（与 macos/build.sh 中的 APP_ID 保持一致）。</summary>
    public const string AppBundleId = "top.daybar.app";

    /// <summary>小组件 bundle id。小组件沙盒后 HOME 被重定向到它的容器目录，
    /// 主程序写这里、小组件读这里，两边指向同一个文件。</summary>
    public const string WidgetBundleId = "top.daybar.app.widget";

    /// <summary>数据目录（默认 ~/Library/Application Support/DayBar）。</summary>
    /// <remarks>
    /// 可以用 <c>--data-dir</c> 覆盖（测试与多实例场景）。socket 与快照路径都跟着走，
    /// 否则会出现「库在 A 目录、socket 在 B 目录」的错位。
    /// </remarks>
    public static string DataDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "DayBar");

    /// <summary>Unix domain socket 路径。macOS 的 sockaddr_un.sun_path 上限 104 字节，
    /// 下面这条约 60 字节，安全。</summary>
    public static string SocketPath => Path.Combine(DataDir, "agent.sock");

    /// <summary>小组件容器内的共享目录（主程序写、小组件读）。
    /// 可用 <c>--widget-dir</c> 覆盖：测试时必须隔离，
    /// 否则多个 agent 实例会互相抢同一个命令文件（谁先轮询到谁执行）。</summary>
    public static string WidgetSharedDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Containers", WidgetBundleId, "Data",
        "Library", "Application Support", "DayBar");

    /// <summary>主程序写、小组件读的任务快照。</summary>
    public static string WidgetSnapshotPath => Path.Combine(WidgetSharedDir, "widget-snapshot.json");

    /// <summary>小组件写、agent 读并执行的命令文件。</summary>
    public static string WidgetCommandsPath => Path.Combine(WidgetSharedDir, "widget-commands.json");

    /// <summary>单实例锁文件。数据库只能有一个写入者，
    /// 所以主程序按需拉起与 LaunchAgent 自启必须互斥。</summary>
    public static string LockPath => Path.Combine(DataDir, "agent.lock");

    public static void EnsureDirs()
    {
        Directory.CreateDirectory(DataDir);
        try
        { Directory.CreateDirectory(WidgetSharedDir); }
        catch (Exception ex) { Log.Err("WidgetDir", ex); }
    }
}
