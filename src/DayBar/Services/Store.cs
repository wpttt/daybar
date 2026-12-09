using System;
using System.Collections.Generic;
using System.IO;
using DayBar.Models;
using Microsoft.Data.Sqlite;

namespace DayBar.Services;

public class Store
{
    private readonly string _dbPath;

    public string DataDir { get; }

    public Store()
    {
        DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DayBar");
        Directory.CreateDirectory(DataDir);
        _dbPath = Path.Combine(DataDir, "daybar.db");
        Init();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection($"Data Source={_dbPath}");
        c.Open();
        return c;
    }

    private void Init()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS tasks(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              title TEXT NOT NULL,
              notes TEXT,
              category TEXT,
              priority INTEGER DEFAULT 1,
              project TEXT,
              has_deadline INTEGER DEFAULT 0,
              start_at TEXT,
              due_at TEXT,
              soft_due TEXT,
              repeat_rule TEXT,
              is_done INTEGER DEFAULT 0,
              done_at TEXT,
              created_at TEXT
            );
            CREATE TABLE IF NOT EXISTS subtasks(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              task_id INTEGER,
              title TEXT,
              is_done INTEGER DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS settings(
              k TEXT PRIMARY KEY,
              v TEXT
            );
            """;
        cmd.ExecuteNonQuery();

        // M5：提醒去重时间（旧库升级时新增列；已存在会抛错，忽略即可）
        try
        {
            using var alter = c.CreateCommand();
            alter.CommandText = "ALTER TABLE tasks ADD COLUMN reminded_at TEXT";
            alter.ExecuteNonQuery();
        }
        catch { }
    }

    public List<TaskItem> LoadTasks()
    {
        var list = new List<TaskItem>();
        using var c = Open();

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id,title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at,reminded_at FROM tasks ORDER BY is_done, priority, due_at";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new TaskItem
                {
                    Id = r.GetInt64(0),
                    Title = r.IsDBNull(1) ? "" : r.GetString(1),
                    Notes = r.IsDBNull(2) ? "" : r.GetString(2),
                    Category = r.IsDBNull(3) ? "工作" : r.GetString(3),
                    Priority = r.GetInt32(4),
                    Project = r.IsDBNull(5) ? null : r.GetString(5),
                    HasDeadline = r.GetInt32(6) != 0,
                    StartAt = ParseDate(r, 7),
                    DueAt = ParseDate(r, 8),
                    SoftDue = ParseDate(r, 9),
                    RepeatRule = r.IsDBNull(10) ? null : r.GetString(10),
                    IsDone = r.GetInt32(11) != 0,
                    DoneAt = ParseDate(r, 12),
                    RemindedAt = ParseDate(r, 14),
                    CreatedAt = ParseDate(r, 13) ?? DateTime.Now,
                });
            }
        }

        foreach (var t in list)
        {
            using var sc = c.CreateCommand();
            sc.CommandText = "SELECT id,task_id,title,is_done FROM subtasks WHERE task_id=$id ORDER BY id";
            sc.Parameters.AddWithValue("$id", t.Id);
            using var sr = sc.ExecuteReader();
            while (sr.Read())
            {
                t.Subtasks.Add(new Subtask
                {
                    Id = sr.GetInt64(0),
                    TaskId = sr.GetInt64(1),
                    Title = sr.IsDBNull(2) ? "" : sr.GetString(2),
                    IsDone = sr.GetInt32(3) != 0,
                });
            }
        }

        return list;
    }

    private static DateTime? ParseDate(SqliteDataReader r, int i)
        => r.IsDBNull(i) ? null : DateTime.Parse(r.GetString(i), null, System.Globalization.DateTimeStyles.RoundtripKind);

    public long InsertTask(TaskItem t)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO tasks(title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at,reminded_at)
            VALUES($t,$n,$c,$p,$pr,$h,$s,$d,$sd,$rr,$dn,$da,$ca,$ra);
            SELECT last_insert_rowid();
            """;
        AddParams(cmd, t);
        t.Id = (long)(cmd.ExecuteScalar() ?? 0L);
        SaveSubtasks(t);
        return t.Id;
    }

    public void UpdateTask(TaskItem t)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE tasks SET title=$t,notes=$n,category=$c,priority=$p,project=$pr,
              has_deadline=$h,start_at=$s,due_at=$d,soft_due=$sd,repeat_rule=$rr,
              is_done=$dn,done_at=$da,reminded_at=$ra WHERE id=$id
            """;
        AddParams(cmd, t);
        cmd.Parameters.AddWithValue("$id", t.Id);
        cmd.ExecuteNonQuery();
        SaveSubtasks(t);
    }

    public void SetDone(TaskItem t, bool done)
    {
        t.IsDone = done;
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE tasks SET is_done=$d, done_at=$da WHERE id=$id";
        cmd.Parameters.AddWithValue("$d", done ? 1 : 0);
        cmd.Parameters.AddWithValue("$da", (object?)t.DoneAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", t.Id);
        cmd.ExecuteNonQuery();
    }

    public Dictionary<string, string> LoadSettings()
    {
        var d = new Dictionary<string, string>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT k,v FROM settings";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (!r.IsDBNull(0) && !r.IsDBNull(1)) d[r.GetString(0)] = r.GetString(1);
        return d;
    }

    public void SaveSetting(string k, string v)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(k,v) VALUES($k,$v) ON CONFLICT(k) DO UPDATE SET v=$v";
        cmd.Parameters.AddWithValue("$k", k);
        cmd.Parameters.AddWithValue("$v", v);
        cmd.ExecuteNonQuery();
    }

    public void DeleteTask(long id)    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM tasks WHERE id=$id; DELETE FROM subtasks WHERE task_id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    private void SaveSubtasks(TaskItem t)
    {
        using var c = Open();
        using (var d = c.CreateCommand())
        {
            d.CommandText = "DELETE FROM subtasks WHERE task_id=$id";
            d.Parameters.AddWithValue("$id", t.Id);
            d.ExecuteNonQuery();
        }
        foreach (var s in t.Subtasks)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO subtasks(task_id,title,is_done) VALUES($tid,$ti,$i)";
            cmd.Parameters.AddWithValue("$tid", t.Id);
            cmd.Parameters.AddWithValue("$ti", s.Title);
            cmd.Parameters.AddWithValue("$i", s.IsDone ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    private static void AddParams(SqliteCommand cmd, TaskItem t)
    {
        cmd.Parameters.AddWithValue("$t", t.Title);
        cmd.Parameters.AddWithValue("$n", t.Notes ?? "");
        cmd.Parameters.AddWithValue("$c", t.Category);
        cmd.Parameters.AddWithValue("$p", t.Priority);
        cmd.Parameters.AddWithValue("$pr", (object?)t.Project ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$h", t.HasDeadline ? 1 : 0);
        cmd.Parameters.AddWithValue("$s", (object?)t.StartAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$d", (object?)t.DueAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sd", (object?)t.SoftDue?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rr", (object?)t.RepeatRule ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dn", t.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("$da", (object?)t.DoneAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ca", t.CreatedAt.ToString("o"));
        cmd.Parameters.AddWithValue("$ra", (object?)t.RemindedAt?.ToString("o") ?? DBNull.Value);
    }

    /// <summary>M7 备份：用 VACUUM INTO 生成一致快照（运行中也安全）。</summary>
    public void Backup(string targetPath)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "VACUUM INTO '" + targetPath.Replace("'", "''") + "';";
        cmd.ExecuteNonQuery();
    }
}