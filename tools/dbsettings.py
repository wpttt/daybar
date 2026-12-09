import sqlite3, os
db = os.path.expandvars(r'%LOCALAPPDATA%\DayBar\daybar.db')
c = sqlite3.connect(db)
tables = [r[0] for r in c.execute("select name from sqlite_master where type='table'")]
print(tables)
for t in tables:
    if 'set' in t.lower():
        for row in c.execute(f'select * from "{t}"'):
            print(row)