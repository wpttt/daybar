using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DayBar.Agent;

namespace DayBar.Tests;

/// <summary>
/// agent 的 IPC 读循环（src/DayBar.Agent/AgentServer.cs）回归测试。
///
/// 原来的实现每轮都 <c>_socket.Receive(_buf)</c>（从偏移 0 收）并把 <c>_bufLen</c> 覆盖成 n，
/// 于是任何跨包的长行（&gt;8KB）都会被截成半行、命令永远解析失败。
/// 这里用真实的 Unix domain socket 跑一遍：长行必须被拼回来并正确应答，
/// 紧随其后的小行也不能丢。
/// </summary>
public class AgentIpcTests
{
    [Fact]
    public void Line_LargerThan_8KB_Is_Reassembled_And_The_Next_Line_Still_Arrives()
    {
        using var dir = new TempDirectory();
        var socketPath = dir.UnixSocketPath();

        using var server = new AgentServer(socketPath, req =>
        {
            var argLen = req.Args is { } args && args.TryGetProperty("pad", out var pad)
                ? pad.GetString()?.Length ?? 0
                : 0;
            return new IpcResponse
            {
                Ok = true,
                Data = JsonSerializer.SerializeToElement(new { cmd = req.Cmd, argLen }),
            };
        });
        server.Start();

        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        client.Connect(new UnixDomainSocketEndPoint(socketPath));
        client.SendTimeout = 5000;
        client.ReceiveTimeout = 5000;

        var pad = new string('x', 40_000);
        var big = $"{{\"id\":1,\"cmd\":\"big\",\"args\":{{\"pad\":\"{pad}\"}}}}";
        var small = "{\"id\":2,\"cmd\":\"small\",\"args\":{\"pad\":\"\"}}";
        Assert.True(big.Length > 8192, "用例必须超过原来的 8KB 缓冲");

        // 一次性发出两条行：长行必然被拆成多个 TCP/Unix 包
        SendAll(client, Encoding.UTF8.GetBytes(big + "\n" + small + "\n"));

        var replies = ReadLines(client, 2);
        Assert.Equal(2, replies.Count);

        using var r1 = JsonDocument.Parse(replies[0]);
        Assert.True(r1.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(1, r1.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("big", r1.RootElement.GetProperty("data").GetProperty("cmd").GetString());
        Assert.Equal(pad.Length, r1.RootElement.GetProperty("data").GetProperty("argLen").GetInt32());

        using var r2 = JsonDocument.Parse(replies[1]);
        Assert.True(r2.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(2, r2.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("small", r2.RootElement.GetProperty("data").GetProperty("cmd").GetString());
    }

    [Fact]
    public void Line_Split_Across_Two_Sends_Is_Reassembled()
    {
        using var dir = new TempDirectory();
        var socketPath = dir.UnixSocketPath();

        using var server = new AgentServer(socketPath, req =>
            new IpcResponse { Ok = true, Data = JsonSerializer.SerializeToElement(req.Cmd) });
        server.Start();

        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        client.Connect(new UnixDomainSocketEndPoint(socketPath));
        client.SendTimeout = 5000;
        client.ReceiveTimeout = 5000;

        var line = "{\"id\":7,\"cmd\":\"split\"}";
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        var half = bytes.Length / 2;
        SendAll(client, bytes[..half]);
        Thread.Sleep(50); // 让服务端先收到半个包
        SendAll(client, bytes[half..]);

        var replies = ReadLines(client, 1);
        var reply = Assert.Single(replies);
        using var doc = JsonDocument.Parse(reply);
        Assert.Equal(7, doc.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("split", doc.RootElement.GetProperty("data").GetString());
    }

    /// <summary>
    /// 关掉 agent 必须能及时返回。
    ///
    /// 原来的实现用同步 <c>_listener.Accept()</c>：.NET 在 Unix 上把同步 Accept 也走
    /// SocketAsyncEngine，于是 <c>Socket.Close()</c> 会等挂起的 accept 结束，
    /// 而 accept 只在**新连接到来**时才结束 —— Close 永远等不到，直接死锁。
    /// 症状：Dispose 挂住（测试里「跑着跑着卡死」，生产里「agent 退不出去」）。
    ///
    /// 这条测试盯的就是「Dispose 能在合理时间内返回」。
    /// </summary>
    [Fact]
    public void Dispose_Returns_Without_Waiting_For_A_New_Connection()
    {
        using var dir = new TempDirectory();
        var socketPath = dir.UnixSocketPath();

        var server = new AgentServer(socketPath, req => new IpcResponse { Ok = true });
        server.Start();

        // 连一个客户端上去，让 accept 循环有活干
        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        client.Connect(new UnixDomainSocketEndPoint(socketPath));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        server.Dispose();
        sw.Stop();

        // 没有新连接到来，Dispose 必须在 3 秒内返回（原来会永久阻塞）
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3),
            $"Dispose 耗时 {sw.ElapsedMilliseconds}ms，说明 accept 没能被取消");
    }

    private static void SendAll(Socket socket, byte[] data)
    {
        var sent = 0;
        while (sent < data.Length)
        {
            var n = socket.Send(data, sent, data.Length - sent, SocketFlags.None);
            Assert.True(n > 0, "socket 已关闭");
            sent += n;
        }
    }

    /// <summary>读到 count 个以 \n 结尾的行（不足则返回已读到的）。</summary>
    private static List<string> ReadLines(Socket socket, int count)
    {
        var lines = new List<string>();
        var buf = new byte[64 * 1024];
        var pending = new StringBuilder();
        while (lines.Count < count)
        {
            var n = socket.Receive(buf);
            if (n <= 0)
                break;
            pending.Append(Encoding.UTF8.GetString(buf, 0, n));
            var text = pending.ToString();
            pending.Clear();
            int idx;
            while ((idx = text.IndexOf('\n')) >= 0)
            {
                lines.Add(text[..idx]);
                text = text[(idx + 1)..];
            }
            pending.Append(text);
        }
        return lines;
    }
}
