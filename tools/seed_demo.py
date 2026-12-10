import argparse
import datetime
import os
import sqlite3
import tempfile
from pathlib import Path


def parse_args():
    default_db = Path(tempfile.gettempdir()) / "DayBar" / "seed_demo.db"
    parser = argparse.ArgumentParser(description="Populate an isolated DayBar demo database.")
    parser.add_argument("--db", type=Path, default=default_db, help="Database path (defaults to a temporary demo database).")
    parser.add_argument("--yes", action="store_true", help="Required before replacing any existing database or targeting the real DayBar database.")
    args = parser.parse_args()
    args.db = args.db.expanduser().resolve()

    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        real_db = (Path(local_app_data) / "DayBar" / "daybar.db").resolve()
        if (args.db.exists() or args.db == real_db) and not args.yes:
            parser.error("Refusing to replace an existing/real database without --yes. Prefer a new isolated --db path.")
    return args


def backup_database(path):
    if not path.exists():
        return None
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    backup_path = path.with_name(f"{path.stem}.before-seed-{stamp}{path.suffix}")
    with sqlite3.connect(path) as source, sqlite3.connect(backup_path) as target:
        source.backup(target)
    return backup_path


def ensure_schema(connection):
    connection.executescript("""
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
          task_id INTEGER NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
          title TEXT NOT NULL,
          is_done INTEGER DEFAULT 0,
          done_at TEXT
        );
        CREATE TABLE IF NOT EXISTS settings(
          k TEXT PRIMARY KEY,
          v TEXT
        );
        """)
    columns = {row[1] for row in connection.execute("PRAGMA table_info(tasks)")}
    if "reminded_at" not in columns:
        connection.execute("ALTER TABLE tasks ADD COLUMN reminded_at TEXT")
    columns = {row[1] for row in connection.execute("PRAGMA table_info(subtasks)")}
    if "done_at" not in columns:
        connection.execute("ALTER TABLE subtasks ADD COLUMN done_at TEXT")
    connection.execute("CREATE INDEX IF NOT EXISTS ix_subtasks_task_id ON subtasks(task_id)")


def main():
    args = parse_args()
    path = args.db
    path.parent.mkdir(parents=True, exist_ok=True)

    if path.exists():
        backup_path = backup_database(path)
        if backup_path:
            print(f"backup: {backup_path}")

    now = datetime.datetime.now().replace(microsecond=0, minute=0, second=0)
    today0 = datetime.datetime.combine(datetime.date.today(), datetime.time(0, 0))

    def iso(value):
        return value.isoformat() if value else None

    rows = [
        ("确认 Q4 预算表（财务复核）", "工作", 2, True, now - datetime.timedelta(hours=4), now + datetime.timedelta(hours=2), None, False),
        ("评审会：新版本文档稿", "工作", 2, True, None, now - datetime.timedelta(hours=2), None, False),
        ("整理本周工作小结", "工作", 1, False, None, None, today0 + datetime.timedelta(days=2), False),
        ("回复客户合同条款", "工作", 1, True, None, today0 + datetime.timedelta(days=1, hours=10), None, False),
        ("预约体检", "生活", 1, True, now + datetime.timedelta(days=1, hours=2), today0 + datetime.timedelta(days=2, hours=9), None, False),
        ("学习 Avalonia 布局系统", "学习", 1, False, None, None, None, False),
        ("采购办公用品", "生活", 1, False, None, None, None, False),
        ("更新周报模板", "学习", 1, False, None, None, today0 + datetime.timedelta(days=4), False),
        ("跨天项目：需求梳理", "工作", 2, True, today0 - datetime.timedelta(days=1, hours=14), today0 + datetime.timedelta(days=2, hours=18), None, False),
        ("写单元测试", "学习", 1, False, None, None, today0 + datetime.timedelta(days=3), True),
        ("调研日历工具", "学习", 1, False, None, None, None, True),
        ("修复桌面常驻条透明度", "工作", 2, True, now - datetime.timedelta(days=1, hours=6), now - datetime.timedelta(hours=1), None, True),
    ]

    # The context manager commits only after every operation succeeds; any exception rolls back.
    with sqlite3.connect(path) as connection:
        ensure_schema(connection)
        connection.execute("PRAGMA foreign_keys=ON")
        connection.execute("DELETE FROM subtasks")
        connection.execute("DELETE FROM tasks")
        for title, category, priority, has_deadline, start, due, soft_due, done in rows:
            connection.execute(
                "INSERT INTO tasks(title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at) "
                "VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
                (title, "", category, priority, None, 1 if has_deadline else 0,
                 iso(start), iso(due), iso(soft_due), None, 1 if done else 0,
                 iso(now - datetime.timedelta(hours=5)) if done else None,
                 iso(now - datetime.timedelta(days=2))))
        for key, value in [("sidebarCalendarMode", "0"), ("darkTheme", "0")]:
            connection.execute("INSERT OR IGNORE INTO settings(k,v) VALUES(?,?)", (key, value))
        count = connection.execute("SELECT count(*) FROM tasks").fetchone()[0]

    print(f"database: {path}")
    print(f"tasks: {count}")


if __name__ == "__main__":
    main()
