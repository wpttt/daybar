using DayBar.Models;
using DayBar.Services;
using Microsoft.Data.Sqlite;

namespace DayBar.Tests;

public sealed class ViewModelAndReminderTests
{
    [Fact]
    public void Clone_CreatesIndependentTaskAndSubtaskDraft()
    {
        var task = new TaskItem { Title = "原任务", Notes = "备注", RemindedAt = DateTime.Now };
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
    public void FindDue_AllowsRetryAfterRepeatInterval()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var task = DueTask(now.AddMinutes(-1));
        task.RemindedAt = now.AddMinutes(-3);

        Assert.Same(task, ReminderService.FindDue(new[] { task }, now));

        task.RemindedAt = now.AddSeconds(-30);
        Assert.Null(ReminderService.FindDue(new[] { task }, now));
    }

    [Fact]
    public void FindDue_ExitsReminderWindowAndSkipsIneligibleTasks()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var tooLate = DueTask(now.AddMinutes(-10).AddSeconds(-1));
        var tooEarly = DueTask(now.AddSeconds(6));
        var completed = DueTask(now);
        completed.IsDone = true;
        var noDeadline = new TaskItem { Title = "无期限" };

        Assert.Null(ReminderService.FindDue(new[] { tooLate, tooEarly, completed, noDeadline }, now));
        var upcoming = DueTask(now.AddSeconds(4));
        Assert.Same(upcoming, ReminderService.FindDue(new[] { upcoming }, now));
    }

    [Fact]
    public void FindDue_ReturnsEarliestEligibleDeadline()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var later = DueTask(now.AddMinutes(-1));
        var earlier = DueTask(now.AddMinutes(-2));

        Assert.Same(earlier, ReminderService.FindDue(new[] { later, earlier }, now));
    }

    private static TaskItem DueTask(DateTime due) => new()
    {
        Id = 1,
        Title = "提醒任务",
        HasDeadline = true,
        DueAt = due,
    };
}
