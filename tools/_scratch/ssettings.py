import os, sqlite3, sys

p = os.path.expandvars(r"%LOCALAPPDATA%\DayBar\daybar.db")
con = sqlite3.connect(p)
cols = [r[1] for r in con.execute("pragma table_info(settings)")]
print("settings columns:", cols)
kcol = "key" if "key" in cols else "k"
vcol = "value" if "value" in cols else "v"
if len(sys.argv) > 1 and sys.argv[1] == "set":
    for pair in sys.argv[2:]:
        k, _, v = pair.partition("=")
        con.execute(f"insert into settings({kcol},{vcol}) values(?,?) on conflict({kcol}) do update set {vcol}=excluded.{vcol}", (k, v))
    con.commit()
for k, v in con.execute(f"select {kcol},{vcol} from settings order by {kcol}"):
    if any(s in str(k).lower() for s in ("sidebar", "opacity", "blur", "font", "text")):
        print(f"{k} = {v}")
con.close()
