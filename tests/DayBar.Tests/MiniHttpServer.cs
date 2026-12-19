using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DayBar.Tests;

/// <summary>测试用极简 HTTP 服务器：基于原始 TCP 解析请求行/头部/定长请求体，
/// 转给内存处理器后逐请求关闭连接（HttpClient 会为下一请求新建连接，无需管理 keep-alive）。
/// 绑定 127.0.0.1 随机端口，无需 URL ACL/管理员权限。</summary>
/// <remarks>
/// ⚠️ 这里**必须用可取消的异步 accept**，不能用同步的 <c>AcceptSocket()</c>：
/// .NET 在 Unix 上把同步 Accept 也走 SocketAsyncEngine（共用 epoll），
/// 于是 <c>TcpListener.Stop()</c> 会等挂起的 accept 结束，
/// 而 accept 只在**新连接到来**时才结束 —— 永远等不到，Stop() 直接死锁。
/// 症状：测试跑着跑着卡死（dump 里能看到 CloseAsIs 在 SpinWait 等 accept）。
/// 这跟 4.0 起 agent 的 Dispose 死锁是同一类问题（那边修在 AgentServer.AcceptLoopAsync）。
/// 用 CancellationToken 让 accept 可被主动取消，Dispose 才收得干净。
/// </remarks>
internal sealed class MiniHttpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Func<string, string, string?, (int Status, string Json)> _handler;
    /// <summary>关闭信号：Dispose 时取消它，让挂在 accept 上的操作立刻返回。</summary>
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _acceptLoop;

    public MiniHttpServer(Func<string, string, string?, (int, string)> handler)
    {
        _handler = handler;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    /// <summary>客户端可直连的基础地址（无尾斜杠）。</summary>
    public string Url => $"http://127.0.0.1:{Port}";

    private async Task AcceptLoopAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptSocketAsync(_shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }

            // 每个连接一个**专属线程**，不占用线程池：
            // Serve 是阻塞式的（要读请求），占着池里的线程等请求会让池被拖垮，
            // 表现为别的测试莫名其妙地等不到线程。
            var t = new Thread(() => Serve(socket)) { IsBackground = true };
            t.Start();
        }
    }

    private void Serve(Socket socket)
    {
        try
        {
            socket.ReceiveTimeout = 10_000;
            using var stream = new NetworkStream(socket, ownsSocket: true);
            var buffer = new byte[16 * 1024];
            var received = new List<byte>();
            int headerEnd;
            while ((headerEnd = FindHeaderEnd(received)) < 0)
            {
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                    return;
                received.AddRange(buffer[..read]);
            }

            var headerText = Encoding.ASCII.GetString(received.ToArray(), 0, headerEnd);
            var lines = headerText.Split("\r\n");
            if (lines.Length == 0)
                return;
            var requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2)
                return;
            var method = requestLine[0];
            var target = requestLine[1];

            long contentLength = 0;
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon < 0)
                    continue;
                if (line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    long.TryParse(line[(colon + 1)..].Trim(), out contentLength);
            }

            var bodyStart = headerEnd + 4;
            var body = new List<byte>();
            if (received.Count > bodyStart)
                body.AddRange(received[bodyStart..]);
            while (body.Count < contentLength)
            {
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                    break;
                body.AddRange(buffer[..read]);
            }
            var bodyText = body.Count == 0 ? null
                : Encoding.UTF8.GetString(body.ToArray(), 0, (int)Math.Min(body.Count, contentLength));

            var (status, json) = _handler(method, target, bodyText);
            var payload = Encoding.UTF8.GetBytes(json);
            var head = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Status")}\r\n" +
                "Content-Type: application/json; charset=utf-8\r\n" +
                $"Content-Length: {payload.Length}\r\n" +
                "Connection: close\r\n\r\n");
            stream.Write(head, 0, head.Length);
            stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }
        catch
        {
            // 测试服务器：请求处理异常时直接断开连接，由具体测试断言暴露。
        }
        finally
        {
            try
            { socket.Close(); }
            catch { }
        }
    }

    private static int FindHeaderEnd(List<byte> data)
    {
        for (var i = 0; i + 3 < data.Count; i++)
        {
            if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
                return i;
        }
        return -1;
    }

    public void Dispose()
    {
        // ⚠️ 顺序：**先取消 accept，再关监听**。
        // 反过来（先 Stop）会死锁：.NET 在 Unix 上让 Close 等挂起的 accept 结束，
        // 而 accept 只在有新连接时才结束。
        try
        { _shutdown.Cancel(); }
        catch { }

        try
        { _acceptLoop?.Wait(TimeSpan.FromSeconds(2)); }
        catch { }

        try
        { _listener.Stop(); }
        catch { }

        try
        { _shutdown.Dispose(); }
        catch { }
    }
}
