import sqlite3, os, sys
db = os.path.expandvars(r'%LOCALAPPDATA%\DayBar\daybar.db')
key, val = sys.argv[1], sys.argv[2]
c = sqlite3.connect(db)
cols = [r[1] for r in c.execute('pragma table_info(settings)')]
print('columns:', cols)
c.execute(f'update settings set "{cols[1]}"=? where "{cols[0]}"=?', (val, key))
c.commit()
print(c.execute('select * from settings').fetchall())