using System;
using System.IO;

namespace DayBar.Services;

public static class Log
{
    private const long MaxLogBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    /// <summary>日志目录跟着数据目录走：不在安装根目录里，覆盖安装/卸载都不会把日志抹掉。</summary>
    public static string DirPath => AppPaths.DefaultDataDir;

    public static string FilePath => Path.Combine(DirPath, "error.log");

    public static void Err(string where, Exception ex)
    {
        Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
    }

    public static void Info(string text)
    {
        Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
    }

    private static void Append(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DirPath);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length >= MaxLogBytes)
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                File.AppendAllText(FilePath, text);
            }
        }
        catch
        {
            // 记日志本身不能导致应用退出；只保留当前文件和一个滚动备份。
        }
    }
}
