using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Agent;

/// <summary>
/// daybar-agent 入口：macOS 版的后台常驻进程。
///
/// 它持有本地数据库并跑同步循环，SwiftUI 主程序与 WidgetKit 小组件都只是它的客户端。
/// 这样安排的好处：业务逻辑（DayBar.Core）与 Windows 端完全同源，
/// 且数据库只有一个写入者，不存在多进程并发写的风险。
///
/// 启动：LaunchAgent（开机自启）或由主程序按需拉起。
/// </summary>
internal static class Program
{
    /// <summary>单实例锁的文件句柄。必须保持为静态字段：
    /// 一旦被 GC 回收，文件锁随之释放，另一个实例就能同时开库。</summary>
    private static FileStream? _lockFile;

    private static int Main(string[] args)
    {
        var dataDir = ArgValue(args, "--data-dir");
        var widgetDir = ArgValue(args, "--widget-dir");
        var foreground = args.Contains("--foreground");

        try
        {
            if (!string.IsNullOrEmpty(dataDir))
                AgentPaths.DataDir = Path.GetFullPath(dataDir);
            if (!string.IsNullOrEmpty(widgetDir))
                AgentPaths.WidgetSharedDir = Path.GetFullPath(widgetDir);
            AgentPaths.EnsureDirs();
            Directory.CreateDirectory(AgentPaths.DataDir);

            if (!TryAcquireLock())
            {
                // 已经有实例在跑（主程序拉起 + LaunchAgent 自启可能撞车），安静退出。
                Log.Info("another agent instance is already running, exiting");
                return 0;
            }

            var store = new Store(AgentPaths.DataDir);
            // 无 UI 宿主：主题落地回调留空（agent 只用设置的数据，不上色）
            var vm = new MainViewModel(store);

            var sync = new SyncService(new SyncStore(store), store);
            vm.Sync = sync;

            using var cts = new CancellationTokenSource();

            AgentServer? server = null;
            WidgetBridge? widget = null;
            AgentCore? core = null;

            // ── agent 里的线程模型与锁顺序 ──
            //
            // 每个 socket 连接一个线程（命令就在各自的线程上处理），
            // 另有小组件线程、提醒线程、同步线程。
            // 同步会把变更直接写库（Store.ApplyServerTask…），
            // 而内存表 Tasks 是 ObservableCollection —— 刷新它要 Clear + 重建，
            // 和别的线程并发枚举会抛「集合已被修改」。
            //
            // 所以所有对 vm 的访问都过同一把锁（直接锁 vm 实例），
            // 锁顺序固定为：**vm → WidgetBridge._gate → AgentServer._gate**。
            // WidgetBridge 里的 _snapshotSource / _execute 因此必须在它自己的锁之外调用。
            server = new AgentServer(AgentPaths.SocketPath, req =>
            {
                lock (vm)
                { return core!.Dispatch(req); }
            });
            widget = new WidgetBridge(
                () => { lock (vm) { return BuildGroups(vm); } },
                cmd => { lock (vm) { ExecuteWidgetCommand(vm, core!, cmd); } },
                // 快照内容变了 → 广播给 GUI，由它去 reloadAllTimelines。
                // WidgetKit 只有 .app 进程能调，agent（.NET）调不了。
                () => server.Broadcast("widget.changed"));
            core = new AgentCore(store, vm, sync, server, widget);

            // 同步事件 → 刷新内存表 → 广播给 GUI
            sync.Events.DataChanged += () =>
            {
                // 同步的变更直接落库，不会更新 vm 的内存表。
                // 不刷新的话，GUI 的 tasks.list 和小组件快照都还是同步前的旧数据
                // （Windows 端在 App.axaml.cs 里做的是同一件事）。
                try
                {
                    lock (vm)
                    { vm.ReloadFromStore(); }
                }
                catch (Exception ex) { Log.Err("SyncApply", ex); }

                server.Broadcast("tasks.changed");
                widget.WriteSnapshot();
            };
            sync.Events.StatusChanged += _ => server.Broadcast("sync.status");
            sync.Events.ConflictOccurred += (entity, id, reason) =>
            {
                server.Broadcast("conflict", new ConflictDTO { Entity = entity, EntityId = id, Reason = reason });
                Log.Info($"sync conflict: {entity}/{id} ({reason})");
            };

            server.Start();
            sync.ResumeSession();
            widget.WriteSnapshot(force: true);

            // 刚广播过的提醒（10 分钟内）留一份底：
            // agent 刚启动时主程序可能还没连上，那一瞬间推的提醒它收不到，
            // 结果就是「到期了但什么反应都没有」。等客户端连上来再补发一次。
            var recentReminders = new List<(ReminderEventDTO dto, DateTime at)>();
            var recentGate = new object();
            server.OnClientConnected = client =>
            {
                List<ReminderEventDTO> pending;
                lock (recentGate)
                {
                    pending = recentReminders
                        .Where(x => (DateTime.Now - x.at).TotalMinutes <= 10)
                        .Select(x => x.dto)
                        .ToList();
                }
                foreach (var dto in pending)
                    server.SendTo(client, "reminder", dto);
                if (pending.Count > 0)
                    Log.Info($"client connected, re-sent {pending.Count} pending reminder(s)");
            };

            var reminderThread = new Thread(() => ReminderLoop(vm, core, server, recentReminders, recentGate, cts.Token))
            { IsBackground = true, Name = "agent.reminder" };
            reminderThread.Start();

            var widgetThread = new Thread(() => WidgetLoop(widget, vm, cts.Token))
            { IsBackground = true, Name = "agent.widget" };
            widgetThread.Start();

            Log.Info($"agent started, socket={AgentPaths.SocketPath}");

            if (foreground)
                WaitForExit(cts);
            else
                WaitForExit(cts);

            cts.Cancel();
            sync.Dispose();
            server.Dispose();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Err("AgentStartup", ex);
            Console.Error.WriteLine("daybar-agent 启动失败：" + ex.Message);
            return 1;
        }
    }

    private static void WaitForExit(CancellationTokenSource cts)
    {
        var exit = new ManualResetEventSlim(false);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => exit.Set();
        // launchd 停止服务时发 SIGTERM
        PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; exit.Set(); });
        PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; exit.Set(); });
        exit.Wait();
        cts.Cancel();
        // 兜底：SignalReceived 里 Cancel=true 会取消默认终止行为，
        // 这里确保进程一定退出，否则 launchd 会认为服务还活着。
        Environment.Exit(0);
    }

    // MARK: - 单实例锁

    /// <summary>抢占单实例锁。抢不到说明已有 agent 在跑，返回 false 让本进程退出。</summary>
    private static bool TryAcquireLock()
    {
        try
        {
            // FileShare.None 在 Unix 上落到 flock(LOCK_EX|LOCK_NB)，互斥有效。
            _lockFile = new FileStream(
                AgentPaths.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var pid = Encoding.UTF8.GetBytes(Environment.ProcessId + "\n");
            _lockFile.Write(pid, 0, pid.Length);
            _lockFile.Flush();
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // 拿不到锁权限时不阻塞使用，直接放行（最坏情况是重复进程，由 socket 占用兜底）
            Log.Err("AgentLock", new IOException("lock file not accessible"));
            return true;
        }
    }

    // MARK: - 提醒

    /// <summary>
    /// 到期检测：找到该提醒的任务就推事件给主程序（由主程序弹原生通知）。
    ///
    /// 规则在 DayBar.Core（与 Windows 端共用）：无结束时间提前 15 分钟提醒一次；
    /// 有结束时间则提前 1 天 / 1 小时 / 15 分钟 / 到期各提醒一次，
    /// 过期仍未完成再每小时提醒一次、共 5 次。
    /// </summary>
    private static void ReminderLoop(MainViewModel vm, AgentCore core, AgentServer server,
        List<(ReminderEventDTO dto, DateTime at)> recentReminders, object recentGate,
        CancellationToken ct)
    {
        // 刚启动时先等一下：主程序可能正在重连，等它连上了再开始推提醒，
        // 免得「提醒推了但没人接」。
        if (ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(8)))
            return;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                lock (vm)
                {
                    if (vm.Settings.RemindEnabled)
                    {
                        foreach (var ev in TaskReminder.FindAllDue(vm.Tasks, DateTime.Now))
                        {
                            // 落提醒状态，避免 20 秒一次地重复推。
                            // 提醒状态是设备本地的：只写本机数据库，不进同步队列，
                            // 也不能让另一台设备的提醒记录把本机的压掉。
                            var task = ev.Task;
                            var at = DateTime.Now;
                            task.RemindedStage = ev.Stage;
                            task.RemindedAt = at;
                            core.SetReminderState(task.Id, ev.Stage, at);
                            var dto = AgentCore.ToReminderDto(ev);
                            server.Broadcast("reminder", dto);
                            lock (recentGate)
                            {
                                recentReminders.Add((dto, at));
                                // 只留 10 分钟内的那几条
                                recentReminders.RemoveAll(x => (DateTime.Now - x.at).TotalMinutes > 10);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Err("Reminder", ex);
            }
            Thread.Sleep(20_000);
        }
    }

    // MARK: - 小组件

    private static void WidgetLoop(WidgetBridge widget, MainViewModel vm, CancellationToken ct)
    {
        // 「今日到期 / 本周内」是按当前时间分组的：任务数据没动，
        // 过了某个截止时间分组也会变。所以要周期性重算快照，
        // 不能只在数据变更时写（否则小组件上的分组会一直停在旧状态）。
        var nextSnapshotAt = DateTime.MinValue;
        var nextReloadAt = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                widget.PollCommands();

                if (DateTime.Now >= nextReloadAt)
                {
                    // 定期从库重读一次内存表：同步落库的变更、其他路径写进来的变更都能看到。
                    // 用 ReloadFromStore（不灌示例数据），否则用户把任务删空后会被重新种回来。
                    lock (vm)
                    { vm.ReloadFromStore(); }
                    nextReloadAt = DateTime.Now.AddSeconds(30);
                }

                if (DateTime.Now >= nextSnapshotAt)
                {
                    widget.WriteSnapshot();
                    nextSnapshotAt = DateTime.Now.AddSeconds(10);
                }
            }
            catch (Exception ex) { Log.Err("WidgetLoop", ex); }
            Thread.Sleep(1000);
        }
    }

    /// <summary>组装小组件快照的四个分组（与 Windows 常驻条一致）。</summary>
    private static List<TaskGroupDTO> BuildGroups(MainViewModel vm)
    {
        return new List<TaskGroupDTO>
        {
            Group("today", "今日到期", vm.Today),
            Group("week", "本周内", vm.ThisWeek),
            Group("recent", "待安排", vm.Recent),
            Group("done", "已完成", vm.Done.Take(20)),
        };
    }

    private static TaskGroupDTO Group(string key, string title, IEnumerable<TaskItem> tasks)
    {
        return new TaskGroupDTO
        {
            Key = key,
            Title = title,
            Tasks = tasks.Select(t => new WidgetTaskDTO
            {
                Id = t.Id,
                Uid = t.Uid,
                Title = t.Title,
                Category = t.Category,
                Priority = t.Priority,
                HasDeadline = t.HasDeadline,
                DueAt = IpcJson.Ms(t.DueAt),
                IsDone = t.IsDone,
            }).ToList(),
        };
    }

    private static void ExecuteWidgetCommand(MainViewModel vm, AgentCore core, WidgetCommand cmd)
    {
        Log.Info($"widget exec op={cmd.Op} id={cmd.Id} vmTasks={vm.Tasks.Count}");
        switch (cmd.Op)
        {
            case "toggleDone":
                {
                    var t = vm.Tasks.FirstOrDefault(x => x.Id == cmd.Id);
                    Log.Info($"widget toggleDone found={(t != null)}");
                    if (t == null)
                        break;
                    vm.ToggleDone(t);
                    core.AfterChange();
                    break;
                }
            case "openTask":
                // 深链由主程序处理（agent 不弹窗）
                break;
        }
    }

    // MARK: - 参数

    private static string? ArgValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
                return args[i + 1];
        }
        return null;
    }
}
