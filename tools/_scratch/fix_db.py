import sqlite3, os

db = os.path.expandvars(r'%LOCALAPPDATA%\DayBar\daybar.db')
c = sqlite3.connect(db)
c.execute("update settings set v='0.72' where k='sidebarOpacity'")
c.execute("update settings set v='0' where k='sidebarLocked'")
c.execute("update tasks set is_done=0, done_at=null where title like '%周报模板%'")
c.commit()
print('settings:', list(c.execute("select k,v from settings where k in ('sidebarOpacity','sidebarLocked','sidebarBlur','sidebarCalendarMode')")))
print('tasks:', list(c.execute("select id,title,is_done,start_at,due_at from tasks order by id")))
print('subtasks:', list(c.execute("select task_id,title,is_done from subtasks")))