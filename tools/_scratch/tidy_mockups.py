import os
import shutil
from pathlib import Path

base = Path(r"F:\GitProject\note\docs\mockups")
design = base / "设计稿"
live = base / "live"
design.mkdir(exist_ok=True)
live.mkdir(exist_ok=True)

# 1) 设计稿（早期渲染图）归档
for n in ["02_贴边竖条_待办模式.png", "03_贴边竖条_月历模式.png", "04_主界面_日历视图.png",
          "05_主界面_甘特图视图.png", "06_主界面_回顾与总结.png", "07_新建任务_时间可选.png",
          "08_设置_常驻形态与同步.png", "09_快捷录入_自然语言.png", "mock_sidebar_todo.png"]:
    p = base / n
    if p.exists():
        shutil.move(str(p), str(design / n))

# 2) 实拍图归档（v3.3 验收）
rename = {
    "w3.png": "sidebar-todo.png",
    "editor_new.png": "editor.png",
    "editor_sub.png": "editor-subtasks.png",
    "view3.png": "calendar.png",
}
for src, dst in rename.items():
    p = base / src
    if p.exists():
        shutil.move(str(p), str(live / dst))

# 3) 删除调试截图
deleted = []
for p in base.iterdir():
    if p.is_file() and p.suffix.lower() == ".png":
        p.unlink()
        deleted.append(p.name)

print("design:", len(list(design.glob('*.png'))), "live:", len(list(live.glob('*.png'))), "deleted:", len(deleted))
print("deleted sample:", deleted[:8])
