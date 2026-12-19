using DayBar.Models;
using DayBar.Services;
using Microsoft.Data.Sqlite;

namespace DayBar.Tests;

/// <summary>
/// 数据目录迁移：4.1.3 及更早把 <c>daybar.db</c> 放在 Velopack 安装根目录
/// <c>%LOCALAPPDATA%\DayBar</c> 里，覆盖安装时安装器把整个根目录改名成
/// <c>DayBar.&lt;随机&gt;</c> 作回滚目录、装完就删——数据跟着一起没了。
/// 现在数据在根目录之外的 <c>DayBarData</c>，旧库靠这里的搬迁救回来。
/// </summary>
public sealed class DataDirMigrationTests
{
    [Fact]
    public void WindowsDataDir_IsOutsideTheInstallRoot()
    {
        var parent = Path.Combine(Path.GetTempPath(), "daybar-paths");
        var dataDir = AppPaths.ResolveDefaultDataDir(parent, isWindows: true);
        var installRoot = Path.Combine(parent, AppPaths.LegacyDirName);

        Assert.Equal(Path.Combine(parent, AppPaths.DataDirName), dataDir);
        // 不是安装根目录本身，也不嵌套在它里面（安装器删根目录时碰不到数据）。
        Assert.NotEqual(installRoot, dataDir);
        Assert.False(dataDir.StartsWith(installRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NonWindowsDataDir_KeepsTheLegacyPath()
    {
        var parent = Path.Combine(Path.GetTempPath(), "daybar-paths");
        Assert.Equal(
            Path.Combine(parent, AppPaths.LegacyDirName),
            AppPaths.ResolveDefaultDataDir(parent, isWindows: false));
    }

    [Fact]
    public void Migrate_MovesLegacyDatabase_WithTasksAndLoginState()
    {
        using var temp = new TempDirectory();
        var legacyDir = Path.Combine(temp.DirectoryPath, AppPaths.LegacyDirName);
        var dataDir = Path.Combine(temp.DirectoryPath, AppPaths.DataDirName);
        Directory.CreateDirectory(legacyDir);

        var legacyStore = new Store(legacyDir);
        legacyStore.InsertTask(new TaskItem { Title = "老任务" });
        var legacySync = new SyncStore(legacyStore);
        legacySync.SaveAccount(new SyncAccount { UserId = "u1", Email = "a@b.c", Token = "tok", ExpiresAt = 123 });
        legacySync.SaveCursor(42);
        // 模拟“旧进程已退出”：新版本是在新进程里搬库的，不能留着旧库的连接句柄。
        SqliteConnection.ClearAllPools();

        Assert.True(DataDirMigration.MigrateIfNeeded(temp.DirectoryPath, dataDir));

        var store = new Store(dataDir);
        Assert.False(store.IsFreshDatabase); // 搬来的库不是全新库：不能再灌一遍示例任务
        Assert.Equal("老任务", Assert.Single(store.LoadTasks()).Title);
        var sync = new SyncStore(store);
        Assert.Equal("u1", sync.LoadAccount()!.UserId);
        Assert.Equal("tok", sync.LoadAccount()!.Token);
        Assert.Equal(42, sync.LoadMeta().Cursor);

        // 迁移用的连接必须当场关掉（Pooling=false），否则安装器删不掉旧目录。
        var legacyDb = Path.Combine(legacyDir, AppPaths.DbFileName);
        File.Delete(legacyDb);
        Assert.False(File.Exists(legacyDb));
    }

    [Fact]
    public void Migrate_NeverOverwritesAnExistingDatabase()
    {
        using var temp = new TempDirectory();
        var legacyDir = Path.Combine(temp.DirectoryPath, AppPaths.LegacyDirName);
        var dataDir = Path.Combine(temp.DirectoryPath, AppPaths.DataDirName);
        WriteDatabase(legacyDir, "老任务");
        WriteDatabase(dataDir, "新任务");

        Assert.False(DataDirMigration.MigrateIfNeeded(temp.DirectoryPath, dataDir));
        Assert.Equal("新任务", Assert.Single(new Store(dataDir).LoadTasks()).Title);
    }

    [Fact]
    public void Migrate_IgnoresAFileThatIsNotADatabase()
    {
        using var temp = new TempDirectory();
        var legacyDir = Path.Combine(temp.DirectoryPath, AppPaths.LegacyDirName);
        var dataDir = Path.Combine(temp.DirectoryPath, AppPaths.DataDirName);
        Directory.CreateDirectory(legacyDir);
        File.WriteAllText(Path.Combine(legacyDir, AppPaths.DbFileName), "这不是数据库");

        Assert.False(DataDirMigration.MigrateIfNeeded(temp.DirectoryPath, dataDir));
        Assert.False(File.Exists(Path.Combine(dataDir, AppPaths.DbFileName)));
        // 迁移失败时连目标目录都不该留下垃圾文件。
        Assert.True(!Directory.Exists(dataDir) || Directory.GetFiles(dataDir).Length == 0);
    }

    [Fact]
    public void Migrate_KeepsAnUnreadableCopyForManualRecovery()
    {
        using var temp = new TempDirectory();
        var legacyDir = Path.Combine(temp.DirectoryPath, AppPaths.LegacyDirName);
        var dataDir = Path.Combine(temp.DirectoryPath, AppPaths.DataDirName);
        Directory.CreateDirectory(legacyDir);

        // SQLite 头是对的、其余全是垃圾：能过“是不是库”的检查，但打不开。
        var bytes = new byte[4096];
        "SQLite format 3\0"u8.CopyTo(bytes);
        bytes[16] = 0x10; // 页大小 4096
        bytes[17] = 0x00;
        File.WriteAllBytes(Path.Combine(legacyDir, AppPaths.DbFileName), bytes);

        Assert.False(DataDirMigration.MigrateIfNeeded(temp.DirectoryPath, dataDir));
        Assert.False(File.Exists(Path.Combine(dataDir, AppPaths.DbFileName)));
        var kept = Assert.Single(Directory.GetFiles(dataDir, AppPaths.DbFileName + ".unreadable-*"));
        Assert.Equal(bytes.Length, new FileInfo(kept).Length);
    }

    [Fact]
    public void Migrate_RecoversTheNewestRollbackDirectory()
    {
        using var temp = new TempDirectory();
        var parent = temp.DirectoryPath;
        var dataDir = Path.Combine(parent, AppPaths.DataDirName);
        // 覆盖安装后的现场：新根目录里没有库，旧根目录被改名成了 DayBar.<随机>。
        Directory.CreateDirectory(Path.Combine(parent, AppPaths.LegacyDirName));
        var older = Path.Combine(parent, "DayBar.older1");
        var newer = Path.Combine(parent, "DayBar.newer2");
        WriteDatabase(older, "旧回滚目录的库");
        WriteDatabase(newer, "新回滚目录的库");
        File.SetLastWriteTimeUtc(Path.Combine(older, AppPaths.DbFileName), DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(Path.Combine(newer, AppPaths.DbFileName), DateTime.UtcNow);

        Assert.True(DataDirMigration.MigrateIfNeeded(parent, dataDir));
        Assert.Equal("新回滚目录的库", Assert.Single(new Store(dataDir).LoadTasks()).Title);
    }

    [Fact]
    public void Migrate_PrefersTheInstallRootOverRollbackDirectories()
    {
        using var temp = new TempDirectory();
        var parent = temp.DirectoryPath;
        var dataDir = Path.Combine(parent, AppPaths.DataDirName);
        // 原地升级（根目录没被改名）：根目录里的才是正在用的库。
        WriteDatabase(Path.Combine(parent, AppPaths.LegacyDirName), "根目录的库");
        WriteDatabase(Path.Combine(parent, "DayBar.rollback"), "回滚目录的库");

        Assert.True(DataDirMigration.MigrateIfNeeded(parent, dataDir));
        Assert.Equal("根目录的库", Assert.Single(new Store(dataDir).LoadTasks()).Title);
    }

    [Fact]
    public void Migrate_IsANoOpWhenTheInstallRootIsTheDataDir()
    {
        // 非 Windows 平台默认数据目录就是旧目录：不能把自己搬给自己。
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.DirectoryPath, AppPaths.LegacyDirName);
        WriteDatabase(root, "现有任务");

        Assert.False(DataDirMigration.MigrateIfNeeded(temp.DirectoryPath, root));
        Assert.Equal("现有任务", Assert.Single(new Store(root).LoadTasks()).Title);
    }

    /// <summary>在 dir 里建一个只有一条任务的库，并确保没有连接池占着文件句柄。</summary>
    private static void WriteDatabase(string dir, string title)
    {
        Directory.CreateDirectory(dir);
        new Store(dir).InsertTask(new TaskItem { Title = title });
        SqliteConnection.ClearAllPools();
    }
}
