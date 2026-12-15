using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DayBar.Models;

public class TaskItem : INotifyPropertyChanged
{
    private bool _isDone;

    public long Id { get; set; }

    /// <summary>同步 UUID（hex 32）：跨设备稳定身份。本地新建时生成，pull 应用时用服务器值。空 = 旧数据未迁移。</summary>
    public string Uid { get; set; } = "";
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Category { get; set; } = "工作";
    public int Priority { get; set; } = 1;          // 0 高 / 1 中 / 2 低
    public string? Project { get; set; }

    public bool HasDeadline { get; set; }           // false = 最近完成即可
    public DateTime? StartAt { get; set; }          // 起始时间（新建时默认=创建时间）
    public DateTime? DueAt { get; set; }            // 结束时间
    public DateTime? SoftDue { get; set; }          // 软期限（本周内）
    public string? RepeatRule { get; set; }

    public bool IsDone
    {
        get => _isDone;
        set { if (_isDone == value) return; _isDone = value; if (DoneAt == null && value) DoneAt = DateTime.Now; OnPropertyChanged(); OnPropertyChanged(nameof(Progress)); }
    }

    public DateTime? DoneAt { get; set; }
    /// <summary>最近一次提醒的时刻（仅作记录，不参与判定）。</summary>
    public DateTime? RemindedAt { get; set; }
    /// <summary>
    /// 已经提醒到第几档（0 = 还没提醒过）。
    ///
    /// ⚠️ **设备本地状态，不参与同步**：提醒是「这台设备提醒过了」，
    /// 不该让另一台设备的提醒记录把本机的提醒压掉
    /// （旧实现把 reminded_at 放进了同步 DTO，结果 Windows 端提醒过，
    /// mac 端就再也不会响——这是 2026-12 那次「mac 端毫无反应」的根因）。
    /// 任务的截止时间一变，这个值要清零（见 Store.UpdateTask）。
    /// </summary>
    public int RemindedStage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public List<Subtask> Subtasks { get; } = new();

    /// <summary>创建可独立修改的草稿，避免编辑或保存失败污染列表中的共享实例。</summary>
    public TaskItem Clone()
    {
        var copy = new TaskItem
        {
            Id = Id,
            Uid = Uid,
            Title = Title,
            Notes = Notes,
            Category = Category,
            Priority = Priority,
            Project = Project,
            HasDeadline = HasDeadline,
            StartAt = StartAt,
            DueAt = DueAt,
            SoftDue = SoftDue,
            RepeatRule = RepeatRule,
            IsDone = IsDone,
            DoneAt = DoneAt,
            RemindedAt = RemindedAt,
            RemindedStage = RemindedStage,
            CreatedAt = CreatedAt,
        };
        foreach (var s in Subtasks)
        {
            copy.Subtasks.Add(new Subtask
            {
                Id = s.Id,
                Uid = s.Uid,
                TaskId = s.TaskId,
                Title = s.Title,
                IsDone = s.IsDone,
                DoneAt = s.DoneAt,
            });
        }
        return copy;
    }

    public int Progress
    {
        get
        {
            if (Subtasks.Count > 0)
            {
                int done = Subtasks.FindAll(s => s.IsDone).Count;
                return done * 100 / Subtasks.Count;
            }
            return IsDone ? 100 : 0;
        }
    }

    public bool IsOverdue => !IsDone && HasDeadline && DueAt.HasValue && DueAt.Value < DateTime.Now;

    public string PriorityLabel => Priority switch { 0 => "高", 1 => "中", _ => "低" };

    public DateTime? EffectiveDate => HasDeadline ? DueAt : SoftDue;

    /// <summary>任务条起点：优先用起始时间；没有起始时间时退化为结束日期，表示单日任务。</summary>
    public DateTime? BarFrom => StartAt ?? (HasDeadline ? DueAt : SoftDue);

    /// <summary>任务条终点。</summary>
    public DateTime? BarTo => HasDeadline ? DueAt : (SoftDue ?? StartAt);

    /// <summary>任务占据的起始日期（只有日期）：有起始用起始，否则用结束/软期限。</summary>
    public DateTime? SpanFrom => HasDeadline
        ? (StartAt?.Date ?? DueAt?.Date)
        : (SoftDue?.Date ?? StartAt?.Date);

    /// <summary>任务占据的结束日期（只有日期）：有期限用期限，否则软期限/起始当天。</summary>
    public DateTime? SpanTo => HasDeadline
        ? (DueAt?.Date ?? StartAt?.Date)
        : (SoftDue?.Date ?? StartAt?.Date);

    /// <summary>是否跨天（占据的起始日期与结束日期不同）。</summary>
    public bool IsMultiDay => SpanFrom.HasValue && SpanTo.HasValue && SpanFrom.Value.Date < SpanTo.Value.Date;

    public string StatusText => IsDone ? "已完成" : IsOverdue ? "已逾期" : "待办";

    /// <summary>修正不合法的区间（起始晚于结束）：把起始拉回结束当天。返回是否改过。</summary>
    public bool NormalizeRange()
    {
        if (StartAt.HasValue && DueAt.HasValue && StartAt.Value > DueAt.Value)
        {
            StartAt = DueAt.Value.Date;
            return true;
        }
        return false;
    }

    /// <summary>一行式的任务条文字；跨天任务带上「起 → 止」。</summary>
    public string BarText => IsMultiDay ? $"{BarFrom!.Value: M月d日} → {BarTo!.Value:M月d日}  {Title}" : Title;

    public string RangeText
    {
        get
        {
            if (BarFrom == null && BarTo == null)
                return "无期限";
            if (!HasDeadline)
                return SoftDue.HasValue ? "软期限 · " + SoftDue.Value.ToString("M月d日 HH:mm") : "无期限";
            if (StartAt.HasValue && DueAt.HasValue && StartAt.Value.Date < DueAt.Value.Date)
                return $"{StartAt.Value:M月d日} → {DueAt.Value:M月d日 HH:mm}";
            if (DueAt.HasValue)
                return DueAt.Value.ToString(DueAt.Value.Date == DateTime.Today ? "今天 HH:mm" : "M月d日 HH:mm");
            return "无期限";
        }
    }

    public string DateText => RangeText;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class Subtask
{
    public long Id { get; set; }

    /// <summary>同步 UUID（hex 32）：跨设备稳定身份，本地未生成时为空。</summary>
    public string Uid { get; set; } = "";
    public long TaskId { get; set; }
    public string Title { get; set; } = "";
    public bool IsDone { get; set; }

    /// <summary>完成时刻（勾选时写入；用于「已完成」按完成时间倒序，而不是按创建顺序）。</summary>
    public DateTime? DoneAt { get; set; }
}
