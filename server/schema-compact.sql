CREATE TABLE IF NOT EXISTS users(id TEXT PRIMARY KEY, email TEXT NOT NULL UNIQUE, display_name TEXT, password_hash TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS tasks(id TEXT PRIMARY KEY, user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE, title TEXT NOT NULL, notes TEXT NOT NULL DEFAULT '', category TEXT NOT NULL DEFAULT '', priority INTEGER NOT NULL DEFAULT 1, project TEXT, has_deadline INTEGER NOT NULL DEFAULT 0, start_at TEXT, due_at TEXT, soft_due TEXT, repeat_rule TEXT, is_done INTEGER NOT NULL DEFAULT 0, done_at TEXT, reminded_at TEXT, created_at TEXT, subtasks TEXT NOT NULL DEFAULT '[]', version INTEGER NOT NULL, updated_at TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS ix_tasks_user_done ON tasks(user_id, is_done, due_at);
CREATE TABLE IF NOT EXISTS settings_kv(user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE, k TEXT NOT NULL, v TEXT NOT NULL, version INTEGER NOT NULL, updated_at TEXT NOT NULL, PRIMARY KEY (user_id, k));
CREATE TABLE IF NOT EXISTS change_log(seq INTEGER PRIMARY KEY, user_id TEXT NOT NULL, entity TEXT NOT NULL, entity_id TEXT NOT NULL, op TEXT NOT NULL, payload TEXT, origin TEXT UNIQUE, result TEXT NOT NULL, created_at TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS ix_change_user_seq ON change_log(user_id, seq);
CREATE INDEX IF NOT EXISTS ix_change_entity ON change_log(user_id, entity, entity_id, seq);
CREATE INDEX IF NOT EXISTS ix_change_created ON change_log(created_at);
