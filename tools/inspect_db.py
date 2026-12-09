import sqlite3, os

db = os.path.expandvars(r'%LOCALAPPDATA%\DayBar\daybar.db')
c = sqlite3.connect(db)
tables = [r[0] for r in c.execute("select name from sqlite_master where type='table'")]
print('tables:', tables)
print('settings:', list(c.execute("select key,value from settings where key like 'sidebar%' order by key")))
print('tasks:', list(c.execute("select id,title,done,start_at,due_at from tasks order by id")))