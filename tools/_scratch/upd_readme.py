from pathlib import Path

p = Path("README.md")
s = p.read_text(encoding="utf-8")

s = s.replace("| `DAYBAR_SIDEBAR_CAL=1` | 常驻条以月历形态启动 |\n", "")

s = s.replace("""  mockups/               交互草图与验收截图（v2_*.png 为 v3.2 实拍）""",
"""  mockups/设计稿/         早期交互草图（fig02–fig09 渲染）
  mockups/live/           v3.3 真机截图：sidebar-todo / calendar / gantt / review / all-tasks / settings / editor / editor-subtasks""")

s = s.replace("""  Views/MonthCalendar.cs     月历控件（工作台与常驻条共用，跨天连条自绘）
  Views/SidebarWindow.cs     常驻条（待办 / 月历、拖动缩放、自绘右键菜单）""",
"""  Views/MonthCalendar.cs     月历控件（工作台视图，跨天连条、跨周分行自绘）
  Views/SidebarWindow.cs     常驻条（只做待办：拖动缩放、锁定、自绘右键菜单）""")

s = s.replace("""## 运行 / 构建""",
"""## 界面

| 常驻条（待办） | 工作台·日历 |
|---|---|
| ![常驻条](docs/mockups/live/sidebar-todo.png) | ![日历](docs/mockups/live/calendar.png) |

| 甘特 | 回顾 |
|---|---|
| ![甘特](docs/mockups/live/gantt.png) | ![回顾](docs/mockups/live/review.png) |

| 任务编辑 | 子任务 |
|---|---|
| ![编辑](docs/mockups/live/editor.png) | ![子任务](docs/mockups/live/editor-subtasks.png) |

## 运行 / 构建""")

p.write_text(s, encoding="utf-8")
print("readme updated")
