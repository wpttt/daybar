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

    public Store(string? dataDir = null)
    {
        var explicitDir = dataDir ?? Environment.GetEnvironmentVariable("DAYBAR_DATA_DIR");
        if (string.IsNullOrEmpty(explicitDir))
        {
            // 默认数据目录在安装根目录之外（见 AppPaths）。旧安装目录里的库先搬过来：
            // 只搬一次，新位置已有库就绝不覆盖；失败也不阻塞启动。
            DataDirMigration.MigrateIfNeeded();
            DataDir = Path.GetFullPath(AppPaths.DefaultDataDir);
        }
        else
        {
            DataDir = Path.GetFullPath(explicitDir);
        }
        Directory.CreateDirectory(DataDir);
        _dbPath = Path.Combine(DataDir, "daybar.db");
        // 趁建表**之前**看一眼 tasks 表在不在：
        // 「库里一条任务都没有」有两种完全不同的含义，得靠这个区分开。
        IsFreshDatabase = !TableExists("tasks");
        Init();
    }

    /// <summary>
    /// 这个库是不是**全新创建的**（之前根本没有 tasks 表）。
    ///
    /// 用来区分两件长得一模一样的事：
    ///   · 第一次装：库里一条任务都没有 → 该灌示例任务，让用户看到它能干什么；
    ///   · 用户把任务全删了：库里同样一条都没有 → 不该再灌，
    ///     否则每次重启示例任务又冒出来，看起来像是应用不认你的删除。
    ///
    /// 只在构造时判断一次（启动时的快照）。
    /// </summary>
    public bool IsFreshDatabase { get; }

    /// <summary>某张表在不在。</summary>
    private bool TableExists(string name)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", name);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private SqliteConnection Open()
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString();
        var c = new SqliteConnection(connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        cmd.ExecuteNonQuery();
        return c;
    }

    /// <summary>4.0：同步层（SyncStore/SyncService）复用同一本地库的入口。</summary>
    internal SqliteConnection OpenShared() => Open();

    private void Init()
    {
        using var c = Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS tasks(
                  id INTEGER PRIMARY KEY AUTOINCREMENT,
                  uuid TEXT,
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
                  created_at TEXT,
                  reminded_stage INTEGER NOT NULL DEFAULT 0,
                  is_sample INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS subtasks(
                  id INTEGER PRIMARY KEY AUTOINCREMENT,
                  uid TEXT,
                  task_id INTEGER NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
                  title TEXT NOT NULL,
                  is_done INTEGER DEFAULT 0,
                  done_at TEXT
                );
                CREATE TABLE IF NOT EXISTS settings(
                  k TEXT PRIMARY KEY,
                  v TEXT
                );
                CREATE TABLE IF NOT EXISTS outbox(
                  rowid INTEGER PRIMARY KEY AUTOINCREMENT,
                  op_id TEXT NOT NULL UNIQUE,
                  entity TEXT NOT NULL,
                  entity_id TEXT NOT NULL,
                  kind TEXT NOT NULL,
                  base_version INTEGER NOT NULL DEFAULT 0,
                  payload TEXT,
                  created_at TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS sync_state(
                  entity TEXT NOT NULL,
                  entity_id TEXT NOT NULL,
                  server_version INTEGER NOT NULL DEFAULT 0,
                  PRIMARY KEY(entity, entity_id)
                );
                CREATE TABLE IF NOT EXISTS sync_conflicts(
                  id INTEGER PRIMARY KEY AUTOINCREMENT,
                  created_at TEXT NOT NULL,
                  entity TEXT NOT NULL,
                  entity_id TEXT NOT NULL,
                  local_payload TEXT,
                  server_snapshot TEXT,
                  reason TEXT
                );
                """;
            cmd.ExecuteNonQuery();
        }

        // 先检查列是否存在；真实迁移错误必须向调用方暴露，不能用空 catch 吞掉。
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = c.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(tasks)";
            using var reader = info.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
        }
        foreach (var (table, column, ddl) in new[]
        {
            ("tasks", "reminded_at", "ALTER TABLE tasks ADD COLUMN reminded_at TEXT"),
            ("tasks", "reminded_stage", "ALTER TABLE tasks ADD COLUMN reminded_stage INTEGER NOT NULL DEFAULT 0"),
            ("tasks", "uuid", "ALTER TABLE tasks ADD COLUMN uuid TEXT"),
            // 首次启动灌的示例任务：从未上过云端，不该被同步层看见（见 InsertTask）。
            ("tasks", "is_sample", "ALTER TABLE tasks ADD COLUMN is_sample INTEGER NOT NULL DEFAULT 0"),
            ("subtasks", "done_at", "ALTER TABLE subtasks ADD COLUMN done_at TEXT"),
            ("subtasks", "uid", "ALTER TABLE subtasks ADD COLUMN uid TEXT"),
        })
        {
            if (!ColumnsOf(c, table).Contains(column))
            {
                using var alter = c.CreateCommand();
                alter.CommandText = ddl;
                alter.ExecuteNonQuery();
            }
        }

        // 4.0 迁移：为旧行补同步 UUID（个人数据量小，逐行足够）。
        // 注意两表的同步列名不同：tasks.uuid / subtasks.uid。
        FillMissingUid(c, "tasks", "uuid");
        FillMissingUid(c, "subtasks", "uid");

        using (var index = c.CreateCommand())
        {
            index.CommandText = "CREATE INDEX IF NOT EXISTS ix_subtasks_task_id ON subtasks(task_id)";
            index.ExecuteNonQuery();
        }
    }

    private static HashSet<string> ColumnsOf(SqliteConnection c, string table)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var info = c.CreateCommand();
        info.CommandText = $"PRAGMA table_info({table})";
        using var reader = info.ExecuteReader();
        while (reader.Read())
            set.Add(reader.GetString(1));
        return set;
    }

    private static void FillMissingUid(SqliteConnection c, string table, string column)
    {
        var ids = new List<long>();
        using (var sel = c.CreateCommand())
        {
            sel.CommandText = $"SELECT id FROM {table} WHERE {column} IS NULL OR {column}=''";
            using var r = sel.ExecuteReader();
            while (r.Read())
                ids.Add(r.GetInt64(0));
        }
        foreach (var id in ids)
        {
            using var upd = c.CreateCommand();
            upd.CommandText = $"UPDATE {table} SET {column}=$u WHERE id=$id";
            upd.Parameters.AddWithValue("$u", SyncJson.NewUid());
            upd.Parameters.AddWithValue("$id", id);
            upd.ExecuteNonQuery();
        }
    }

    public List<TaskItem> LoadTasks()
    {
        var list = new List<TaskItem>();
        using var c = Open();

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id,uuid,title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at,reminded_at,reminded_stage,is_sample FROM tasks ORDER BY is_done, priority, due_at";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new TaskItem
                {
                    Id = r.GetInt64(0),
                    Uid = r.IsDBNull(1) ? "" : r.GetString(1),
                    Title = r.IsDBNull(2) ? "" : r.GetString(2),
                    Notes = r.IsDBNull(3) ? "" : r.GetString(3),
                    Category = r.IsDBNull(4) ? "工作" : r.GetString(4),
                    Priority = r.GetInt32(5),
                    Project = r.IsDBNull(6) ? null : r.GetString(6),
                    HasDeadline = r.GetInt32(7) != 0,
                    StartAt = ParseDate(r, 8),
                    DueAt = ParseDate(r, 9),
                    SoftDue = ParseDate(r, 10),
                    RepeatRule = r.IsDBNull(11) ? null : r.GetString(11),
                    IsDone = r.GetInt32(12) != 0,
                    DoneAt = ParseDate(r, 13),
                    RemindedAt = ParseDate(r, 15),
                    RemindedStage = r.IsDBNull(16) ? 0 : r.GetInt32(16),
                    IsSample = !r.IsDBNull(17) && r.GetInt32(17) != 0,
                    CreatedAt = ParseDate(r, 14) ?? DateTime.Now,
                });
            }
        }

        foreach (var t in list)
        {
            using var sc = c.CreateCommand();
            sc.CommandText = "SELECT id,task_id,uid,title,is_done,done_at FROM subtasks WHERE task_id=$id ORDER BY id";
            sc.Parameters.AddWithValue("$id", t.Id);
            using var sr = sc.ExecuteReader();
            while (sr.Read())
            {
                t.Subtasks.Add(new Subtask
                {
                    Id = sr.GetInt64(0),
                    TaskId = sr.GetInt64(1),
                    Uid = sr.IsDBNull(2) ? "" : sr.GetString(2),
                    Title = sr.IsDBNull(3) ? "" : sr.GetString(3),
                    IsDone = sr.GetInt32(4) != 0,
                    DoneAt = ParseDate(sr, 5),
                });
            }
        }

        return list;
    }

    private static List<Subtask> LoadSubtasks(SqliteConnection c, long taskId)
    {
        var list = new List<Subtask>();
        using var sc = c.CreateCommand();
        sc.CommandText = "SELECT id,task_id,uid,title,is_done,done_at FROM subtasks WHERE task_id=$id ORDER BY id";
        sc.Parameters.AddWithValue("$id", taskId);
        using var sr = sc.ExecuteReader();
        while (sr.Read())
        {
            list.Add(new Subtask
            {
                Id = sr.GetInt64(0),
                TaskId = sr.GetInt64(1),
                Uid = sr.IsDBNull(2) ? "" : sr.GetString(2),
                Title = sr.IsDBNull(3) ? "" : sr.GetString(3),
                IsDone = sr.GetInt32(4) != 0,
                DoneAt = ParseDate(sr, 5),
            });
        }
        return list;
    }

    private static DateTime? ParseDate(SqliteDataReader r, int i)
        => r.IsDBNull(i) ? null : DateTime.Parse(r.GetString(i), null, System.Globalization.DateTimeStyles.RoundtripKind);

    /// <param name="sample">
    /// 这是首次启动灌的**示例任务**。示例任务不是用户的数据：落库但不登记 outbox，
    /// 登录云同步后也就不会被推上服务器（引导登记同样跳过，见 SyncService.EnqueueBootstrap）。
    /// 用户亲手改动（编辑/勾选）后它才转正为普通任务，见 <see cref="UpdateTask"/> 与 <see cref="SetDone"/>。
    /// </param>
    public long InsertTask(TaskItem t, bool sample = false)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (string.IsNullOrEmpty(t.Uid))
            t.Uid = SyncJson.NewUid();
        long id;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO tasks(uuid,title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at,reminded_at,reminded_stage,is_sample)
                VALUES($u,$t,$n,$c,$p,$pr,$h,$s,$d,$sd,$rr,$dn,$da,$ca,$ra,$rs,$sa);
                SELECT last_insert_rowid();
                """;
            AddParams(cmd, t);
            cmd.Parameters.AddWithValue("$u", t.Uid);
            cmd.Parameters.AddWithValue("$sa", sample ? 1 : 0);
            id = (long)(cmd.ExecuteScalar() ?? 0L);
        }
        SaveSubtasks(c, tx, id, t);
        t.IsSample = sample;
        // 落库即登记：同事务写 outbox，保证本地状态与待推送内容一致。示例任务除外。
        if (!sample)
            EnqueueOutbox(c, tx, SyncJson.NewUid(), "task", t.Uid, "upsert", 0, SyncJson.Serialize(SyncJson.ToDto(t)));
        tx.Commit();
        t.Id = id;
        foreach (var s in t.Subtasks)
            s.TaskId = id;
        return id;
    }

    /// <param name="userInitiated">
    /// 这次写入是不是用户亲手做的（编辑、勾选）。程序自己的回写（读库时把「起始晚于结束」拉正）
    /// 传 false：它不代表用户改过这条任务，示例任务不能因此被转正。
    /// </param>
    public void UpdateTask(TaskItem t, bool userInitiated = true)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var uid = EnsureUuid(c, tx, t);
        // 时间变了 → 提醒档位清零：改完截止时间要按新时间重新走一遍提醒流程。
        var timeChanged = HasTimeChanged(c, tx, t);
        // 是不是还没被用户碰过的示例任务，以**库里**的标记为准（内存对象可能是旧快照）。
        var wasSample = IsSampleRow(c, tx, t.Id);
        // 用户亲手改了示例任务 → 转正：从这一刻起它就是用户的数据，照常同步。
        var isSample = wasSample && !userInitiated;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE tasks SET title=$t,notes=$n,category=$c,priority=$p,project=$pr,
                  has_deadline=$h,start_at=$s,due_at=$d,soft_due=$sd,repeat_rule=$rr,
                  is_done=$dn,done_at=$da,reminded_at=$ra,reminded_stage=$rs,is_sample=$sa WHERE id=$id
                """;
            AddParams(cmd, t);
            cmd.Parameters["$rs"].Value = timeChanged ? 0 : t.RemindedStage;
            if (timeChanged)
                cmd.Parameters["$ra"].Value = DBNull.Value;
            cmd.Parameters.AddWithValue("$sa", isSample ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", t.Id);
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException($"任务 {t.Id} 不存在或已被删除。");
        }
        SaveSubtasks(c, tx, t.Id, t);
        t.IsSample = isSample;
        // 没被碰过的示例任务从未上过云端：不登记 outbox，登录后也不会被推上去。
        if (!isSample)
        {
            var baseVersion = GetEntityVersion(c, tx, "task", uid);
            EnqueueOutbox(c, tx, SyncJson.NewUid(), "task", uid, "upsert", baseVersion, SyncJson.Serialize(SyncJson.ToDto(t)));
        }
        tx.Commit();
        foreach (var s in t.Subtasks)
            s.TaskId = t.Id;
    }

    public void SetDone(TaskItem t, bool done)
    {
        DateTime? doneAt = done ? t.DoneAt ?? DateTime.Now : null;
        using var c = Open();
        using var tx = c.BeginTransaction();
        var uid = EnsureUuid(c, tx, t);
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            // 勾选/取消也是用户操作：示例任务由此转正（is_sample=0），照常登记 outbox。
            cmd.CommandText = "UPDATE tasks SET is_done=$d, done_at=$da, is_sample=0 WHERE id=$id";
            cmd.Parameters.AddWithValue("$d", done ? 1 : 0);
            cmd.Parameters.AddWithValue("$da", (object?)doneAt?.ToString("o") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", t.Id);
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException($"任务 {t.Id} 不存在或已被删除。");
        }
        // 快照以数据库当前子任务为准（SetDone 不改子任务），避免把未加载的内存空列表推成空。
        var dbSubtasks = LoadSubtasks(c, t.Id);
        t.DoneAt = doneAt;
        t.IsDone = done;
        t.IsSample = false;
        var baseVersion = GetEntityVersion(c, tx, "task", uid);
        EnqueueOutbox(c, tx, SyncJson.NewUid(), "task", uid, "upsert", baseVersion, SyncJson.Serialize(SyncJson.ToDto(t, dbSubtasks)));
        tx.Commit();
    }

    /// <summary>库里的这一行是不是还没被用户碰过的示例任务。</summary>
    private static bool IsSampleRow(SqliteConnection c, SqliteTransaction tx, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT is_sample FROM tasks WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() is long v && v != 0;
    }

    /// <summary>确保任务行有同步 uuid；返回该 uuid（不存在时抛异常由调用方处理）。</summary>
    private static string EnsureUuid(SqliteConnection c, SqliteTransaction tx, TaskItem t)
    {
        var uid = t.Uid;
        if (string.IsNullOrEmpty(uid))
        {
            using (var sel = c.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT uuid FROM tasks WHERE id=$id";
                sel.Parameters.AddWithValue("$id", t.Id);
                uid = sel.ExecuteScalar() as string ?? "";
            }
            if (string.IsNullOrEmpty(uid))
            {
                uid = SyncJson.NewUid();
                using var upd = c.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = "UPDATE tasks SET uuid=$u WHERE id=$id";
                upd.Parameters.AddWithValue("$u", uid);
                upd.Parameters.AddWithValue("$id", t.Id);
                upd.ExecuteNonQuery();
            }
            t.Uid = uid;
        }
        using (var st = c.CreateCommand())
        {
            st.Transaction = tx;
            st.CommandText = "INSERT OR IGNORE INTO sync_state(entity,entity_id,server_version) VALUES('task',$e,0)";
            st.Parameters.AddWithValue("$e", uid);
            st.ExecuteNonQuery();
        }
        return uid;
    }

    /// <summary>业务事务内登记一条待推送操作（幂等键 = 每次新生成的 op_id）。</summary>
    private static void EnqueueOutbox(SqliteConnection c, SqliteTransaction tx, string opId, string entity, string entityId, string kind, long baseVersion, string? payload)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO outbox(op_id,entity,entity_id,kind,base_version,payload,created_at)
            VALUES($op,$e,$ei,$k,$bv,$p,$ca)
            """;
        cmd.Parameters.AddWithValue("$op", opId);
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$ei", entityId);
        cmd.Parameters.AddWithValue("$k", kind);
        cmd.Parameters.AddWithValue("$bv", baseVersion);
        cmd.Parameters.AddWithValue("$p", (object?)payload ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ca", DateTime.Now.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    private static long GetEntityVersion(SqliteConnection c, SqliteTransaction? tx, string entity, string entityId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT server_version FROM sync_state WHERE entity=$e AND entity_id=$ei";
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$ei", entityId);
        return cmd.ExecuteScalar() is long v ? v : 0;
    }

    public Dictionary<string, string> LoadSettings()
    {
        var d = new Dictionary<string, string>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT k,v FROM settings";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (!r.IsDBNull(0) && !r.IsDBNull(1))
                d[r.GetString(0)] = r.GetString(1);
        return d;
    }

    public void SaveSettings(IReadOnlyDictionary<string, string> values)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        // ⚠️ 顺序要紧：**先读旧值，再写新值**。
        // 之前是「先写后读」，读回来的就是刚写进去的新值，
        // 于是「旧值 == 新值」恒成立，每次都判定「没变化」而跳过入队——
        // 结果 remindEnabled 永远进不了 outbox，跨设备改了也不生效，
        // 而且不报任何错（这正是 5.2 坑清单里说的那种「不报错但功能是坏的」）。
        var changed = new List<(string Key, string Value)>();
        using (var cur = c.CreateCommand())
        {
            cur.Transaction = tx;
            cur.CommandText = "SELECT v FROM settings WHERE k=$k";
            var ck = cur.Parameters.Add("$k", SqliteType.Text);
            foreach (var pair in values)
            {
                if (!SyncJson.AccountLevelSettings.Contains(pair.Key))
                    continue;
                ck.Value = pair.Key;
                var old = cur.ExecuteScalar() as string;
                if (old == pair.Value)
                    continue;
                changed.Add((pair.Key, pair.Value));
            }
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO settings(k,v) VALUES($k,$v) ON CONFLICT(k) DO UPDATE SET v=$v";
            var key = cmd.Parameters.Add("$k", SqliteType.Text);
            var value = cmd.Parameters.Add("$v", SqliteType.Text);
            foreach (var pair in values)
            {
                key.Value = pair.Key;
                value.Value = pair.Value;
                cmd.ExecuteNonQuery();
            }
        }
        // 账号级设置键的变更与业务写入同事务登记 outbox（值没变化的跳过，避免无谓流量）。
        foreach (var (key, value) in changed)
        {
            var baseVersion = GetEntityVersion(c, tx, "setting", key);
            EnqueueOutbox(c, tx, SyncJson.NewUid(), "setting", key, "upsert", baseVersion, value);
        }
        tx.Commit();
    }

    public void DeleteTask(long id)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        // 删除前捕获 uuid、版本与示例标记：删除 op 需要前两者作为幂等与并发依据。
        string uid;
        long version;
        bool sample;
        using (var sel = c.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = "SELECT uuid, is_sample FROM tasks WHERE id=$id";
            sel.Parameters.AddWithValue("$id", id);
            using var r = sel.ExecuteReader();
            if (r.Read())
            {
                uid = r.IsDBNull(0) ? "" : r.GetString(0);
                sample = !r.IsDBNull(1) && r.GetInt32(1) != 0;
            }
            else
            {
                uid = "";
                sample = false;
            }
        }
        version = string.IsNullOrEmpty(uid) ? 0 : GetEntityVersion(c, tx, "task", uid);
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            // 先删子任务，兼容尚无外键的旧数据库。
            cmd.CommandText = "DELETE FROM subtasks WHERE task_id=$id; DELETE FROM tasks WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        if (!string.IsNullOrEmpty(uid))
        {
            // 没被碰过的示例任务从未上过云端：删它不能发 delete，否则服务器会记一条无中生有的删除。
            if (!sample)
                EnqueueOutbox(c, tx, SyncJson.NewUid(), "task", uid, "delete", version, null);
            using (var st = c.CreateCommand())
            {
                st.Transaction = tx;
                st.CommandText = "DELETE FROM sync_state WHERE entity='task' AND entity_id=$e";
                st.Parameters.AddWithValue("$e", uid);
                st.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    private static void SaveSubtasks(SqliteConnection c, SqliteTransaction tx, long taskId, TaskItem t)
    {
        using (var d = c.CreateCommand())
        {
            d.Transaction = tx;
            d.CommandText = "DELETE FROM subtasks WHERE task_id=$id";
            d.Parameters.AddWithValue("$id", taskId);
            d.ExecuteNonQuery();
        }
        foreach (var s in t.Subtasks)
        {
            if (string.IsNullOrEmpty(s.Uid))
                s.Uid = SyncJson.NewUid();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO subtasks(uid,task_id,title,is_done,done_at) VALUES($u,$tid,$ti,$i,$da)";
            cmd.Parameters.AddWithValue("$u", s.Uid);
            cmd.Parameters.AddWithValue("$tid", taskId);
            cmd.Parameters.AddWithValue("$ti", s.Title);
            cmd.Parameters.AddWithValue("$i", s.IsDone ? 1 : 0);
            cmd.Parameters.AddWithValue("$da", (object?)s.DoneAt?.ToString("o") ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>绑定任务字段参数。本地写入带提醒状态；服务器来的变更不带（提醒状态是设备本地的）。</summary>
    private static void AddParams(SqliteCommand cmd, TaskItem t, bool includeReminder = true)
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
        if (!includeReminder)
            return;
        cmd.Parameters.AddWithValue("$ra", (object?)t.RemindedAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rs", t.RemindedStage);
    }

    /// <summary>
    /// 判断这次更新有没有改到「影响提醒的时间字段」。
    ///
    /// 改了就得把提醒档位清零：不然任务被改到 3 天后，档位还停在旧的
    /// 「已提醒到第 4 档」，新时间点的提醒就再也不会响了。
    /// </summary>
    private static bool HasTimeChanged(SqliteConnection c, SqliteTransaction tx, TaskItem t)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT has_deadline, start_at, due_at, soft_due FROM tasks WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", t.Id);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            return false;
        var oldHasDeadline = r.GetInt32(0) != 0;
        var oldStart = ParseDate(r, 1);
        var oldDue = ParseDate(r, 2);
        var oldSoft = ParseDate(r, 3);
        return oldHasDeadline != t.HasDeadline
            || oldStart != t.StartAt
            || oldDue != t.DueAt
            || oldSoft != t.SoftDue;
    }

    /// <summary>
    /// 只更新提醒状态（已提醒到第几档 + 提醒时刻），不动任务正文、也不进同步队列。
    ///
    /// 提醒状态是**设备本地**的：
    ///   · 不参与同步（SyncJson 的 DTO 里没有这个字段），
    ///     否则另一台设备提醒过，本机就再也不会响；
    ///   · 不走 UpdateTask（那会把一次提醒变成一次同步推送，
    ///     一个任务能凭空多出 6 个版本变动）。
    /// </summary>
    public void UpdateReminderState(long id, int stage, DateTime? remindedAt)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE tasks SET reminded_stage=$rs, reminded_at=$ra WHERE id=$id";
        cmd.Parameters.AddWithValue("$rs", stage);
        cmd.Parameters.AddWithValue("$ra", (object?)remindedAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /* ---------------- 4.0：服务端变更应用（pull 通道，不回环 outbox） ---------------- */

    /// <summary>把一条拉取到的服务器任务变更写入本地（服务器胜出语义）。</summary>
    public void ApplyServerTask(string uid, ServerTaskDto dto, long version)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var task = SyncJson.FromDto(dto, uid);
        long id;
        using (var sel = c.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = "SELECT id FROM tasks WHERE uuid=$u";
            sel.Parameters.AddWithValue("$u", uid);
            id = sel.ExecuteScalar() is long v ? v : 0;
        }
        if (id == 0)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO tasks(uuid,title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at)
                    VALUES($u,$t,$n,$c,$p,$pr,$h,$s,$d,$sd,$rr,$dn,$da,$ca);
                    SELECT last_insert_rowid();
                    """;
                AddParams(cmd, task, includeReminder: false);
                cmd.Parameters.AddWithValue("$u", uid);
                id = (long)(cmd.ExecuteScalar() ?? 0L);
            }
        }
        else
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE tasks SET title=$t,notes=$n,category=$c,priority=$p,project=$pr,
                      has_deadline=$h,start_at=$s,due_at=$d,soft_due=$sd,repeat_rule=$rr,
                      is_done=$dn,done_at=$da,created_at=$ca,is_sample=0 WHERE id=$id
                    """;
                // ⚠️ 这里**不能**写 reminded_at / reminded_stage：
                // 提醒状态是设备本地的，服务器上的值属于另一台设备。
                // 覆盖过去等于「别的设备提醒过，本机就别提醒了」——
                // 这正是 2026-12「Windows 端响过、mac 端毫无反应」的根因。
                AddParams(cmd, task, includeReminder: false);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
        }
        // 子任务整组替换（按服务器快照）；本地 id 重建，uid 保留服务器值（空 uid 由 SaveSubtasks 补一个）。
        SaveSubtasks(c, tx, id, task);
        SetEntityVersion(c, tx, "task", uid, version);
        tx.Commit();
    }

    /// <summary>应用服务器删除：按 uuid 删本地行与同步状态（未同步过的本地行不受影响）。</summary>
    public void ApplyServerDelete(string entity, string entityId)
    {
        // 设备级（外观）设置键只存本机：服务器上的旧删除一律忽略，否则会抹掉本机外观。
        if (entity == "setting" && SyncJson.LocalOnlySettings.Contains(entityId))
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (entity == "task")
        {
            using (var sel = c.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT id FROM tasks WHERE uuid=$u";
                sel.Parameters.AddWithValue("$u", entityId);
                var id = sel.ExecuteScalar() is long v ? v : 0;
                if (id != 0)
                {
                    using var d = c.CreateCommand();
                    d.Transaction = tx;
                    d.CommandText = "DELETE FROM subtasks WHERE task_id=$id; DELETE FROM tasks WHERE id=$id;";
                    d.Parameters.AddWithValue("$id", id);
                    d.ExecuteNonQuery();
                }
            }
        }
        else if (entity == "setting")
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM settings WHERE k=$k";
                cmd.Parameters.AddWithValue("$k", entityId);
                cmd.ExecuteNonQuery();
            }
        }
        using (var st = c.CreateCommand())
        {
            st.Transaction = tx;
            st.CommandText = "DELETE FROM sync_state WHERE entity=$e AND entity_id=$ei";
            st.Parameters.AddWithValue("$e", entity);
            st.Parameters.AddWithValue("$ei", entityId);
            st.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>应用服务器设置变更（仅账号级键）。</summary>
    public void ApplyServerSetting(string key, string value, long version)
    {
        // 设备级（外观）设置键不接受回灌：另一台设备或服务器上的旧值不得覆盖本机外观。
        if (SyncJson.LocalOnlySettings.Contains(key))
            return;
        if (!SyncJson.AccountLevelSettings.Contains(key))
            return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO settings(k,v) VALUES($k,$v) ON CONFLICT(k) DO UPDATE SET v=$v";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
        SetEntityVersion(c, tx, "setting", key, version);
        tx.Commit();
    }

    /// <summary>更新实体已知的服务端版本（pull/ack 后调用）。</summary>
    public void SetEntityVersion(string entity, string entityId, long version)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        SetEntityVersion(c, tx, entity, entityId, version);
        tx.Commit();
    }

    private static void SetEntityVersion(SqliteConnection c, SqliteTransaction tx, string entity, string entityId, long version)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_state(entity,entity_id,server_version) VALUES($e,$ei,$v)
            ON CONFLICT(entity,entity_id) DO UPDATE SET server_version=$v
            """;
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$ei", entityId);
        cmd.Parameters.AddWithValue("$v", version);
        cmd.ExecuteNonQuery();
    }

    /// <summary>查询实体当前已知的服务端版本（push 时作为 base_version）。</summary>
    public long GetEntityVersion(string entity, string entityId)
    {
        using var c = Open();
        return GetEntityVersion(c, null, entity, entityId);
    }

    /// <summary>
    /// 换账号时清空旧账号的本地业务数据与同步状态（游标由调用方重置）。
    ///
    /// 业务表必须一起清：否则旧账号的任务/设置会以「从未同步」（版本 0）被引导上传到新账号
    /// （跨账号数据泄露）。旧账号未推送的本地修改由调用方先归档进 sync_conflicts。
    /// 设备级（外观）设置属于本机，保留不动；账号级设置键（<see cref="SyncJson.AccountLevelSettings"/>）
    /// 随账号清空，新账号的数据由 cursor=0 的全量拉取带回来。
    /// </summary>
    public void WipeForAccountSwitch()
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            // subtasks 有 ON DELETE CASCADE（Open() 里 foreign_keys=ON），这里仍显式清一次，
            // 免得历史库没开外键时留下孤儿行。
            cmd.CommandText = "DELETE FROM subtasks; DELETE FROM tasks; DELETE FROM sync_state; DELETE FROM outbox;";
            cmd.ExecuteNonQuery();
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM settings WHERE k=$k";
            var p = cmd.Parameters.Add("$k", SqliteType.Text);
            foreach (var key in SyncJson.AccountLevelSettings)
            {
                p.Value = key;
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    /// <summary>
    /// 清掉设备级（外观）设置键在同步层留下的历史痕迹：旧版本把它们当账号级键推过，
    /// 升级后这些键不再同步，残留的 outbox 行会再上传一次、sync_state 版本会造成误判，
    /// 因此启动时一次性清掉。本机 settings 表里的值原样保留。
    /// </summary>
    public void PurgeLocalOnlySettingOps()
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        // 表名为固定字面量，不含外部输入。
        foreach (var table in new[] { "outbox", "sync_state" })
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM {table} WHERE entity='setting' AND entity_id=$k";
            var p = cmd.Parameters.Add("$k", SqliteType.Text);
            foreach (var key in SyncJson.LocalOnlySettings)
            {
                p.Value = key;
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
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
