using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace DayBar.Services;

/// <summary>
/// 把旧安装目录里的数据库搬到新数据目录（<see cref="AppPaths.DefaultDataDir"/>）。
///
/// 为什么需要：4.1.3 及更早把 <c>daybar.db</c> 放在 Velopack 安装根目录
/// <c>%LOCALAPPDATA%\DayBar</c> 里，覆盖安装时安装器把整个根目录改名成
/// <c>DayBar.&lt;随机&gt;</c> 作回滚目录，装完就删——数据跟着一起没了。
///
/// 两条触发路径：
///   · **安装/更新钩子**（Program.cs 的 FastCallback）：安装器正要删回滚目录，
///     必须抢在它前面把库救出来；此时新根目录里没有库。
///   · **正常启动**（Store 构造）：从旧根目录或残留的回滚目录里搬。
///
/// 铁律：新数据目录**已经有库就绝不覆盖**。搬迁用 <c>VACUUM INTO</c> 生成一致快照，
/// 不依赖源库的 <c>-journal</c>/<c>-wal</c> 旁路文件，源库正被别的进程占用时也只是失败、不会搬半截。
/// 任何失败都不阻塞启动（最坏情况是新目录建新库），但一定会记进 error.log。
/// </summary>
public static class DataDirMigration
{
    /// <summary>按真实环境搬迁；返回是否真的搬了库。</summary>
    public static bool MigrateIfNeeded()
        => MigrateIfNeeded(AppPaths.LocalAppData, AppPaths.DefaultDataDir);

    /// <param name="parentDir">安装根目录所在的父目录（<c>%LOCALAPPDATA%</c>）。</param>
    /// <param name="targetDir">新数据目录。</param>
    public static bool MigrateIfNeeded(string parentDir, string targetDir)
    {
        try
        {
            var targetPath = Path.Combine(targetDir, AppPaths.DbFileName);
            // 新位置已有库：绝不覆盖（哪怕它比旧库新或旧，都以新位置为准）。
            if (File.Exists(targetPath))
                return false;

            // 1) 旧根目录（原地升级 / 开发机直接跑时库还在根目录里）。
            if (CopyDatabase(Path.Combine(parentDir, AppPaths.LegacyDirName, AppPaths.DbFileName), targetPath))
                return true;

            // 2) 回滚目录：安装器改名后、删除前（钩子里）或删除失败残留（下次启动）。
            //    按库里文件的修改时间从新到旧试，第一个能打开的算数。
            foreach (var dir in RollbackDirs(parentDir))
            {
                if (CopyDatabase(Path.Combine(dir, AppPaths.DbFileName), targetPath))
                    return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            // 迁移失败不阻塞启动：新目录照常建新库，旧文件原样留在原处。
            Log.Err("DataDirMigration", ex);
            return false;
        }
    }

    /// <summary>枚举 <c>DayBar.&lt;随机&gt;</c> 回滚目录，库里文件越新的越靠前。</summary>
    private static IEnumerable<string> RollbackDirs(string parentDir)
    {
        if (!Directory.Exists(parentDir))
            return Array.Empty<string>();

        var prefix = AppPaths.LegacyDirName + ".";
        var candidates = Directory.EnumerateDirectories(parentDir)
            .Where(d => Path.GetFileName(d).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return candidates
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, AppPaths.DbFileName)))
            .ToList();
    }

    /// <summary>把 sourcePath 里的库搬成 targetPath；源不是库、源不存在、目标已存在都返回 false。</summary>
    private static bool CopyDatabase(string sourcePath, string targetPath)
    {
        if (PathsEqual(sourcePath, targetPath) || !File.Exists(sourcePath))
            return false;

        if (!HasSqliteHeader(sourcePath))
        {
            Log.Info($"数据目录迁移：跳过 {sourcePath}（不是 SQLite 库文件）。");
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        if (File.Exists(targetPath))
            return false;

        var tempPath = targetPath + ".migrating-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            // Pooling=false：必须当场关掉源文件句柄，否则连接池会让安装器删不掉回滚目录。
            var connectionString = new SqliteConnectionStringBuilder { DataSource = sourcePath, Pooling = false }.ToString();
            using (var source = new SqliteConnection(connectionString))
            {
                source.Open();
                using (var pragma = source.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA busy_timeout=5000";
                    pragma.ExecuteNonQuery();
                }
                using var vacuum = source.CreateCommand();
                vacuum.CommandText = "VACUUM INTO '" + tempPath.Replace("'", "''") + "';";
                vacuum.ExecuteNonQuery();
            }
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // SQLITE_CORRUPT / SQLITE_NOTADB
        {
            TryDelete(tempPath);
            KeepUnreadableCopy(sourcePath, targetPath, ex);
            return false;
        }
        catch (Exception ex)
        {
            // 源库被占用/打不开：这次不搬，留着下次启动再试。
            TryDelete(tempPath);
            Log.Err("DataDirMigration", ex);
            return false;
        }

        try
        {
            // overwrite:false —— 两个进程同时迁移时后到的直接放弃，绝不覆盖已搬好的库。
            File.Move(tempPath, targetPath, overwrite: false);
        }
        catch (IOException)
        {
            TryDelete(tempPath);
            return false;
        }

        Log.Info($"数据目录迁移：{sourcePath} → {targetPath}");
        return true;
    }

    /// <summary>库损坏到打不开时，原样留一份到数据目录，用户仍可手工恢复。</summary>
    private static void KeepUnreadableCopy(string sourcePath, string targetPath, Exception ex)
    {
        Log.Err("DataDirMigration", ex);
        try
        {
            var dir = Path.GetDirectoryName(targetPath)!;
            var kept = Path.Combine(dir, $"{AppPaths.DbFileName}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}");
            File.Copy(sourcePath, kept, overwrite: false);
            Log.Info($"数据目录迁移：{sourcePath} 已损坏、无法作为 SQLite 库打开，原样保留到 {kept}，可手工恢复。");
        }
        catch (Exception copyEx)
        {
            Log.Err("DataDirMigration", copyEx);
        }
    }

    private static readonly byte[] SqliteHeader = "SQLite format 3\0"u8.ToArray();

    private static bool HasSqliteHeader(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> head = stackalloc byte[16];
            return fs.Read(head) == 16 && head.SequenceEqual(SqliteHeader);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool PathsEqual(string a, string b) => string.Equals(
        Path.GetFullPath(a),
        Path.GetFullPath(b),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException) { /* 残留的临时文件不影响正确性 */ }
    }
}
