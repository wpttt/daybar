import sqlite3, os

db = os.path.expandvars(r'%LOCALAPPDATA%\DayBar\daybar.db')
c = sqlite3.connect(db)
c.execute("update settings set v = '1' where k = 'sidebarLocked'")
c.commit()
for row in c.execute("select k, v from settings where k like 'sidebar%'"):
    print(row)