using System;
using System.Diagnostics;

namespace DayBar.Agent;

/// <summary>
/// agent 进程的运行时信息。
///
/// <para><b>为什么需要「启动时刻」</b>：装了新版本之后，正在跑的那个 agent
/// 往往还是旧的那一个——launchd 的 job 不会因为你换了 .app 就重新加载，
/// 于是变成「界面是新的、后台是旧的」，等于只升级了一半。</para>
///
/// <para><b>为什么不能比文件哈希</b>：旧进程的 <c>Environment.ProcessPath</c>
/// 指向的还是同一个路径，而那个路径上的文件已经被换成新的了，
/// 读出来的是**新**文件的哈希——比出来「一样」，永远发现不了该重启。
/// 而「进程启动时刻」骗不了人：旧进程的启动时刻必然早于新文件被写入的时刻。</para>
/// </summary>
internal static class AgentRuntime
{
    /// <summary>进程启动时刻（epoch 毫秒，UTC）。</summary>
    public static long StartedAtMs { get; } = ComputeStartedAtMs();

    private static long ComputeStartedAtMs()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            return new DateTimeOffset(p.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
        }
        catch
        {
            // 取不到就用当前时刻：最坏情况是「以为是最新的」，
            // 也就是少重启一次 agent，不会误杀正在跑的。
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
    }
}
