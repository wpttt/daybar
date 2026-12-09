import os, sqlite3
p = os.path.expandvars(r"%LOCALAPPDATA%\DayBar\daybar.db")
c = sqlite3.connect(p)
vals = {"sidebarX": "1596", "sidebarHeightTodo": "640", "sidebarHeightCalendar": "640"}
for k, v in vals.items():
    c.execute("update settings set v=? where k=?", (v, k))
c.commit()
print(c.execute("select k,v from settings").fetchall())
c.close()