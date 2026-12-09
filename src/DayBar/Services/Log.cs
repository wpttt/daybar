using System;
using System.IO;

namespace DayBar.Services;

public static class Log
{
    private static readonly object Gate = new();

    public static string DirPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DayBar");

    public static string FilePath => Path.Combine(DirPath, "error.log");

    public static void Err(string where, Exception ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DirPath);
                File.AppendAllText(FilePath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch
        {
            // 记日志本身不能导致再崩一次
        }
    }

    public static void Info(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DirPath);
                File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
