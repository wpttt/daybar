import shutil
from pathlib import Path

tools = Path(r"F:\GitProject\note\tools")
scratch = tools / "_scratch"
scratch.mkdir(exist_ok=True)

keep = {
    "cap.ps1", "click.ps1", "rclick.ps1", "dblclick.ps1", "move.ps1", "drag.ps1",
    "dumpwins.ps1", "focus.ps1", "focus_at.ps1", "hit.ps1", "run.ps1", "shot.ps1",
    "top_wb.ps1", "restore_wb.ps1", "type_into.ps1", "type_keys.ps1", "zoom.ps1", "zoom2.ps1",
    "setdb.py", "dbsettings.py", "inspect_db.py", "seed_demo.py", "make_logo.py", "lock_bar.py",
    "_scratch",
}

moved = []
for p in tools.iterdir():
    if p.name in keep:
        continue
    dest = scratch / p.name
    if dest.exists():
        dest.unlink()
    shutil.move(str(p), str(dest))
    moved.append(p.name)

print("kept:", len([p for p in tools.iterdir() if p.name in keep]) - 1, "moved:", len(moved))
print("sample:", moved[:6])
