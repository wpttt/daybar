-- DayBar 4.0 服务端 schema（D1 / SQLite）
-- 在 Cloudflare 控制台 D1 Console 里整体粘贴执行一次即可（幂等：IF NOT EXISTS）。
-- 客户端本地 schema 不在其中：本地库由客户端自动迁移（见 src/DayBar/Services/Store.cs）。

CREATE TABLE IF NOT EXISTS users(
  id            TEXT PRIMARY KEY,            -- 客户端无关的 UUID
  email         TEXT NOT NULL UNIQUE,
  display_name  TEXT,
  password_hash TEXT NOT NULL,               -- pbkdf2$sha256$<iter>$<salt>$<hash>
  created_at    TEXT NOT NULL,
  updated_at    TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS tasks(
  id          TEXT PRIMARY KEY,              -- 客户端生成的 UUID（hex 32）
  user_id     TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  title       TEXT NOT NULL,
  notes       TEXT NOT NULL DEFAULT '',
  category    TEXT NOT NULL DEFAULT '',
  priority    INTEGER NOT NULL DEFAULT 1,
  project     TEXT,
  has_deadline INTEGER NOT NULL DEFAULT 0,
  start_at    TEXT,
  due_at      TEXT,
  soft_due    TEXT,
  repeat_rule TEXT,
  is_done     INTEGER NOT NULL DEFAULT 0,
  done_at     TEXT,
  reminded_at TEXT,
  created_at  TEXT,
  subtasks    TEXT NOT NULL DEFAULT '[]',    -- JSON 数组快照：[{uid,title,is_done,done_at}]
  version     INTEGER NOT NULL,              -- 该实体最新版本 = 写入它的 change_log.seq
  updated_at  TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_tasks_user_done ON tasks(user_id, is_done, due_at);

CREATE TABLE IF NOT EXISTS settings_kv(
  user_id    TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  k          TEXT NOT NULL,
  v          TEXT NOT NULL,
  version    INTEGER NOT NULL,
  updated_at TEXT NOT NULL,
  PRIMARY KEY (user_id, k)
);

CREATE TABLE IF NOT EXISTS change_log(
  seq       INTEGER PRIMARY KEY,             -- 全局单调；同步游标（按 user 过滤使用）
  user_id   TEXT NOT NULL,
  entity    TEXT NOT NULL,                   -- 'task' | 'setting'
  entity_id TEXT NOT NULL,
  op        TEXT NOT NULL,                   -- 'upsert' | 'delete'
  payload   TEXT,                            -- upsert: {"version":N,"data":{...}}；delete: NULL
  origin    TEXT UNIQUE,                     -- 客户端 op_id：幂等重放依据
  result    TEXT NOT NULL,                   -- 首次结果（重放时原样返回）
  created_at TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_change_user_seq ON change_log(user_id, seq);
-- 压缩（compactChangeLog）用：按实体找「有没有更新行」，以及按时间筛出超过保留期的行
CREATE INDEX IF NOT EXISTS ix_change_entity ON change_log(user_id, entity, entity_id, seq);
CREATE INDEX IF NOT EXISTS ix_change_created ON change_log(created_at);
