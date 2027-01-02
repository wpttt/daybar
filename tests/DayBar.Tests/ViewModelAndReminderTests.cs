using DayBar.Models;
using DayBar.Services;
using Microsoft.Data.Sqlite;

namespace DayBar.Tests;

public sealed class ViewModelAndReminderTests
{
    [Fact]
    public void Clone_CreatesIndependentTaskAndSubtaskDraft()
    {
        var task = new TaskItem { Title = "原任务", Notes = "备注", RemindedAt = DateTime.Now, RemindedStage = 3 };
        task.Subtasks.Add(new Subtask { Id = 7, TaskId = 3, Title = "原子任务" });

        var draft = task.Clone();
        draft.Title = "草稿";
        draft.Subtasks[0].Title = "草稿子任务";
        draft.Subtasks[0].IsDone = true;

        Assert.NotSame(task, draft);
        Assert.NotSame(task.Subtasks[0], draft.Subtasks[0]);
        Assert.Equal("原任务", task.Title);
        Assert.Equal("原子任务", task.Subtasks[0].Title);
        Assert.False(task.Subtasks[0].IsDone);
        Assert.Equal(task.RemindedAt, draft.RemindedAt);
        Assert.Equal(task.RemindedStage, draft.RemindedStage);
    }

    [Fact]
    public void Update_CommitsToSharedListOnlyAfterDatabaseSucceeds()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        store.InsertTask(new TaskItem { Title = "原任务" });
        var viewModel = new MainViewModel(store);
        var task = Assert.Single(viewModel.Tasks);
        var draft = task.Clone();
        draft.Title = "草稿";
        temp.Execute("CREATE TRIGGER reject_update BEFORE UPDATE ON tasks BEGIN SELECT RAISE(FAIL, 'blocked'); END;");

        Assert.Throws<SqliteException>(() => viewModel.Update(draft));
        Assert.Equal("原任务", task.Title);
        Assert.Same(task, Assert.Single(viewModel.Tasks));

        temp.Execute("DROP TRIGGER reject_update");
        viewModel.Update(draft);
        Assert.Same(draft, Assert.Single(viewModel.Tasks));
        Assert.Equal("原任务", task.Title);
        Assert.Equal("草稿", draft.Title);
        Assert.Equal("草稿", Assert.Single(store.LoadTasks()).Title);
    }

    [Fact]
    public void ToggleSubtask_DoesNotMutateSharedTaskWhenPersistenceFails()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var initial = new TaskItem { Title = "父任务" };
        initial.Subtasks.Add(new Subtask { Title = "子任务" });
        store.InsertTask(initial);
        var viewModel = new MainViewModel(store);
        var task = Assert.Single(viewModel.Tasks);
        var subtask = task.Subtasks[0];
        temp.Execute("CREATE TRIGGER reject_update BEFORE UPDATE ON tasks BEGIN SELECT RAISE(FAIL, 'blocked'); END;");

        Assert.Throws<SqliteException>(() => viewModel.ToggleSubtask(task, subtask));

        Assert.False(subtask.IsDone);
        Assert.Null(subtask.DoneAt);
        Assert.False(Assert.Single(viewModel.Tasks).Subtasks[0].IsDone);
    }

    [Fact]
    public void Remove_KeepsTaskInListWhenDeleteFails()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        store.InsertTask(new TaskItem { Title = "保留任务" });
        var viewModel = new MainViewModel(store);
        var task = Assert.Single(viewModel.Tasks);
        temp.Execute("CREATE TRIGGER reject_delete BEFORE DELETE ON tasks BEGIN SELECT RAISE(FAIL, 'blocked'); END;");

        Assert.Throws<SqliteException>(() => viewModel.Remove(task));

        Assert.Same(task, Assert.Single(viewModel.Tasks));
        Assert.Equal("保留任务", Assert.Single(store.LoadTasks()).Title);
    }

    [Fact]
    public void FindDue_ExitsReminderWindowAndSkipsIneligibleTasks()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var completed = DeadlineTask(now);
        completed.IsDone = true;
        var noReference = new TaskItem { Title = "无期限", HasDeadline = false };

        Assert.Null(TaskReminder.FindDue(new[] { completed, noReference }, now));
    }

    [Fact]
    public void FindDue_FiresEachStageOfDeadlineTask()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);

        // 提前一天
        var dayBefore = TaskReminder.FindDue(new[] { DeadlineTask(now.AddDays(1)) }, now);
        Assert.Equal(TaskReminder.StageDayBefore, dayBefore!.Stage);
        Assert.Equal("明天到期", dayBefore.Headline);

        // 提前一小时（再往前一档的窗口已过，只弹最近的一档）
        var hourBefore = TaskReminder.FindDue(new[] { DeadlineTask(now.AddHours(1)) }, now);
        Assert.Equal(TaskReminder.StageHourBefore, hourBefore!.Stage);
        Assert.Equal("还有 1 小时到期", hourBefore.Headline);

        // 提前 15 分钟
        var quarter = TaskReminder.FindDue(new[] { DeadlineTask(now.AddMinutes(15)) }, now);
        Assert.Equal(TaskReminder.StageQuarterBefore, quarter!.Stage);
        Assert.Equal("还有 15 分钟到期", quarter.Headline);

        // 到期
        var due = TaskReminder.FindDue(new[] { DeadlineTask(now) }, now);
        Assert.Equal(TaskReminder.StageDue, due!.Stage);
        Assert.Equal("已到期", due.Headline);
    }

    [Fact]
    public void FindDue_RepeatsEveryThreeHoursAfterOverdue_UntilDone()
    {
        // 逾期档位是「每天 06/09/12/15/18/21 点各一次」，一直提醒到任务完成。
        var due = new DateTime(2026, 12, 9, 7, 0, 0);

        // 逾期当天 09:00 → 槽位 09:00（06:00 那个槽位早于到期时刻，不算逾期）
        var nine = TaskReminder.FindDue(new[] { DeadlineTask(due) }, new DateTime(2026, 12, 9, 9, 0, 0));
        Assert.Equal(TaskReminder.StageOverdueBase + 1, nine!.Stage);
        Assert.Equal("已逾期 2 小时", nine.Headline);

        // 12:00 → 下一档
        var noon = TaskReminder.FindDue(new[] { DeadlineTask(due) }, new DateTime(2026, 12, 9, 12, 0, 0));
        Assert.Equal(TaskReminder.StageOverdueBase + 2, noon!.Stage);

        // 21:00 = 当天最后一个槽位
        var last = TaskReminder.FindDue(new[] { DeadlineTask(due) }, new DateTime(2026, 12, 9, 21, 0, 0));
        Assert.Equal(TaskReminder.StageOverdueBase + 5, last!.Stage);

        // 次日凌晨 02:00：不在提醒时段内，最近一个槽位是前一晚 21:00（5 小时前，
        // 超过 3 小时补发窗口）→ 不补发。
        Assert.Null(TaskReminder.FindDue(new[] { DeadlineTask(due) }, new DateTime(2026, 12, 10, 2, 0, 0)));

        // 次日 06:00 = 新的一天第一个槽位，档位更高
        var nextDay = TaskReminder.FindDue(new[] { DeadlineTask(due) }, new DateTime(2026, 12, 10, 6, 0, 0));
        Assert.Equal(TaskReminder.StageOverdueBase + 6, nextDay!.Stage);
        Assert.Equal("已逾期 23 小时", nextDay.Headline);

        // 提醒过的那一档不重弹
        var reminded = DeadlineTask(due);
        reminded.RemindedStage = TaskReminder.StageOverdueBase + 5;
        Assert.Null(TaskReminder.FindDue(new[] { reminded }, new DateTime(2026, 12, 9, 21, 30, 0)));

        // 任务完成 → 不再提醒（哪怕档位还没走完）
        var done = DeadlineTask(due);
        done.IsDone = true;
        Assert.Null(TaskReminder.FindDue(new[] { done }, new DateTime(2026, 12, 10, 6, 0, 0)));
    }

    [Fact]
    public void FindDue_OverdueSkipsSlotAtOrBeforeDueMoment()
    {
        // 到期时刻正好是 09:00：09:00 那个槽位等于到期时刻，属于「到期」那一档，
        // 逾期提醒必须**严格**晚于到期，所以第一个逾期槽位是 12:00。
        var due = new DateTime(2026, 12, 9, 9, 0, 0);

        var atDue = TaskReminder.FindDue(new[] { DeadlineTask(due) }, due);
        Assert.Equal(TaskReminder.StageDue, atDue!.Stage);

        // 到期后 30 分钟：「到期」那一档还在补发窗口内，弹的是它，**不是**逾期档位。
        var halfHour = TaskReminder.FindDue(new[] { DeadlineTask(due) }, due.AddMinutes(30));
        Assert.Equal(TaskReminder.StageDue, halfHour!.Stage);

        var noon = TaskReminder.FindDue(new[] { DeadlineTask(due) }, due.AddHours(3));
        Assert.Equal(TaskReminder.StageOverdueBase + 2, noon!.Stage);
    }

    [Fact]
    public void FindDue_OverdueDoesNotFireBeforeFirstSlot()
    {
        // 凌晨 03:00 到期：当天 06:00 还没到，前一天的槽位都早于到期时刻 →
        // 逾期档位一条都不该有（既不补发，也不提前）。
        var due = new DateTime(2026, 12, 9, 3, 0, 0);

        // 刚到期：「到期」档位在窗口内，弹的是它。
        var justAfter = TaskReminder.FindDue(new[] { DeadlineTask(due) }, due.AddMinutes(1));
        Assert.Equal(TaskReminder.StageDue, justAfter!.Stage);

        // 05:00：「到期」档位已过补发窗口，逾期第一个槽位（06:00）还没到 → 不弹。
        Assert.Null(TaskReminder.FindDue(new[] { DeadlineTask(due) }, due.AddHours(2)));

        var six = TaskReminder.FindDue(new[] { DeadlineTask(due) }, due.AddHours(3));
        Assert.Equal(TaskReminder.StageOverdueBase, six!.Stage);
    }

    [Fact]
    public void FindDue_DoesNotRefireStageAlreadyReminded()
    {
        var now = new DateTime(2026, 12, 9, 9, 0, 0);
        var task = DeadlineTask(now);
        task.RemindedStage = TaskReminder.StageDue;

        // 同一档不重复弹；下一个逾期槽位（12:00）到了才弹
        Assert.Null(TaskReminder.FindDue(new[] { task }, now));
        Assert.Equal(
            TaskReminder.StageOverdueBase + 2,
            TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 12, 0, 0))!.Stage);
    }

    [Fact]
    public void FindDue_SkipsTaskThatMissedItsWindowLongAgo()
    {
        // 逾期档位的补发窗口 = 一个提醒间隔（3 小时）。
        // 到期 13 小时前、现在正好落在 12:00 槽位上 → 必须弹。
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        Assert.NotNull(TaskReminder.FindDue(new[] { DeadlineTask(now.AddHours(-13)) }, now));

        // 凌晨 02:00 醒来：最近一个槽位是前一晚 21:00（5 小时前，超过 3 小时窗口）→ 不补。
        // agent 每次重启都补一遍的话，用户看到的是「一开机就十条通知」。
        var woke = new DateTime(2026, 12, 9, 2, 0, 0);
        Assert.Null(TaskReminder.FindDue(
            new[] { DeadlineTask(new DateTime(2026, 12, 8, 12, 0, 0)) }, woke));
    }

    [Fact]
    public void FindDue_OnlyStartTask_RemindsDailyAtNineFromCreationDay()
    {
        var task = new TaskItem
        {
            Title = "仅起始",
            HasDeadline = false,
            StartAt = new DateTime(2026, 12, 9, 8, 0, 0),
            CreatedAt = new DateTime(2026, 12, 9, 8, 0, 0),
        };

        Assert.Null(TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 8, 59, 0)));

        var ev = TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 9, 0, 0));
        Assert.NotNull(ev);
        Assert.Equal(TaskReminder.StageDailyBase, ev!.Stage);
        Assert.Equal("每日提醒", ev.Headline);

        // 同一档已经提醒过：当天不再重复。
        task.RemindedStage = TaskReminder.StageDailyBase;
        Assert.Null(TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 23, 59, 0)));

        // 次日 09:00 进入下一档。
        var next = TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 10, 9, 0, 0));
        Assert.Equal(TaskReminder.StageDailyBase + 1, next!.Stage);
    }

    [Fact]
    public void FindDue_OnlyStartTask_CreatedAfterNine_StartsNextDay()
    {
        var task = new TaskItem
        {
            Title = "下午建的",
            HasDeadline = false,
            StartAt = new DateTime(2026, 12, 9, 14, 0, 0),
            CreatedAt = new DateTime(2026, 12, 9, 14, 0, 0),
        };

        Assert.Null(TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 14, 0, 0)));
        Assert.Null(TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 10, 8, 59, 0)));

        var ev = TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 10, 9, 0, 0));
        Assert.NotNull(ev);
        Assert.Equal(TaskReminder.StageDailyBase, ev!.Stage);
    }

    [Fact]
    public void FindDue_OnlyStartTask_RemindsLateInTheDay_ButDoesNotBackfillMissedDays()
    {
        var task = new TaskItem
        {
            Title = "每天提醒",
            HasDeadline = false,
            StartAt = new DateTime(2026, 12, 8, 8, 0, 0),
            CreatedAt = new DateTime(2026, 12, 8, 8, 0, 0),
            RemindedStage = TaskReminder.StageDailyBase, // 12-08 已提醒
        };

        // 12-09 整天错过，23:59 还在补发窗口（09:00 → 当日结束 15 小时）内。
        var late = TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 23, 59, 0));
        Assert.Equal(TaskReminder.StageDailyBase + 1, late!.Stage);

        // 12-09、12-10 都错过：12-11 只提醒当天这一档，不补前两天。
        var afterMissed = TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 11, 10, 0, 0));
        Assert.Equal(TaskReminder.StageDailyBase + 3, afterMissed!.Stage);
    }

    [Fact]
    public void FindDue_OnlyStartTask_IgnoresSoftDueAndStopsWhenDone()
    {
        var now = new DateTime(2026, 12, 9, 8, 59, 0);
        var task = new TaskItem
        {
            Title = "旧软期限",
            HasDeadline = false,
            SoftDue = now.AddMinutes(15),
            StartAt = new DateTime(2026, 12, 8, 8, 0, 0),
            CreatedAt = new DateTime(2026, 12, 8, 8, 0, 0),
        };

        // 旧「软期限提前 15 分钟」规则已废弃：09:00 前不弹。
        Assert.Null(TaskReminder.FindDue(new[] { task }, now));
        Assert.NotNull(TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 9, 9, 0, 0)));

        task.IsDone = true;
        Assert.Null(TaskReminder.FindDue(new[] { task }, new DateTime(2026, 12, 10, 9, 0, 0)));
    }

    [Fact]
    public void FindDue_SkipsFreshlyCreatedTaskWithoutTimeReference()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        // 新任务的 StartAt 默认就是创建时刻：不该刚建就弹提醒
        var task = new TaskItem
        {
            Title = "刚建的",
            HasDeadline = false,
            StartAt = now,
            CreatedAt = now,
        };

        Assert.Null(TaskReminder.FindDue(new[] { task }, now));
    }

    [Fact]
    public void FindDue_SkipsPreDeadlineStageThatPassedBeforeTaskWasCreated()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        // 1 小时后到期、但 10 分钟前才创建：不该弹「还有 1 小时」，只等「到期」
        var task = new TaskItem
        {
            Title = "临时加的",
            HasDeadline = true,
            DueAt = now.AddHours(1),
            StartAt = now.AddHours(1),
            CreatedAt = now.AddMinutes(-10),
        };

        var ev = TaskReminder.FindDue(new[] { task }, now);
        Assert.Equal(TaskReminder.StageHourBefore, ev!.Stage);
        Assert.Equal("还有 1 小时到期", ev.Headline);
    }

    [Fact]
    public void UpdateReminderState_IsLocalOnly_AndNotPushedToServer()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var task = new TaskItem { Title = "提醒任务", HasDeadline = true, DueAt = DateTime.Now.AddHours(1) };
        store.InsertTask(task);

        store.UpdateReminderState(task.Id, TaskReminder.StageDue, DateTime.Now);

        var loaded = Assert.Single(store.LoadTasks());
        Assert.Equal(TaskReminder.StageDue, loaded.RemindedStage);
        Assert.NotNull(loaded.RemindedAt);

        // 提醒状态不进同步载荷：否则另一台设备提醒过，本机就再也不会响
        var json = SyncJson.Serialize(SyncJson.ToDto(loaded));
        Assert.DoesNotContain("reminded", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApplyServerTask_KeepsLocalReminderState()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var task = new TaskItem { Title = "任务", HasDeadline = true, DueAt = DateTime.Now.AddHours(1) };
        store.InsertTask(task);
        store.UpdateReminderState(task.Id, TaskReminder.StageDue, DateTime.Now);

        // 服务器推来同一任务（带服务器侧的 reminded_at）——不能把本机的提醒状态覆盖掉。
        // 服务器仍然会发这个字段（老版本客户端写进去的），客户端必须忽略它。
        var dto = SyncJson.Deserialize<ServerTaskDto>(
            $"{{\"title\":\"任务\",\"has_deadline\":true,\"due_at\":\"{task.DueAt:o}\",\"reminded_at\":\"{DateTime.Now:o}\"}}")!;
        store.ApplyServerTask(task.Uid, dto, 2);

        var loaded = Assert.Single(store.LoadTasks());
        Assert.Equal(TaskReminder.StageDue, loaded.RemindedStage);
    }

    [Fact]
    public void UpdateTask_ResetsReminderStageWhenDeadlineChanges()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var task = new TaskItem { Title = "任务", HasDeadline = true, DueAt = DateTime.Now.AddHours(1) };
        store.InsertTask(task);
        store.UpdateReminderState(task.Id, TaskReminder.StageDue, DateTime.Now);

        var draft = Assert.Single(store.LoadTasks()).Clone();
        draft.DueAt = DateTime.Now.AddHours(5);
        store.UpdateTask(draft);

        var loaded = Assert.Single(store.LoadTasks());
        Assert.Equal(0, loaded.RemindedStage);
        Assert.Null(loaded.RemindedAt);
    }

    [Fact]
    public void SidebarGroups_CoverEveryPendingTaskOnceAndNeverShowCompleted()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var today = DateTime.Today;
        var now = DateTime.Now;

        store.InsertTask(new TaskItem { Title = "今天到期", HasDeadline = true, DueAt = today.AddHours(23) });
        store.InsertTask(new TaskItem { Title = "三天后", HasDeadline = true, DueAt = today.AddDays(3).AddHours(9) });
        store.InsertTask(new TaskItem { Title = "一个月后", HasDeadline = true, DueAt = today.AddDays(30).AddHours(9) });
        store.InsertTask(new TaskItem { Title = "有结束无时间", HasDeadline = true });
        store.InsertTask(new TaskItem { Title = "无期限", HasDeadline = false });
        store.InsertTask(new TaskItem { Title = "仅起始本周", HasDeadline = false, StartAt = today.AddDays(2).AddHours(9) });
        store.InsertTask(new TaskItem { Title = "仅起始以后", HasDeadline = false, StartAt = today.AddDays(30).AddHours(9) });
        store.InsertTask(new TaskItem { Title = "已逾期", HasDeadline = true, DueAt = now.AddHours(-2) });
        store.InsertTask(new TaskItem { Title = "早就做完的", HasDeadline = true, DueAt = now.AddHours(-5), IsDone = true });

        var viewModel = new MainViewModel(store);

        // 常驻条的五组：今日到期 / 本周 / 以后到期 / 待安排（仅起始）/ 逾期
        List<TaskItem> SidebarGroups() => new[] { viewModel.Today, viewModel.ThisWeek, viewModel.Later, viewModel.Recent, viewModel.Overdue }
            .SelectMany(g => g)
            .ToList();

        var shown = SidebarGroups();
        Assert.Equal(viewModel.Pending.Count(), shown.Count);      // 未完成的一个不漏、也不重复
        Assert.All(shown, t => Assert.False(t.IsDone));            // 已完成的不出现
        Assert.Empty(shown.Except(viewModel.Pending));

        Assert.Contains(viewModel.ThisWeek, t => t.Title == "三天后");
        Assert.Contains(viewModel.Later, t => t.Title == "一个月后");
        Assert.Contains(viewModel.Later, t => t.Title == "有结束无时间");
        Assert.Contains(viewModel.Recent, t => t.Title == "无期限");
        Assert.Contains(viewModel.Recent, t => t.Title == "仅起始本周");
        Assert.Contains(viewModel.Recent, t => t.Title == "仅起始以后");
        Assert.Contains(viewModel.Overdue, t => t.Title == "已逾期");
        Assert.DoesNotContain(shown, t => t.Title == "早就做完的");
        Assert.Contains(viewModel.Done, t => t.Title == "早就做完的");

        // 在常驻条里勾选完成后，这一行要立刻从所有分组里消失
        viewModel.ToggleDone(viewModel.Tasks.Single(t => t.Title == "一个月后"));
        Assert.DoesNotContain(SidebarGroups(), t => t.Title == "一个月后");
        Assert.Contains(viewModel.Done, t => t.Title == "一个月后");
    }

    /// <summary>
    /// 示例任务只在**第一次**装的时候灌一次。
    ///
    /// 用户把示例任务全删光后重启，库里同样是一条不剩——但那是用户的决定，
    /// 不是首次启动。以前只按「库里有没有任务」判断，重启会把 7 条示例任务
    /// 又塞回来，看起来像是应用不认你的删除。
    /// </summary>
    [Fact]
    public void SampleTasks_AreSeededOnlyOnTheVeryFirstRun()
    {
        using var temp = new TempDirectory();

        // 第一次装：全新库 → 灌示例
        var firstStore = new Store(temp.DirectoryPath);
        Assert.True(firstStore.IsFreshDatabase);
        var first = new MainViewModel(firstStore);
        Assert.Equal(7, first.Tasks.Count);
        Assert.Equal(7, firstStore.LoadTasks().Count);

        // 用户把任务全删光
        foreach (var t in firstStore.LoadTasks())
            firstStore.DeleteTask(t.Id);
        Assert.Empty(firstStore.LoadTasks());

        // 重启：同一个数据目录再起一次 Store + MainViewModel
        var restartedStore = new Store(temp.DirectoryPath);
        Assert.False(restartedStore.IsFreshDatabase); // 库不是新的 → 不该灌
        var restarted = new MainViewModel(restartedStore);
        Assert.Empty(restarted.Tasks);
        Assert.Empty(restartedStore.LoadTasks());
    }

    /// <summary>
    /// 同一进程内把任务删光后再 Reload()，也不能把示例任务灌回来
    /// （灌示例最多一次，且只在全新库里）。
    /// </summary>
    [Fact]
    public void Reload_AfterDeletingAllTasks_DoesNotReseedSampleTasks()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        Assert.Equal(7, vm.Tasks.Count);

        foreach (var t in store.LoadTasks())
            store.DeleteTask(t.Id);

        vm.Reload();
        Assert.Empty(vm.Tasks);
        Assert.Empty(store.LoadTasks());
    }

    /// <summary>
    /// 首次启动灌的示例任务不是用户的数据：落库但不登记 outbox，
    /// 登录云同步后也就不会被推上服务器。
    /// </summary>
    [Fact]
    public void SampleTasks_AreNotEnqueuedForSync()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncStore(store);

        Assert.Equal(7, vm.Tasks.Count);
        Assert.All(store.LoadTasks(), t => Assert.True(t.IsSample));
        Assert.All(vm.Tasks, t => Assert.True(t.IsSample));
        Assert.Equal(0, sync.OutboxCount());
        Assert.Empty(sync.LoadOutboxCollapsed(10));
    }

    /// <summary>用户亲手编辑了示例任务 → 从这一刻起它就是用户的数据，照常同步。</summary>
    [Fact]
    public void EditingSampleTask_PromotesItToASyncedTask()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncStore(store);
        Assert.Equal(0, sync.OutboxCount());

        var draft = vm.Tasks[0].Clone();
        draft.Title = "我的任务";
        vm.Update(draft);

        var rows = store.LoadTasks();
        Assert.Equal(7, rows.Count); // 没有多出或少掉一条：转正是改标记，不是复制
        var promoted = Assert.Single(rows, t => !t.IsSample);
        Assert.Equal("我的任务", promoted.Title);
        Assert.True(sync.HasPendingOutbox("task", promoted.Uid));
        Assert.Equal(1, sync.OutboxCount());
    }

    /// <summary>勾选完成同样算用户操作：示例任务转正并登记同步。</summary>
    [Fact]
    public void TogglingSampleTask_PromotesItToASyncedTask()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncStore(store);

        var sample = vm.Tasks[0];
        vm.ToggleDone(sample);

        var row = store.LoadTasks().Single(t => t.Id == sample.Id);
        Assert.True(row.IsDone);
        Assert.False(row.IsSample);
        Assert.Equal(1, sync.OutboxCount());
    }

    /// <summary>
    /// 删掉一条从没碰过的示例任务：不发 delete op。
    /// 它从未上过云端，删除是纯本地行为，不该在同步时去动服务器。
    /// </summary>
    [Fact]
    public void DeletingUntouchedSampleTask_DoesNotEnqueueDelete()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncStore(store);

        vm.Remove(vm.Tasks[0]);

        Assert.Equal(6, store.LoadTasks().Count);
        Assert.Equal(0, sync.OutboxCount());
    }

    /// <summary>
    /// 程序自己的回写（读库时把「起始晚于结束」拉正）不算用户编辑：
    /// 示例任务不能因此被转正，否则一次普通启动就会把示例推上云端。
    /// </summary>
    [Fact]
    public void AutomaticRangeFix_DoesNotPromoteSampleTask()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncStore(store);

        var sample = store.LoadTasks().First(t => t.DueAt.HasValue);
        sample.StartAt = sample.DueAt!.Value.AddDays(2); // 起止倒挂
        store.UpdateTask(sample, userInitiated: false);
        Assert.Equal(0, sync.OutboxCount());

        vm.Reload(); // 读库 → 拉正 → 回写

        var fixedUp = store.LoadTasks().Single(t => t.Id == sample.Id);
        Assert.True(fixedUp.IsSample);
        Assert.Equal(fixedUp.DueAt!.Value.Date, fixedUp.StartAt);
        Assert.Equal(0, sync.OutboxCount());
    }

    /// <summary>同一套自动回写对用户自己的任务照常生效：不能为了保护示例而把真同步也关掉。</summary>
    [Fact]
    public void AutomaticRangeFix_StillSyncsTheUsersOwnTasks()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncStore(store);

        var mine = new TaskItem
        {
            Title = "我的任务",
            HasDeadline = true,
            DueAt = DateTime.Today,
            StartAt = DateTime.Today.AddDays(2), // 起止倒挂
        };
        vm.Add(mine);
        Assert.True(sync.HasPendingOutbox("task", mine.Uid));

        vm.Reload();

        var row = store.LoadTasks().Single(t => t.Id == mine.Id);
        Assert.False(row.IsSample);
        Assert.Equal(row.DueAt!.Value.Date, row.StartAt);
        Assert.True(sync.HasPendingOutbox("task", mine.Uid));
    }

    private static TaskItem DeadlineTask(DateTime due) => new()
    {
        Id = 1,
        Title = "提醒任务",
        HasDeadline = true,
        DueAt = due,
        StartAt = due.AddDays(-3),
        CreatedAt = due.AddDays(-3),
    };
}
