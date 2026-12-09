import sqlite3, datetime, os, sys
p = os.path.join(os.environ['LOCALAPPDATA'], 'DayBar', 'daybar.db')
c = sqlite3.connect(p)
cur = c.cursor()
now = datetime.datetime.now().replace(microsecond=0).replace(minute=0, second=0)
today0 = datetime.datetime.combine(datetime.date.today(), datetime.time(0, 0))

def iso(d):
    return d.isoformat()

# 清空演示数据
cur.execute("DELETE FROM tasks")
cur.execute("DELETE FROM subtasks")

rows = [
    # title, cat, pri, has_dl, start, due, soft, done
    ("确认 Q4 预算表（财务复核）", "工作", 2, True, now - datetime.timedelta(hours=4), now + datetime.timedelta(hours=2), None, False),
    ("评审会：新版本文档稿", "工作", 2, True, None, now - datetime.timedelta(hours=2), None, False),
    ("整理本周工作小结", "工作", 1, False, None, None, today0 + datetime.timedelta(days=2), False),
    ("回复客户合同条款", "工作", 1, True, None, today0 + datetime.timedelta(days=1, hours=10), None, False),
    ("预约体检", "生活", 1, True, now + datetime.timedelta(days=1, hours=2), today0 + datetime.timedelta(days=2, hours=9), None, False),
    ("学习 Avalonia 布局系统", "学习", 1, False, None, None, None, False),
    ("采购办公用品", "生活", 1, False, None, None, None, False),
    ("更新周报模板", "学习", 1, False, today0 + datetime.timedelta(days=4), today0 + datetime.timedelta(days=6), None, False),
    ("跨天项目：需求梳理", "工作", 2, True, today0 - datetime.timedelta(days=1, hours=14), today0 + datetime.timedelta(days=2, hours=18), None, False),
    ("写单元测试", "学习", 1, False, None, None, today0 + datetime.timedelta(days=3), True),
    ("调研日历工具", "学习", 1, False, None, None, None, True),
    ("修复桌面常驻条透明度", "工作", 2, True, now - datetime.timedelta(days=1, hours=6), now - datetime.timedelta(hours=1), None, True),
]

for t in rows:
    cur.execute(
        "INSERT INTO tasks(title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,is_done,done_at,created_at) "
        "VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (t[0], "", t[1], t[2], None, 1 if t[3] else 0,
         iso(t[4]) if t[4] else None, iso(t[5]) if t[5] else None, iso(t[6]) if t[6] else None,
         None, 1 if t[7] else 0, iso(now - datetime.timedelta(hours=5)) if t[7] else None, iso(now - datetime.timedelta(days=2))))

# 一些设置（保留已有，仅确保关键项存在）
for k, v in [("sidebarCalendarMode", "0"), ("darkTheme", "0")]:
    cur.execute("INSERT OR IGNORE INTO settings(k,v) VALUES(?,?)", (k, v))

c.commit()
print("tasks:", cur.execute("select count(*) from tasks").fetchone()[0])