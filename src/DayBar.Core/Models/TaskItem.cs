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

    public bool HasDeadline { get; set; }           // true = 起始+截止；false = 仅起始（每日 9:00 提醒）
    public DateTime? StartAt { get; set; }          // 起始时间（新建时默认=创建时间）
    public DateTime? DueAt { get; set; }            // 结束时间（仅 HasDeadline=true 时使用）
    /// <summary>
    /// 软期限：已弃用，仅为兼容旧数据与同步协议保留，不再读写。
    /// 没有截止时间的任务改为「仅起始」，不再用软期限。
    /// </summary>
    public DateTime? SoftDue { get; set; }
    public string? RepeatRule { get; set; }

    public bool IsDone
    {
        get => _isDone;
        set { if (_isDone == value) return; _isDone = value; if (DoneAt == null && value) DoneAt = DateTime.Now; OnPropertyChanged(); }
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

    /// <summary>
    /// 这是首次启动灌的**示例任务**（还没被用户碰过）。
    ///
    /// 示例任务不是用户的数据：落库时**不登记 outbox**，登录云同步后也就不会被推上服务器。
    /// 用户亲手编辑或勾选后它转正为普通任务（<c>is_sample=0</c>），从那一刻起照常同步。
    /// 设备本地状态，不参与同步。
    /// </summary>
    public bool IsSample { get; set; }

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
            IsSample = IsSample,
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

    public bool IsOverdue => !IsDone && HasDeadline && DueAt.HasValue && DueAt.Value < DateTime.Now;

    /// <summary>任务条起点：优先用起始时间；没有起始时间时退化为结束日期，表示单日任务。</summary>
    public DateTime? BarFrom => StartAt ?? DueAt;

    /// <summary>任务条终点：有截止时间到截止时间；仅起始任务就是起始时间本身（单点）。</summary>
    public DateTime? BarTo => HasDeadline ? DueAt : StartAt;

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

    public string RangeText
    {
        get
        {
            if (BarFrom == null && BarTo == null)
                return "无期限";
            if (!HasDeadline)
                return StartAt.HasValue ? "起始 · " + StartAt.Value.ToString("M月d日 HH:mm") : "无期限";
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
