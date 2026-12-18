using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using DayBar.Services;

namespace DayBar.Agent;

/// <summary>
/// Unix domain socket 服务端：给 SwiftUI 主程序提供命令接口，并把事件广播给所有已连接的客户端。
///
/// 协议是「一行一个 JSON」：请求 → 响应一一对应（按 id 匹配），
/// 事件（tasks.changed 等）不带 id，单向推给所有客户端。
/// </summary>
internal sealed class AgentServer : IDisposable
{
    private readonly Socket _listener;
    private readonly List<Client> _clients = new();
    private readonly object _gate = new();
    private readonly Func<IpcRequest, IpcResponse> _dispatch;
    /// <summary>关闭信号：Dispose 时取消它，让挂在 accept 上的操作立刻返回。</summary>
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _acceptLoop;
    private volatile bool _running = true;

    /// <summary>有客户端连上来时回调（用来把「刚广播过、但那时还没连上」的事件补给它）。</summary>
    public Action<Client>? OnClientConnected;

    public AgentServer(string socketPath, Func<IpcRequest, IpcResponse> dispatch)
    {
        _dispatch = dispatch;

        // 上次异常退出可能留下 socket 文件，bind 前先清掉
        if (File.Exists(socketPath))
        {
            try
            { File.Delete(socketPath); }
            catch (Exception ex) { Log.Err("SocketCleanup", ex); }
        }

        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        _listener.Listen(16);

        // 同机其他用户不该能连上 agent（它能读写全部任务与同步凭据）：
        // 把 socket 文件权限收到 0600。Windows 没有 Unix 权限位，进程本身在用户会话里，跳过。
        if (!OperatingSystem.IsWindows())
        {
            try
            { File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
            catch (Exception ex) { Log.Err("SocketChmod", ex); }
        }
    }

    public void Start()
    {
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>
    /// 接受连接的循环。
    ///
    /// ⚠️ 这里必须用**可取消的异步 accept**，不能用同步的 <c>_listener.Accept()</c>：
    /// .NET 在 Unix 上把同步 Accept 也走 SocketAsyncEngine（共用 epoll），
    /// 于是 <c>Socket.Close()</c> 会等挂起的 accept 结束，
    /// 而 accept 只在**新连接到来**时才结束 —— Close 永远等不到，直接死锁。
    /// 症状：Dispose 挂住（测试里表现为跑着跑着卡死），
    /// 生产里表现为 agent 进程退不出去、赖在后台不走。
    /// 用 CancellationToken 让 accept 可被主动取消，Dispose 才收得干净。
    /// </summary>
    private async Task AcceptLoopAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                var socket = await _listener.AcceptAsync(_shutdown.Token).ConfigureAwait(false);
                var client = new Client(socket, this);
                lock (_gate)
                { _clients.Add(client); }
                client.Start();
                try
                { OnClientConnected?.Invoke(client); }
                catch (Exception ex) { Log.Err("ClientConnected", ex); }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.Interrupted || ex.SocketErrorCode == SocketError.OperationAborted)
            {
                continue;
            }
            catch (Exception ex)
            {
                if (_shutdown.IsCancellationRequested)
                    break;
                Log.Err("Accept", ex);
                try { await Task.Delay(300).ConfigureAwait(false); } catch { }
            }
        }
    }

    /// <summary>给所有已连接客户端广播一个事件。</summary>
    public void Broadcast(string eventName, object? payload = null)
    {
        var framed = Frame(eventName, payload);
        lock (_gate)
        {
            foreach (var c in _clients)
                c.Send(framed);
        }
    }

    /// <summary>只发给一个客户端（补发用：不能重发给已经收到过的那些）。</summary>
    public void SendTo(Client target, string eventName, object? payload = null)
        => target.Send(Frame(eventName, payload));

    private static byte[] Frame(string eventName, object? payload)
    {
        byte[] line;
        if (payload is null)
        {
            line = IpcJson.Encode(new IpcResponse { Ok = true, Event = eventName });
        }
        else
        {
            // 需要同时带 data，用字典手工拼，避免为 payload 再开一个 DTO 层级
            var dict = new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["event"] = eventName,
                ["data"] = payload,
            };
            line = IpcJson.Encode(dict);
        }
        var framed = new byte[line.Length + 1];
        Buffer.BlockCopy(line, 0, framed, 0, line.Length);
        framed[^1] = 0x0A;
        return framed;
    }

    private void Remove(Client c)
    {
        lock (_gate)
        { _clients.Remove(c); }
    }

    public void Dispose()
    {
        _running = false;

        // ⚠️ 顺序：**先取消 accept，再关 socket**。
        // 反过来（先 Close）会死锁：.NET 在 Unix 上让 Close 等挂起的 accept 结束，
        // 而 accept 只在有新连接时才结束（见 AcceptLoopAsync 的注释）。
        try
        { _shutdown.Cancel(); }
        catch { }

        // 给 accept 循环一点时间收尾；它退出后 socket 才能安全关闭。
        try
        { _acceptLoop?.Wait(TimeSpan.FromSeconds(2)); }
        catch { }

        try
        { _listener.Close(); }
        catch { }

        lock (_gate)
        {
            foreach (var c in _clients)
                c.Dispose();
            _clients.Clear();
        }

        try
        { _shutdown.Dispose(); }
        catch { }
    }

    // MARK: - 单个连接

    /// <summary>单个连接。</summary>
    internal sealed class Client : IDisposable
    {
        private readonly Socket _socket;
        private readonly AgentServer _server;
        private readonly Thread _thread;
        /// <summary>初始读缓冲；单行超过它时按需翻倍，上限 <see cref="MaxLineBytes"/>。</summary>
        private const int InitialBufferBytes = 8192;

        /// <summary>单行上限：正常命令远小于它，超过即视为坏客户端并丢弃该行。</summary>
        private const int MaxLineBytes = 1024 * 1024;

        private byte[] _buf = new byte[InitialBufferBytes];
        private int _bufLen;
        private bool _discarding; // 正在丢弃一条超长行（直到下一个 \n 为止）

        public Client(Socket socket, AgentServer server)
        {
            _socket = socket;
            _server = server;
            _thread = new Thread(ReadLoop) { IsBackground = true, Name = "agent.client" };
        }

        public void Start() => _thread.Start();

        public void Send(byte[] data)
        {
            try
            {
                lock (_socket)
                {
                    var sent = 0;
                    while (sent < data.Length)
                    {
                        var n = _socket.Send(data, sent, data.Length - sent, SocketFlags.None);
                        if (n <= 0)
                            break;
                        sent += n;
                    }
                }
            }
            catch { /* 客户端已断开 */ }
        }

        private void ReadLoop()
        {
            try
            {
                while (true)
                {
                    // 必须接着上次剩下的字节继续收：原来每次都从偏移 0 收并覆盖残留，
                    // 于是任何跨包（>8KB）的行都会被截断成半行，命令永远解析失败。
                    if (_bufLen == _buf.Length && !GrowBuffer())
                    {
                        // 缓冲已到上限且仍没有换行：这条行超长，丢弃到下一个 \n，
                        // 保留连接与后续行的分帧。
                        _bufLen = 0;
                        _discarding = true;
                        Log.Info($"ipc line exceeds {MaxLineBytes} bytes, discarded");
                        Send(Reply(new IpcResponse { Ok = false, Error = "命令过长" }));
                    }

                    var n = _socket.Receive(_buf, _bufLen, _buf.Length - _bufLen, SocketFlags.None);
                    if (n <= 0)
                        break;
                    _bufLen += n;

                    foreach (var line in ExtractLines())
                    {
                        if (line.Length == 0)
                            continue;
                        HandleLine(line);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Info($"client disconnected: {ex.Message}");
            }
            finally
            {
                _server.Remove(this);
                Dispose();
            }
        }

        /// <summary>缓冲写满时扩容；已达上限返回 false。</summary>
        private bool GrowBuffer()
        {
            if (_buf.Length >= MaxLineBytes)
                return false;
            Array.Resize(ref _buf, Math.Min(_buf.Length * 2, MaxLineBytes));
            return true;
        }

        /// <summary>从缓冲区里取出所有完整的行（以 \n 结尾），剩余部分留在缓冲里。</summary>
        private List<byte[]> ExtractLines()
        {
            var result = new List<byte[]>();
            var start = 0;
            for (int i = 0; i < _bufLen; i++)
            {
                if (_buf[i] != 0x0A)
                    continue;
                if (_discarding)
                {
                    // 超长行的尾巴：整行丢弃，恢复正常解析
                    _discarding = false;
                }
                else if (i > start)
                {
                    // 注意：必须把内容拷出来，new byte[n] 只是零填充
                    var line = new byte[i - start];
                    Array.Copy(_buf, start, line, 0, line.Length);
                    result.Add(line);
                }
                start = i + 1;
            }
            if (start < _bufLen)
            {
                var remain = _bufLen - start;
                Array.Copy(_buf, start, _buf, 0, remain);
                _bufLen = remain;
            }
            else
            {
                _bufLen = 0;
            }
            return result;
        }

        private void HandleLine(byte[] line)
        {
            IpcRequest? req = null;
            try
            {
                req = IpcJson.Decode<IpcRequest>(line);
                if (req == null || string.IsNullOrEmpty(req.Cmd))
                {
                    Send(Reply(new IpcResponse { Ok = false, Error = "命令格式不正确" }));
                    return;
                }
                var resp = _server._dispatch(req);
                resp.Id = req.Id;
                Send(Reply(resp));
            }
            catch (Exception ex)
            {
                Log.Err("Dispatch", ex);
                Send(Reply(new IpcResponse { Id = req?.Id, Ok = false, Error = ex.Message }));
            }
        }

        private byte[] Reply(IpcResponse resp)
        {
            var body = IpcJson.Encode(resp);
            var framed = new byte[body.Length + 1];
            Buffer.BlockCopy(body, 0, framed, 0, body.Length);
            framed[^1] = 0x0A;
            return framed;
        }

        public void Dispose()
        {
            try
            { _socket.Shutdown(SocketShutdown.Both); }
            catch { }
            try
            { _socket.Close(); }
            catch { }
        }
    }
}
