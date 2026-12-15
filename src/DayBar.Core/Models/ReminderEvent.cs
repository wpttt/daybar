using System;

namespace DayBar.Models;

/// <summary>
/// 一次到期提醒事件：任务 + 提醒档位 + 已经翻译好的文案。
///
/// 判定逻辑在 TaskReminder（Windows 与 macOS 共用），展示层各写各的：
///   · Windows 端把 Headline/Detail 画进自绘 toast；
///   · macOS 端由 agent 推事件、主程序塞进 UNUserNotificationContent。
/// </summary>
public class ReminderEvent
{
    /// <summary>被提醒的任务（同一实例，调用方可以直接改它再落库）。</summary>
    public TaskItem Task { get; set; } = new();

    /// <summary>提醒档位（编号见 TaskReminder 的 StageXxx 常量）。</summary>
    public int Stage { get; set; }

    /// <summary>一句话说明，如「还有 15 分钟到期」。</summary>
    public string Headline { get; set; } = "";

    /// <summary>补充信息，如「12月15日 11:08」。</summary>
    public string Detail { get; set; } = "";
}
