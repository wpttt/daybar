using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 工作台各页共享的上下文：数据、宿主窗口、打开编辑器的入口，以及跨「整页重建」保留的界面状态。
/// 页面只读 <see cref="Vm"/>，界面状态自己写进这里，改完调用 <see cref="Refresh"/> 触发重建。
/// </summary>
public sealed class WorkbenchContext
{
    public MainViewModel Vm { get; }
    public Window Owner { get; }

    /// <summary>打开任务编辑窗（t 为 null 表示新建，date 为预填日期）。</summary>
    public Func<TaskItem?, DateTime?, Task> OpenEditor { get; }

    /// <summary>重建当前页（数据或界面状态变了之后调用）。</summary>
    public Action Refresh { get; }

    /// <summary>切到别的导航页（传中文页名，如「全部任务」）。</summary>
    public Action<string> Navigate { get; }

    // ── 跨重建保留的界面状态（对应 macOS WorkbenchView 里提升的 @State）──
    public DateTime SelectedDate { get; set; } = DateTime.Today;
    public int MonthOffset { get; set; }
    public HashSet<long> Expanded { get; } = new();
    public string GanttSpan { get; set; } = "双周";
    public double GanttOffsetDays { get; set; }

    public WorkbenchContext(MainViewModel vm, Window owner, Func<TaskItem?, DateTime?, Task> openEditor,
        Action refresh, Action<string> navigate)
    {
        Vm = vm;
        Owner = owner;
        OpenEditor = openEditor;
        Refresh = refresh;
        Navigate = navigate;
    }

    /// <summary>带异常兜底地打开编辑器：页面里直接用它，别自己 await。</summary>
    public void Edit(TaskItem? task, DateTime? date = null)
        => _ = Ui.Guard(() => OpenEditor(task, date), task == null ? "新建任务" : "编辑任务", Owner);

    public void NewTask(DateTime? date = null) => Edit(null, date);
}
