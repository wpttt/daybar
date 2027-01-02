# DayBar IPC 契约（daybar-agent ↔ 客户端）

> agent 是 `src/DayBar.Agent` 编译出来的 `daybar-agent`（.NET 进程），
> 客户端是 macOS 版的 SwiftUI 主程序（`macos/Sources/Shared/DayBarClient.swift`）。
> 两端靠 Unix domain socket 通信，一行一条 JSON。

## 1. 传输

| 项 | 值 |
|---|---|
| 传输 | Unix domain **stream** socket |
| 路径 | `~/Library/Application Support/DayBar/agent.sock`（权限 `0600`；agent 可用 `--data-dir` 覆盖） |
| 编码 | UTF-8，一行一个 JSON 对象，`\n` 结尾 |

请求：

```json
{"id": 1, "cmd": "tasks.list", "args": {}}
```

响应：

```json
{"id": 1, "ok": true, "data": ...}
{"id": 1, "ok": false, "error": "任务不存在：42"}
```

事件（agent 主动推，**没有 `id`**）：

| 事件 | payload | 客户端该做什么 |
|---|---|---|
| `tasks.changed` | 无 | 重新拉任务、分组、排序、统计、日历、甘特 |
| `settings.changed` | 无 | 重新拉 `settings.get` |
| `sync.status` | 无 | 重新拉 `sync.status` |
| `widget.changed` | 无 | `WidgetCenter.reloadAllTimelines()` |
| `conflict` | `ConflictDTO` | 重新拉 `conflicts.list` |
| `reminder` | `ReminderEventDTO` | 弹系统通知 |

时间字段一律是 **epoch 毫秒**（`long?`，`null` = 未填）。
JSON 属性名是显式 camelCase（`IpcJson.Options` 的 `PropertyNamingPolicy = null`，靠 `[JsonPropertyName]`）。

## 2. 改契约的规矩

**只允许新增命令与新增字段**，不改既有命令名、参数名、返回字段名。
客户端的 `Codable` 会忽略它不认识的字段，所以新增字段对老客户端是安全的。

业务规则只在 `src/DayBar.Core` 一份，agent 只做 DTO 转换与 IPC；
客户端拿到的是**算好的结果**，不再自己做第二遍过滤 / 排序 / 分组 / 日期语义。

## 3. 命令总表

### 3.1 任务

| 命令 | args | 返回 |
|---|---|---|
| `tasks.list` | — | `TaskDTO[]` |
| `tasks.grouped` | `{doneLimit?: int = 20, includeDone?: bool = true}` | `TaskGroupsDTO` |
| `tasks.sorted` | `{category?: string = "全部", project?: string = "全部", includeDone?: bool = true}` | `TaskListDTO` |
| `tasks.stats` | `{days?: int}` | `TaskStatsDTO` |
| `tasks.overview` | `{days?: int}` | `OverviewDTO` |
| `tasks.calendar` | `{month: "yyyy-MM"}` | `CalendarDTO` |
| `tasks.gantt` | `{from: long, to: long}` | `GanttDTO` |
| `tasks.add` | `{task: TaskDTO}` | 新任务 `id` |
| `tasks.update` | `{task: TaskDTO}` | — |
| `tasks.toggleDone` | `{id: long}` | — |
| `tasks.remove` | `{id: long}` | — |
| `tasks.toggleSubtask` | `{taskId: long, subtaskId: long}` | — |

### 3.2 设置与元数据

| 命令 | args | 返回 |
|---|---|---|
| `settings.get` | — | `SettingsDTO` |
| `settings.save` | `{settings: SettingsDTO}` | — |
| `meta.get` | — | `MetaDTO` |
| `quickParse` | `{text: string}` | `QuickParseDTO` |

`quickParse`（0.2.0）：没有日期 / 时间的输入返回 `hasDeadline=false`（仅起始），起始取解析当天 09:00；不再生成「无期限」。

### 3.3 同步 / 冲突 / 杂项

| 命令 | args | 返回 |
|---|---|---|
| `sync.status` | — | `SyncStatusDTO` |
| `sync.login` | `{serverUrl, email, password, inviteCode?}` | — |
| `sync.register` | `{serverUrl, email, password, displayName?, inviteCode?}` | — |
| `sync.logout` | — | — |
| `sync.now` | — | — |
| `conflicts.list` | — | `ConflictDTO[]` |
| `export.ics` | — | 文件路径 |
| `backup` | — | 文件路径 |
| `dataDir` | — | 数据目录路径 |
| `ping` | — | `"pong"` |

## 4. 本轮新增的命令（Swift 削薄，批 1~5）

这 6 个命令是「把 Swift 侧的业务逻辑下沉到 Core」的产物。
规则实现分别在 Core 的 `DayBarMeta` / `TaskQuery` / `TaskStats` / `CalendarQuery` / `GanttQuery`。

### 4.1 `meta.get` → `MetaDTO`

全局业务常量（分类表、优先级文案、本周边界）。

```json
{
  "categories": ["工作", "学习", "生活", "个人"],
  "priorityNames": ["高", "中", "低"],
  "today": "2026-12-18",
  "weekStart": "2026-12-15",
  "weekEnd": "2026-12-21",
  "startedAt": 1797646720000
}
```

日期格式 `yyyy-MM-dd`；`weekStart` 是周一。

`startedAt` 是 agent **进程的启动时刻**（epoch 毫秒）。
主程序拿它跟 bundle 里那个 agent 可执行文件的写入时刻比：
启动时刻更早 → 现在跑的还是旧版本的 agent → 主程序把它重启掉。
（不能用文件哈希：旧进程的路径上已经是新文件了，比出来永远「一样」。）

### 4.2 `tasks.grouped` → `TaskGroupsDTO`

六个分组，顺序固定：今日到期 / 本周内 / 以后到期 / 待安排 / 逾期 / 已完成。

```json
{ "groups": [ { "key": "today", "title": "今日到期", "tasks": [TaskDTO] } ] }
```

- `doneLimit`：`「已完成」`组最多取几条，`0` = 不限（默认 20）。
- `includeDone`：是否包含 `「已完成」`组。菜单栏待办列表传 `false`。
- 「待安排」= 没有截止时间的任务（`hasDeadline=false`，即「仅起始」），按 `startAt`（缺省 `createdAt`）排序；0.2.0 起不再按 `softDue` 分组。
- 规则与小组件快照、Windows 常驻条**同一份**（Core 的 `TaskQuery.Grouped`）。

### 4.3 `tasks.sorted` → `TaskListDTO`

「全部任务」页的扁平列表。

```json
{ "tasks": [TaskDTO] }
```

- `category`：`"全部"` 或某个分类名。
- `project`：`"全部"` 或某个项目名（项目名比对前先去掉两端空白）。
  **分类与项目是二选一**：一条任务只属于一个项目，项目本身已经说明了分类，
  两边同时生效结果必然为空——所以客户端选中一边时要清掉另一边。
  缺省 = 不按项目筛（老客户端不受影响）。
  ⚠️ **只有 `"全部"` 这一个字表示「不限」**，别的字符串一律当项目名去比，
  传错（比如把界面上的「全部项目」当成值传出去）会筛出空列表。
- `includeDone`：是否包含已完成的任务。
- 排序规则（Core 的 `TaskQuery.Sorted`）：未完成 → 优先级高 → 有截止时间 → 截止时间由近到远 → id。

### 4.4 `tasks.stats` → `TaskStatsDTO`

汇总统计：原「回顾与总结」（macOS 暂未改，仍用本命令）/ 已完成页的 KPI / 完成柱状图 / 分类占比 / 项目统计 / 最近完成，
以及「已完成」页的列表、菜单栏的待办计数。

```json
{
  "doneCount": 10,
  "overdueCount": 0,
  "pendingCount": 7,
  "week": [ { "dayKey": 1733875200000, "count": 0 } ],
  "categories": [ { "name": "工作", "count": 5 } ],
  "projects": [ { "name": "预算", "count": 3 }, { "name": "未填项目", "count": 1 } ],
  "done": [TaskDTO],
  "recentDone": [TaskDTO],
  "rangeDays": 7
}
```

- `days`（可选参数）：统计时段（天）。**缺省** = 不限时段、柱状图仍是 7 天（老行为）；
  `0` = 全部时间（柱状图取最近 30 天）；`7` / `30` = 近 N 天（含今天）。
  时段内的完成数、分类占比、项目统计、任务明细都按它过滤；
  逾期与待办是**当前状态**，不随时段变。
- `week`：柱状图逐日的完成数，**从最早的一天排起**，最后一项是今天。
  `dayKey` 是该自然日零点的 epoch 毫秒（客户端按它还原成 Date 来显示星期几）。
- `categories`：固定分类在前（只列有数的），其余按名字（Ordinal）排在后面。
- `projects`：按项目分组，**按数量倒序、同数按名字（Ordinal）**；
  没填项目的任务归到「未填项目」。
- `done`：已完成的任务，按完成时刻倒序（没有完成时刻的老数据排最后）。
- `recentDone`：最近完成的 8 条（只含有完成时刻的）。
- `rangeDays`：本次统计用的时段（0 = 全部时间）。
- 规则在 Core 的 `TaskStats`。
- 0.2.0 说明：`tasks.stats` 仍按上述旧口径返回，供已完成页、菜单栏计数等继续使用；
  概览页要的「已完成 / 逾期 / 待办三列表明细 + 全年热力计数」另用 `tasks.overview`（见 4.4.1），
  本命令语义一个字没动。

### 4.4.1 `tasks.overview` → `OverviewDTO`（0.2.0 新增）

概览页的三面板任务明细与全年任务日历计数。**只增不改**：老客户端不认这个命令也不受影响。

```json
{
  "done": [TaskDTO],
  "overdue": [TaskDTO],
  "pending": [TaskDTO],
  "yearHeat": [ { "dayKey": 1733875200000, "count": 3 } ],
  "heatYear": 2026,
  "rangeDays": 7
}
```

- `days`（可选参数）：统计时段（天）。**缺省 7**；`0` = 全部时间；`7` / `30` = 近 N 天（含今天）。
- `year`（可选参数）：热力图要统计的自然年。**缺省 0** = 今天所在年。
  0.2.1 起支持——概览页的「任务分布」可以左右切换年份看往年数据。
  老客户端不传这个参数，拿到的仍是当前年，行为不变。
- `done`：时段内**已完成**的任务，按完成时刻倒序。
- `overdue`：时段内到期的**逾期**任务（未完成且过了截止时刻），按截止时间升序。
- `pending`：时段内的**未完成**任务，**含逾期**（同一条可以同时出现在 `overdue` 与 `pending` 里）；
  排序是「逾期优先 → 时间由近到远 → 优先级 → id」。
- `yearHeat`：所选自然年，每一天上的任务数（按任务覆盖日计数，含已完成；
  仅起始任务只计起始日当天）。**只含有任务的日子**，按日期升序；
  `dayKey` 是该自然日零点的 epoch 毫秒（客户端按它当键查表）。
- `heatYear`：本次热力图实际统计的自然年（客户端传了 `year` 就是它，传 0 就是今天所在年）。
- `rangeDays`：本次统计用的时段（0 = 全部时间）。
- 规则在 Core 的 `OverviewStats`（Windows 与 macOS 共用同一份实现）。

### 4.5 `tasks.calendar` → `CalendarDTO`

按天聚合好的日历数据。

```json
{
  "month": "2026-12",
  "summary": { "pending": 7, "overdue": 0 },
  "laneCount": 2,
  "days": [ {
    "dayKey": 1733875200000,
    "items": [ { "task": TaskDTO, "from": 1733875200000, "to": 1733875200000, "isMultiDay": false } ],
    "bars":  [ { "task": TaskDTO, "from": 1733875200000, "to": 1733904000000, "lane": 0 } ]
  } ]
}
```

- 窗口 = 月初前 6 天 ~ 月初后 41 天（盖得住 6 周 × 7 天的网格）。
- `dayKey` / `from` / `to` 都是**本地自然日零点**的 epoch 毫秒，客户端按它当键查表。
- `lane`：**泳道号**（只有横条有）。同一条跨天任务在它经过的每一天都拿到同一个道号，
  客户端据此把横条排在固定的一行上，逐格拼起来才是连续的一条；
  某天没有更靠前的道，那一道就空着。规则在 Core 的 `CalendarQuery`。
- `laneCount`：这个月的横条一共用了几条道（道号从 0 起）。
  客户端按它决定每格留多高的横条区——每格一样高，整张月历的横条才落在同一条基线上。
- 仅起始任务（`hasDeadline=false`）只在 `startAt` 所在当天出现（`isMultiDay=false`），不产生 `bars` 横条；没有 `startAt` 的任务不参与日历 / 年历。

### 4.6 `tasks.gantt` → `GanttDTO`

时间窗里可见的任务条，按分类分组。

```json
{
  "groups": [ {
    "category": "工作",
    "rows": [ { "task": TaskDTO, "from": 3, "to": 5, "isPoint": false } ]
  } ]
}
```

- `from` / `to` 是**相对时间窗左端的天偏移**，不是毫秒。
- `isPoint`：只是一个小方点（没有截止时间的「仅起始」任务，位置取 `startAt`，缺省时回退 `dueAt` 兼容旧数据）。

## 5. 既有 DTO

### `TaskDTO`

```
id, uid, title, notes, category, priority, project?,
hasDeadline, startAt?, dueAt?, softDue?, isDone, doneAt?, createdAt?, subtasks[]
```

- `uid` 是跨设备稳定的身份（同步用），`id` 只在本机有效。
- `hasDeadline = true`：起始 + 截止；`startAt` 缺省为当天 09:00，`dueAt` 必填（旧数据可能为空）。
- `hasDeadline = false`：**仅起始（每日 09:00 提醒）**；`startAt` 必填（缺省今天 09:00），`dueAt` 必须为 `null`（旧数据残留的值不再参与逾期 / 提醒），永不逾期；每天 09:00 提醒一次直到完成，从创建日起算，创建时刻晚于当天 09:00 则次日 09:00 开始；错过整天不补发；已完成不提醒。
- `softDue` 字段**保留但已弃用**（向后兼容旧数据与老客户端）：Core 不再读写它来做分组 / 日历 / 甘特 / 提醒，新保存的任务写 `null`；客户端不应依赖或展示它。
- `startAt` / `dueAt` / `softDue` / `doneAt` / `createdAt` 都是 epoch 毫秒或 `null`。

### `SubtaskDTO`

```
id, uid, title, isDone, doneAt?
```

其余 DTO（`SettingsDTO` / `SyncStatusDTO` / `ConflictDTO` / `QuickParseDTO` /
`ReminderEventDTO` / `MetaDTO`）见 `src/DayBar.Agent/Ipc.cs`，
对应 Swift 侧同名结构在 `macos/Sources/Shared/Models.swift`。

### `SyncStatusDTO`

```
state, serverUrl?, account?, lastSyncAt?, lastError?, pendingOps?, authExpired
```

- `state`：`disabled` / `idle` / `syncing` / `offline` / `error`。
- `authExpired`：最近一次失败是不是「登录已过期」（需要用户重新登录）。
  它和一般错误要分开：一般错误等一会儿自己会好，登录过期必须重新登录，
  界面只写「出错」会让人以为是程序坏了。客户端据此显示「重新登录」入口。

## 6. 小组件文件契约（不随 IPC 变）

WidgetKit 扩展读的是 agent 写下的两个文件，路径与字段**不因上面的改动而变化**：

- `~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/widget-snapshot.json`
  → `{updatedAt, groups: [{key, title, tasks}]}`
- `~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/widget-commands.json`
  → `{op: "toggleDone" | "openTask", id, uid}`

分组 key/title 固定为
`today 今日到期 / week 本周内 / later 以后到期 / recent 待安排 / overdue 逾期 / done 已完成`。
