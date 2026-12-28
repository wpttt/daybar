using DayBar.Models;

namespace DayBar.Views;

/// <summary>统一的任务悬停文本：标题 + 时间 + 状态（日历、甘特、概览任务面板共用）。</summary>
public static class TaskTip
{
    public static string Text(TaskItem task) => $"{task.Title}\n时间：{task.RangeText}\n状态：{task.StatusText}";
}
