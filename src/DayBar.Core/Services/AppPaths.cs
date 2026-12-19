using System;
using System.IO;

namespace DayBar.Services;

/// <summary>
/// 数据目录解析。
///
/// ⚠️ Windows 端的数据目录**必须放在 Velopack 安装根目录之外**。
///
/// 安装根目录是 <c>%LOCALAPPDATA%\DayBar</c>，而 4.1.3 及更早把 <c>daybar.db</c> 就放在这个
/// 根目录里。Velopack 覆盖安装（用户运行新版 Setup.exe 并选择「覆盖现有安装」）时，会把整个
/// 根目录改名成 <c>DayBar.&lt;随机&gt;</c> 作回滚目录，安装完成后直接删除——登录状态、任务、
/// 设置、备份全部一起消失（2026-12-20 线上事故）。现在数据放在 <c>%LOCALAPPDATA%\DayBarData</c>，
/// 安装、更新、卸载都碰不到它。
///
/// 其它平台（macOS 的 daybar-agent）没有 Velopack 安装目录，路径沿用旧值，行为不变。
/// </summary>
public static class AppPaths
{
    /// <summary>数据库文件名（数据目录内）。</summary>
    public const string DbFileName = "daybar.db";

    /// <summary>安装根目录名，也是旧版数据目录名。回滚目录形如 <c>DayBar.&lt;随机&gt;</c>。</summary>
    public const string LegacyDirName = "DayBar";

    /// <summary>Windows 上的新数据目录名：与安装根目录是兄弟目录，互不嵌套。</summary>
    public const string DataDirName = "DayBarData";

    public static string LocalAppData
        => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>旧数据目录：<c>%LOCALAPPDATA%\DayBar</c>（Windows 上即安装根目录）。</summary>
    public static string LegacyDataDir => Path.Combine(LocalAppData, LegacyDirName);

    /// <summary>默认数据目录。Windows 放在安装根目录之外；其它平台沿用旧路径。</summary>
    public static string DefaultDataDir => ResolveDefaultDataDir(LocalAppData, OperatingSystem.IsWindows());

    internal static string ResolveDefaultDataDir(string localAppData, bool isWindows)
        => Path.Combine(localAppData, isWindows ? DataDirName : LegacyDirName);
}
