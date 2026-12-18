using Microsoft.Data.Sqlite;

namespace DayBar.Tests;

internal sealed class TempDirectory : IDisposable
{
    /// <summary>
    /// 临时目录名里只留 8 位十六进制。
    ///
    /// macOS 的 <c>sockaddr_un.sun_path</c> 只有 104 字节（实际可用 103），
    /// 而 <c>Path.GetTempPath()</c> 在 macOS 上返回的是
    /// <c>/var/folders/xx/yyyyyyyyyyyyyyyyyyyyyyyyyyyy/T/</c> 这种很长的路径。
    /// 再加上「DayBar.Tests/」+ 32 位 GUID + 「/agent.sock」就必然超限，
    /// 于是 <c>UnixDomainSocketEndPoint</c> 直接抛异常——
    /// 测试在 Windows/Linux 上是绿的，在 macOS 上必红，看起来像产品代码坏了。
    /// 用短的目录名把长度压下来（实测 76 字节，安全）。
    /// </summary>
    private static string ShortId() => Guid.NewGuid().ToString("N")[..8];

    public TempDirectory()
    {
        DirectoryPath = Path.Combine(Path.GetTempPath(), "DayBar.Tests", ShortId());
        Directory.CreateDirectory(DirectoryPath);
    }

    /// <summary>Unix domain socket 的路径长度上限（含结尾 NUL 的保守估计）。</summary>
    public const int UnixSocketPathMax = 100;

    /// <summary>
    /// 在本临时目录里放一个 Unix socket 的路径；路径过长时改用短临时根目录。
    ///
    /// macOS 的 sun_path 上限是 104 字节，Linux 是 108，但取 100 兼容两者。
    /// </summary>
    public string UnixSocketPath(string name = "agent.sock")
    {
        var direct = Path.Combine(DirectoryPath, name);
        if (direct.Length <= UnixSocketPathMax)
            return direct;

        // 太长：退回到 /tmp 下的短路径
        var shortRoot = Path.Combine(Path.GetTempPath().TrimEnd('/'), "db" + ShortId());
        Directory.CreateDirectory(shortRoot);
        _extraDirs.Add(shortRoot);
        return Path.Combine(shortRoot, name);
    }

    private readonly List<string> _extraDirs = new();

    public string DirectoryPath { get; }
    public string DatabasePath => Path.Combine(DirectoryPath, "daybar.db");

    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
        }.ToString());
        connection.Open();
        return connection;
    }

    public void Execute(string sql)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        File.AppendAllText("/tmp/probe-steps.log", "D: tempdir dispose " + DirectoryPath + "\n");
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DirectoryPath))
            Directory.Delete(DirectoryPath, recursive: true);
        File.AppendAllText("/tmp/probe-steps.log", "D: tempdir deleted\n");
        foreach (var d in _extraDirs)
        {
            try
            {
                if (Directory.Exists(d))
                    Directory.Delete(d, recursive: true);
            }
            catch (IOException) { /* 清理失败不影响测试结果 */ }
        }
    }
}
