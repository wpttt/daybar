using DayBar.Models;
using DayBar.Services;
using Microsoft.Data.Sqlite;

namespace DayBar.Tests;

public sealed class StoreTests
{
    [Fact]
    public void InsertAndLoad_PersistsTaskAndSubtasks()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var doneAt = new DateTime(2026, 12, 9, 10, 30, 0, DateTimeKind.Local);
        var task = new TaskItem { Title = "父任务", Category = "学习", Priority = 0 };
        task.Subtasks.Add(new Subtask { Title = "子任务", IsDone = true, DoneAt = doneAt });

        var id = store.InsertTask(task);
        var loaded = Assert.Single(store.LoadTasks());

        Assert.True(id > 0);
        Assert.Equal(id, task.Id);
        Assert.Equal("父任务", loaded.Title);
        var subtask = Assert.Single(loaded.Subtasks);
        Assert.Equal(id, subtask.TaskId);
        Assert.Equal("子任务", subtask.Title);
        Assert.True(subtask.IsDone);
        Assert.Equal(doneAt, subtask.DoneAt);
    }

    [Fact]
    public void UpdateTask_RollsBackTaskAndSubtasksWhenOneWriteFails()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var task = new TaskItem { Title = "修改前" };
        store.InsertTask(task);
        temp.Execute("CREATE TRIGGER reject_subtask BEFORE INSERT ON subtasks BEGIN SELECT RAISE(FAIL, 'blocked'); END;");

        task.Title = "修改后";
        task.Subtasks.Add(new Subtask { Title = "触发失败" });
        Assert.Throws<SqliteException>(() => store.UpdateTask(task));

        var persisted = Assert.Single(store.LoadTasks());
        Assert.Equal("修改前", persisted.Title);
        Assert.Empty(persisted.Subtasks);
    }

    [Fact]
    public void InsertTask_RollsBackTaskWhenSubtaskWriteFails()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        temp.Execute("CREATE TRIGGER reject_subtask BEFORE INSERT ON subtasks BEGIN SELECT RAISE(FAIL, 'blocked'); END;");
        var task = new TaskItem { Title = "不应残留" };
        task.Subtasks.Add(new Subtask { Title = "触发失败" });

        Assert.Throws<SqliteException>(() => store.InsertTask(task));

        Assert.Empty(store.LoadTasks());
    }

    [Fact]
    public void DeleteTask_RemovesTaskAndSubtasksTogether()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var task = new TaskItem { Title = "待删除" };
        task.Subtasks.Add(new Subtask { Title = "子任务" });
        store.InsertTask(task);

        store.DeleteTask(task.Id);

        Assert.Empty(store.LoadTasks());
        using var connection = temp.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM subtasks";
        Assert.Equal(0L, Assert.IsType<long>(command.ExecuteScalar()));
    }

    [Fact]
    public void SaveSettings_RollsBackAllValuesOnFailure()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        store.SaveSettings(new Dictionary<string, string> { ["fontScale"] = "1", ["darkTheme"] = "0" });
        temp.Execute("CREATE TRIGGER reject_theme BEFORE UPDATE ON settings WHEN NEW.k='darkTheme' BEGIN SELECT RAISE(FAIL, 'blocked'); END;");

        Assert.Throws<SqliteException>(() => store.SaveSettings(new Dictionary<string, string>
        {
            ["fontScale"] = "1.5",
            ["darkTheme"] = "1",
        }));

        var settings = store.LoadSettings();
        Assert.Equal("1", settings["fontScale"]);
        Assert.Equal("0", settings["darkTheme"]);
    }

    [Fact]
    public void Store_SupportsSpecialCharactersInDataPath()
    {
        using var temp = new TempDirectory();
        var dataDirectory = Path.Combine(temp.DirectoryPath, "data;with' punctuation");
        var store = new Store(dataDirectory);

        store.InsertTask(new TaskItem { Title = "路径测试" });

        Assert.Equal("路径测试", Assert.Single(store.LoadTasks()).Title);
    }
}
