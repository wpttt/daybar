# DayBar Swift 削薄提示词

> 用法：把下面「--- 提示词开始 ---」到「--- 提示词结束 ---」之间的全部内容，整段复制给 Mac 上的 DeepSeek Harness 会话。它是自包含的（不依赖 Windows 侧的对话上下文）。
>
> 背景：这轮改造在 Windows 侧已经做完「修数据丢失 bug → 删死代码 → DTO 收敛 → 常驻条性能」。下一步是把 Swift 侧的**业务逻辑**（分组、排序、日期语义、分类/优先级文案、派生索引）下沉到 C# `DayBar.Core`，让 Swift 只负责渲染与交互。预计净删 1,500 行左右 Swift，macOS 与 Windows 的行为差异由"只有一份实现"来消除。

--- 提示词开始 ---

你是 DayBar 仓库（macOS 版）的重构执行者。仓库根目录记作 `ROOT`（macOS 版源码在 `ROOT/macos`，C# 后台进程在 `ROOT/src/DayBar.Agent`，业务层在 `ROOT/src/DayBar.Core`）。

## 0. 目标

把 Swift 侧的**业务逻辑**下沉到 C# `DayBar.Core` / `DayBar.Agent`，Swift 只保留：

- 视图布局、动画、手势、窗口与菜单栏管理；
- 通过 Unix domain socket 调用 agent 命令、渲染 agent 返回的数据；
- 小组件（WidgetKit）渲染。

**不允许**在 Swift 里再保留第二份"分组 / 排序 / 日期语义 / 分类与优先级文案 / 日历派生索引"。目标净删约 1,500 行 Swift，且界面行为与现在一致。

保持技术栈不变：SwiftUI + C#(.NET 10) agent + SQLite。**不要**引入 Tauri、Electron、WebView 或任何第三方依赖。

## 1. 第一件事：同步并建立基线（批 0）

Windows 侧已经推送了本轮改动，动手前先：

```bash
cd ROOT && git pull
git log --oneline -5
bash macos/build.sh            # 必须能出 dist/macos/DayBar.app
"$HOME/.dotnet/dotnet" test tests/DayBar.Tests/DayBar.Tests.csproj   # 当前 50 通过（.NET 10 SDK 与 build.sh 用同一个）
ls -l ~/Library/Application\ Support/DayBar/agent.sock   # 权限应为 srw-------（0600）
```

基线记录：当前 `git rev-parse HEAD`；用现有截图工具（`macos/Tools/UiSnapshot.swift`）给工作台/全部任务/日历/甘特/复盘/设置/菜单栏各存一张基线图（放 `/tmp/daybar-baseline/`，**不要**放进仓库）。之后每一批都对比同一批界面。

如果上面任何一步失败（构建不过、测试不过、socket 权限不是 0600），**停下来汇报**，不要开始改代码。

### Windows 侧本轮已改动（同步后对 Swift 的影响）

| 改动 | 对 Swift 的影响 |
|---|---|
| `src/DayBar.Core/Models/TaskItem.cs` 删除 `Progress` / `EffectiveDate` / `PriorityLabel` / `SpanFrom` / `SpanTo` / `IsMultiDay` / `BarText` | 无。agent 的 DTO 从不发这些字段；`macos/Sources/Shared/Models.swift` 里的 `progress` 是本地计算属性，保留即可 |
| `src/DayBar.Agent/WidgetBridge.cs` 删除 `WidgetTaskDTO`，`TaskGroupDTO.Tasks` 改为 `List<TaskDTO>` | JSON 键名不变（`id/uid/title/category/priority/hasDeadline/dueAt/isDone`），多出 `notes/project/startAt/softDue/doneAt/createdAt/subtasks`，Swift `Codable` 会忽略 |
| `src/DayBar.Agent/Program.cs` 小组件快照的 6 个分组由 agent 统一产出 | 分组 key/title 固定为 `today 今日到期 / week 本周内 / later 以后到期 / recent 待安排 / overdue 逾期 / done 已完成（最多 20 条）`；Swift 侧不应再自己分组 |
| `src/DayBar.Agent/AgentServer.cs` socket 文件 bind 后 `chmod 0600`（仅非 Windows） | 主程序与 agent 同用户，不受影响；其他用户不能再连 |
| `server/daybar-api.js` 明文 http 一律 308 跳 https、500 不再回显内部错误、注册接口按 IP 限流 | Swift 侧若写死 `http://` 同步地址要改成 `https://`（批 6 统一处理） |

## 2. 硬性约束（任何一批都不能违反）

1. **不动数据**：不改 SQLite schema，不做迁移，不动 `~/Library/Application Support/DayBar/` 下的库文件。
2. **不改现有 IPC 契约**：现有命令名、参数名、返回字段名一律不改；只允许**新增**命令和**新增**字段（Swift `Codable` 忽略未知字段）。
3. **不改小组件文件契约**：`~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/` 下的 `widget-snapshot.json`（`{updatedAt, groups:[{key,title,tasks}]}`）与 `widget-commands.json`（`{op:"toggleDone"|"openTask", id, uid}`）路径与现有字段不变。
4. **不改同步协议**：`/sync/pull`、`/sync/push`、`op_id`、`base_version`、游标语义都不动；`server/` 目录本轮不要改。
5. **不加依赖**：不新增 Swift Package / CocoaPods / npm / NuGet 包。
6. **不提交无关文件**：`docs/mockups/` 是未跟踪的截图，保持未跟踪；不要 bump 版本号（`macos/build.sh` 的 `DAYBAR_VERSION`、`src/DayBar/DayBar.csproj` 的 `<Version>` 都不动）；不要动 `.github/`。
7. **一批一个 commit**，每批结束都必须能 `bash macos/build.sh` 出包、能启动、能连上 agent。
8. 只改 `macos/`、`src/DayBar.Core/`、`src/DayBar.Agent/`、`tests/DayBar.Tests/`、`docs/`。**不要**改 `src/DayBar/`（Windows Avalonia UI）和 `server/`。

## 3. IPC 契约速查（现状，动手前先读代码核对）

传输：Unix domain stream socket，一行一条 JSON。

- 路径：`~/Library/Application Support/DayBar/agent.sock`（权限 0600；可用 `--data-dir` 覆盖）
- 请求：`{"id":1,"cmd":"tasks.list","args":{...}}`
- 响应：`{"id":1,"ok":true,"data":...}` 或 `{"id":1,"ok":false,"error":"..."}`
- 事件（无 `id`，由 agent 主动推送）：
  - `tasks.changed`（无 payload）
  - `settings.changed`（无 payload）
  - `sync.status`（无 payload，收到后重新 `sync.status`）
  - `widget.changed`（无 payload）
  - `conflict`（payload = `ConflictDTO`）
  - `reminder`（payload = `ReminderEventDTO`：`{task, stage, headline, detail}`）
- 时间字段一律 epoch 毫秒（`long?`，`null` = 未填）；JSON 属性名是显式 camelCase（`IpcJson.Options` 的 `PropertyNamingPolicy = null`，靠 `[JsonPropertyName]`）。

现有命令（`src/DayBar.Agent/Commands.cs` 的 `Dispatch`）：

| 命令 | args | 返回 |
|---|---|---|
| `tasks.list` | — | `TaskDTO[]` |
| `tasks.add` | `{task}` | 新任务 `id` |
| `tasks.update` | `{task}` | — |
| `tasks.toggleDone` | `{id}` | — |
| `tasks.remove` | `{id}` | — |
| `tasks.toggleSubtask` | `{taskId, subtaskId}` | — |
| `settings.get` | — | `SettingsDTO` |
| `settings.save` | `{settings}` | — |
| `quickParse` | `{text}` | `QuickParseDTO` |
| `sync.status` | — | `SyncStatusDTO` |
| `sync.login` / `sync.register` | `{serverUrl, email, password, inviteCode?}` | — |
| `sync.logout` / `sync.now` | — | — |
| `conflicts.list` | — | `ConflictDTO[]` |
| `export.ics` / `backup` | — | 文件路径 |
| `dataDir` | — | 数据目录路径 |
| `ping` | — | `"pong"` |

`TaskDTO`：`id, uid, title, notes, category, priority, project?, hasDeadline, startAt?, dueAt?, softDue?, isDone, doneAt?, createdAt?, subtasks[]`
`SubtaskDTO`：`id, uid, title, isDone, doneAt?`
其余 DTO 见 `src/DayBar.Agent/Ipc.cs`。

## 4. 建议新增的命令契约（可微调，但必须同时改 Swift 并写进 `docs/IPC契约.md`）

设计原则：**Swift 要什么派生数据，agent 就返回什么**，Swift 不再做二次过滤/排序/分组。

1. `meta.get` → `{ "categories": ["工作","学习","生活","个人"], "priorityNames": [...], "today": "2026-12-18", "weekStart": "2026-12-15", "weekEnd": "2026-12-21" }`
   分类列表与优先级文案从此只有一份来源（当前 Swift 侧 5 处分类、3 处 `priorityName`）。`priorityNames` 的取值以现有 Swift 实现为准，不要臆造。
2. `tasks.grouped`，args `{ "doneLimit": 20 }`（0 = 不限）→ `{ "groups": [ { "key": "today", "title": "今日到期", "tasks": [TaskDTO...] }, ... ] }`
   分组语义与排序**必须复用** `src/DayBar.Core/Services/MainViewModel.cs` 的 `Today/ThisWeek/Later/Recent/Overdue/Done` 和 `src/DayBar.Agent/Program.cs` 里小组件快照用的同一个 `Group()`，不要写第二份。
3. `tasks.calendar`，args `{ "month": "2026-12" }` → `{ "days": [ { "date": "2026-12-18", "tasks": [TaskDTO...], "count": 3 } ], "spans": [ { "task": TaskDTO, "from": ms, "to": ms } ] }`
   跨天任务的起止用 `TaskItem.BarFrom/BarTo`（Core 已有），Swift 不再自己算。
4. `tasks.gantt`，args `{ "from": ms, "to": ms }` → `{ "rows": [ { "task": TaskDTO, "from": ms, "to": ms, "label": "..." } ] }`

新命令的 DTO 放 `src/DayBar.Agent/Ipc.cs`，用 `[JsonPropertyName]` 显式命名；时间用 `IpcJson.Ms`。

## 5. 分批执行（每批独立可回滚，做完一批就汇报）

### 批 1：常量与文案下沉
- 新增 `meta.get`；Swift 侧 5 处分类列表、3 处 `priorityName`、3 处相对日期文案（"今天/明天/逾期 N 天"）、4 处静态 `DateFormatter` 组、4 处 `plainButton` 样式收敛到 `macos/Sources/Shared/`（建议 `DayBarMeta.swift` / `DayBarFormat.swift` / `DayBarStyle.swift`）。
- 验收：`grep -rn '"工作"' macos/Sources` 只剩从 `meta.get` 来的那一处；界面与基线截图一致（文案完全相同）。

### 批 2：分组与排序下沉
- 新增 `tasks.grouped`；`MenuTaskList`、`AllTasksView`、`ReviewView` 直接渲染 agent 返回的分组，删除 Swift 侧分组/排序代码（`MenuTaskList.swift` 约 200-237 行那套）。
- 验收：三处列表的分组边界与 Windows 常驻条一致（今日到期/本周内/以后到期/待安排/逾期/已完成）；勾选完成、删除后分组即时刷新（靠 `tasks.changed` 事件 + 一次重新 `tasks.grouped`）。

### 批 3：日历 / 甘特派生数据下沉
- 新增 `tasks.calendar`、`tasks.gantt`；删除 `CalendarView` 的 `buildIndex()`（现在在 `body` 里每次求值）、`GanttView` 的可见任务过滤、`AllTasksView` 的 `visibleTasks`（一次 body 求值 3 次）。
- 验收：日历/甘特与基线一致；切月、切视图不再卡顿（用 Instruments 或 `signpost` 粗测即可）。

### 批 4：可靠性
- `DayBarClient`：固定 5 秒重连改为指数退避（1s → 2s → 4s → 8s → 上限 30s，带随机抖动，连上后重置）；`call()` 加超时（默认 10 秒，超时抛错并清掉 `pending` 里对应项）。
- `AgentLauncher`：不要在 MainActor 上阻塞跑 `launchctl`（改 detached `Task` / `Process` 的异步接口）。
- `MenuTaskList`：通知重发从"每 200ms 最多 6 次"改为"由 `tasks.changed` 事件驱动 + 一次兜底重发"。

### 批 5：性能复查
- 确认没有任何 `body` 内的 O(n) 重算；长列表用 `LazyVStack`；`@State` 缓存只在数据变更事件里更新。

### 批 6：安全与打包
- Swift 侧同步地址强制 https（`http://` 直接拒绝并提示）。
- 日志里不要打印任务标题（用 `privacy: .private` 或直接不打）。
- `macos/build.sh`：ad-hoc 签名不要吞掉错误（`codesign` 失败要 `die`）；宿主 app 加 hardened runtime（`--options runtime`）；不要删除 `Saved State`（或说明理由）。

## 6. 改 C# 的规则（批 1~3 都会碰到）

- 业务规则只能有一份：`src/DayBar.Core`（`MainViewModel` / `TaskItem` / `QuickParse` / `Ics`）。agent 只做 DTO 转换与 IPC。
- 新命令加在 `src/DayBar.Agent/Commands.cs` 的 `Dispatch` switch；DTO 加在 `Ipc.cs`。
- 每次改 C# 后必须跑：
  ```bash
  dotnet test tests/DayBar.Tests/DayBar.Tests.csproj    # 必须保持全绿（当前 50）
  bash macos/build.sh                                    # 必须能出包
  ```
  并为新命令补测试（参考 `tests/DayBar.Tests/` 里现有的 IPC / Sync 测试写法）。
- `RestorePackagesWithLockFile=true`：**不要手改** `packages.lock.json`；如果 restore 改了它，随 commit 一起提交。
- 只改 Swift 时可用 `DAYBAR_SKIP_AGENT=1 bash macos/build.sh` 复用已有 agent 产物，加快迭代。

## 7. 禁止事项

- 不要 `git push --force`；不要改 `.github/`；不要动 `docs/mockups/`。
- 不要重命名现有文件路径（Windows 侧 csproj 与脚本有引用）。
- 不要更换 IPC 传输方式（保持 Unix socket + 行 JSON）。
- 不要为了删代码而改变界面行为（除非该批明确说明并经我确认）。
- 不要在 Swift 里留"临时"的第二份分组/排序/日期规则。
- 某一批验证不过就停下来汇报，不要硬改或跳过测试。

## 8. 每批结束后的汇报格式

```
## 批 N 完成
- commit：<hash> <message>
- 改动文件：新增 X / 修改 Y / 删除 Z（列路径）
- Swift 净行数：+A / -B
- 新增或变更的 IPC 命令：...
- 验证：build.sh ✅/❌ ；dotnet test N/N ✅/❌ ；手工验收：<做了什么、结果>
- 与基线截图的差异：<有/无，有则说明>
- 遗留问题与风险：...
```

commit message 用中文，例如 `refactor(macos): 分组与排序下沉到 agent（批 2）`。

## 9. 附录：审计得到的重复点（行号可能已漂移，用前先在文件里复核）

- 分类列表 `["工作","学习","生活","个人"]` 5 处：`Palette.swift:91`、`GanttView.swift:52`、`TaskEditorView.swift:40`、`AllTasksView.swift:23`、`ReviewView.swift:89`
- `plainButton(_:primary:action:)` 4 处：`LoginView.swift:119-138`、`QuickAddView.swift:124-141`、`TaskEditorView.swift:292-333`、`SettingsView.swift:400-417`
- 静态 `DateFormatter` 组 4 处：`CalendarView.swift:550-561`、`GanttView.swift:508-515`、`ReviewView.swift:416-436`、`AllTasksView.swift:345-368`
- 相对日期文案 3 处：`AllTasksView.swift:358-367`、`QuickAddView.swift:104-110`、`MenuTaskList.swift:255-261`
- `priorityName` 3 处：`QuickAddView.swift:116`、`TaskEditorView.swift:335` 等
- 分组规则 2 份：`MenuTaskList.swift:200-237` vs `src/DayBar.Core/Services/MainViewModel.cs:176-199`
- 性能：`CalendarView.swift:40-41`（`buildIndex()` 在 body 里，:454-490）、`GanttView.swift:199-214`（无懒加载）、`AllTasksView.swift:39/60/113`（`visibleTasks` 一次 body 求值 3 次，:164-171）
- 可靠性：`DayBarClient.swift:150-161`（每 5 秒重连）、`DayBarClient.swift:310-328`（`call()` 无超时）、`AgentLauncher.swift:233-265`（MainActor 上阻塞跑 `launchctl`）、`MenuTaskList.swift:241-253`（每 200ms 重发通知最多 6 次）
- 打包：`macos/build.sh:182-184`（逐文件 ad-hoc 签名吞错）、宿主无 hardened runtime、`:206` 删除 Saved State

--- 提示词结束 ---
