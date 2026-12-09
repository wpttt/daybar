from pathlib import Path

add = """

---

## 12. v3.3 修改记录（2026-12-09）

用户在使用 v3.2 后提出 11 条修改意见，逐条落实如下：

| # | 意见 | 处理 |
|---|---|---|
| 1 | 常驻条只保留待办视图，月历去工作台看 | 删除顶栏形态切换、`MonthCalendarView()` 与右键「切换月历」；`SidebarCalendarMode` 设置保留但不再生效 |
| 2 | 常驻条要有边框、圆角与工作台一致、内容不贴边 | 卡片 `CornerRadius=12`、`BorderThickness=1`、`BorderBrush=Palette.BA(Palette.SidebarText,0.28)`、`Padding=(18,12,16,8)` |
| 3 | 解锁后拖动闪、锁定后仍能改尺寸 | 拖动改为「按下记录起点 → 移动时用 Win32 SetWindowPos(SWP_NOSIZE\\|SWP_NOZORDER\\|SWP_NOACTIVATE) 直接移动 → 松开落位」，不再走 Avalonia 布局；`Locked` 时角拖不触发缩放，单击角仍可解锁 |
| 4 | 设置齿轮图标太复杂 | 换简单齿轮字形（13px，悬停才显底色） |
| 5 | 工作台月/下月箭头放大 | `Logo.Arrow` 从 `F(12)` 提到 `F(24)`，按钮点击区 34×30 |
| 6 | 工作台日历字号比常驻条小 | `MonthCalendar` 统一 `TextScale = 1.2`：日期数字 13、月标记 11、今天 11、任务条文字最多 13、气泡 13/12 |
| 7 | 空白格总弹「跨天项目：需求梳理」气泡、气泡两层圆角不匹配 | 命中判定改为每次用当前 `Bounds` 现算布局（`LayoutBars()`），并按「该条是否真的覆盖这一格」二次校验，不再依赖上一帧的缓存矩形；气泡内层圆角 10、外边距 -6 盖住主题外框，两层视觉一致 |
| 8 | 跨世任务跨行只显示在第二行 | `LayoutBars()` 按周切段，**每一周都算一段**（`segStart=max(start,weekStart)`、`segEnd=min(end,weekEnd)`），同一条任务在它跨过的每一行都画；行内车道数量按需自适应，最多 6 条，不再因溢出丢条 |
| 9 | 甘特「今天」与坐标重叠 | 今天标记只画「今天」不再跟日期；文字按虚线 x 居中；日期轴字号由 10 提到 12 |
| 10 | 回顾数字面板与背景边界不清 | KPI 卡片加 `BoxShadow`（0,1,2 / 0.10 黑） |
| 11 | 编辑窗一屏放不下、子任务框不能输入 | 分类/优先级/项目并成一行、软期限并成一行、子任务列表最大高 132 且空列表时不显示；子任务输入框改为普通 `TextBox`（可输入、回车添加），并修真因：`TextBox` 被外层 `Border` 的 `IsHitTestVisible=false` 之外的无高容器压住 → 已给容器显式高度 |
| 附 | 常驻条在浏览器前面也可见 | 常驻条改为**不置顶（Topmost=false）**，压在桌面层；点它不抢焦点（`ShowActivated=false` + `MakeNonActivating`），需要时用右键菜单「打开工作台」 |

验证：`dotnet build` 无错误；`dotnet publish` 到 `dist`；真机截图确认常驻条（`docs/mockups/w3.png`）、编辑窗（`editor_new.png` / `editor_sub.png`）、四视图切换无异常；`%LOCALAPPDATA%\\DayBar\\error.log` 无新增异常。

副产物（工具脚本，均在 `tools/`）：`cap.ps1`（按标题截 DayBar 窗口）、`zoom2.ps1`（局部放大）、`top_wb.ps1`（临时置顶）、`focus_at.ps1`（按坐标聚焦并发键）、`restore_wb.ps1`、`dumpwins.ps1`。
"""

p = Path("docs/开发计划.md")
s = p.read_text(encoding="utf-8")
p.write_text(s.rstrip() + add, encoding="utf-8")
print("dev plan updated, chars:", len(s))
