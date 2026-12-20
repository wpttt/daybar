# DayBar · 桌面待办日历条

把工作任务记录在日历里，**贴边常驻在桌面右侧**，随时能看到今天/近期要做什么，也能按日历回看、
做阶段性总结。轻量、纯本地、离线可用。

> 背景：便笺纸容易脱落、无法做阶段性整理；Win11 移除「日历」App 后只能在 Outlook 里查看，
> 打开慢、不便。Windows 自带能力与 Outlook 都不支持「桌面常驻 + 日历回看」，因此自研此工具。

## 功能（v4.1.4）

### 常驻条（贴边，默认贴屏幕右侧、垂直居中）

- **只做一件事**：待办清单。历史上它还能切月历，但那是「回顾」需求，工作台里看更合适——
  常驻条回到最初定位：一个简单的桌面任务提醒器，顶栏不再有形态切换
- **永远沉底，不遮窗口**：窗口不置顶，始终压在桌面最底层——工作台、浏览器、Office 全都可以盖住它，
  不会被挡；点它也不抢焦点（非激活窗口），按钮、勾选、拖动照常可用
- **壁纸模糊底**：常驻条背后是**同一位置壁纸的高斯模糊**（启动/换尺寸时采样一次，之后随窗口位置裁剪），
  所以看起来像毛玻璃贴纸；拖动、前面挡了别的窗口都不影响观感，也不为实时抓屏占 GPU
- **外观**：圆角与工作台一致（12px）、一圈极淡的细边框、内容留出版心距；半透明（不透明度可调，默认 72%）；
  按钮全部「无边框透明、悬停才显」
- **只列未完成的任务**：按「今日到期 / 本周 / 以后到期 / 待安排（无期限）/ 逾期」分组，未完成的一个不漏；
  直接勾选完成，勾完该行立刻消失；点行任意位置改任务。**已完成的任务不再出现在常驻条里**（否则越积越长），
  要回看或取消完成，去工作台「全部任务」里打开「显示已完成」
- **尺寸自适应**：宽度 ≈ 屏宽 1/6；字号放大时按比例加宽，永不超出工作区
- **右下角小锁**：整块手柄点击即「解锁 ⇄ 锁定」。解锁后按住**顶栏拖动移动**、拖**右下角缩放**；
  锁定后既不能拖也不能改尺寸，手柄图标显示当前状态
- **右键菜单**（Win11 风浮层）：新建任务 / 打开工作台 / 设置… / 锁定·解锁 / 关闭常驻条
- 顶栏只有「待办」+ 新建按钮，不显示软件名与设置按钮

### 快速录入（M5，Ctrl+Alt+D 随时唤起）

- **一句话建任务**：「明天 10:00 预算评审 90分钟 工作 高」→ 标题=预算评审、开始=明天 10:00、
  结束=11:30、分类=工作、优先级=高，回车即保存，Esc 取消
- 支持写法：今天/明天/后天/大后天、3/5 或 12月10日、周一到周日（本周/下周）、10:00 / 10点 / 10点半 /
  10点一刻 / 10点20分、2小时 / 90分钟、分类与优先级词（工作/学习/生活/个人、高/中/低）、`#项目名`
- 输入框下方**实时显示解析结果**（无期限任务显示「无期限」），粘错可当场看清再回车
- 全局热键 **Ctrl+Alt+D** 从任何程序唤起（输入框自动聚焦）；托盘菜单与常驻条右键也能打开

### 提醒与日历共享（M5/M6）

- **到期提醒（4.1.1 新规则）**：按档位提醒、每档只响一次——有结束时间的任务提前 1 天 / 1 小时 / 15 分钟 /
  到期各一次，过期仍未完成再每小时一次、共 5 次；没有结束时间的任务按软期限（其次起始时间）提前 15 分钟一次。
  提醒卡在右下角（标题 + 档位说明 + 「HH:mm 到期 · 分类」+ 忽略 / 10 分钟后再提醒 / 完成），12 秒自动消失；
  **点标题直接打开任务编辑窗**。错过太久的档位不补发，避免开机一次性弹十条
- **「10 分钟后再提醒」是设备本地行为**：只压住本机 10 分钟、到点补弹一次，**不改任务的结束时间、不推同步**
  （旧实现会把截止时间顺延 10 分钟并推给服务器，还会因为「提前 15 分钟」档已过而立刻再弹一次）
- **提醒状态设备本地**：已经提醒到第几档记在本地库、不参与同步——Windows 提醒过，mac 不会因此不再提醒；
  改了结束/起始/软期限，已提醒档位清零重算
- **开机自启**：设置里勾选即写入 `HKCU\...\Run`，登录后常驻条自动出现
- **导出日历 .ics**（M6）：设置页一键导出全部任务为 iCalendar；Outlook 用「文件 → 打开 → 导入 .ics」
  一次性导入，或「添加到日历」订阅同一文件、每次覆盖导出即可同步
- **备份**：设置页「备份数据（生成快照）」用 SQLite `VACUUM INTO` 生成 `backup-日期-时间.db`，
  运行中也能安全备份；恢复=退出后用备份文件覆盖 `daybar.db`

### 云同步（M8，v4.0，可选）

- **多台电脑同步任务与账号级偏好**：工作电脑和家里电脑登录同一账号，30 秒内互相可见
- **外观只存本机、不参与同步**（4.1.2 起）：主题 / 字号 / 字体颜色 / 常驻条外观与布局（不透明度、模糊度、行距、底色、锁定、导航折叠、导航宽度、日历模式）
  只写本机数据库——本机改动不上传，服务器上的旧外观值也不回灌、远端删除也忽略；在另一台电脑上改外观不会影响这台。
  任务与提醒开关照常同步
- **服务器自己部署**：零依赖单文件 Cloudflare Worker（`server/daybar-api.js`）+ D1，控制台粘贴即部署，见 `server/DEPLOY.md`；协议与冲突设计见 `docs/同步设计.md`
- **不登录 = 和 3.x 完全一样**：纯本地、离线可用，没有任何网络请求
- **离线可用**：本地先写 SQLite（outbox 队列），联网后自动补推；断网期间照常加任务
- **冲突不丢数据**：两台设备改同一条任务时以先推上服务器者为准，后推方的本地版本进「冲突归档」可导出找回；远端删除会正确同步，未推送的本地修改同样归档
- **账号与凭据只存本机**：密码在服务器端 PBKDF2 加盐哈希，登录 token 仅存本地数据库
- 支持**邀请码**注册风控，防止陌生人消耗你的免费层额度

### 工作台（主窗口，v4.1.1 起与 macOS 版同一套布局）

单窗口 = **左侧导航**（默认 176 宽：日历 / 甘特图 / 全部任务 / 已完成 / 回顾与总结 / 设置，选中项为 accent 填充的圆角行 + 白字）
+ **右侧内容区**；左下角页脚显示云同步状态（已同步 / 同步中 / 离线 / 同步出错 / 未登录）与折叠开关。六个页面各自独立成文件，放在 `Views/Pages/`，
统一走 `Views/Kit.cs` 的自绘控件（不吃 Fluent 主题态），浅色/深色配色由 `Services/Palette.cs` 按系统主题解析。

- **侧栏可折叠、可调宽**（4.1.3）：点页脚右下角的开关收起成 52 宽的窄栏（只留图标，页脚只留居中的展开按钮），再点一次展开；
  展开时拖侧栏右缘可在 168–220 之间调宽。折叠状态与宽度都只存本机（`leftNavCollapsed` / `leftNavWidth`），不参与云同步
- **设置页底部「关于」卡片**（4.1.3）：显示版本号、运行环境（Windows · .NET 版本）与数据目录，一眼确认装的是哪一版

- **日历**（`Pages/CalendarPage.cs` + `Views/MonthCalendar.cs`）：顶部是上/下月图标按钮、「YYYY 年 M 月」、「今天」胶囊，右侧「共 N 项待办 · 逾期 M 项」；
  6×7 月网格，格间 1px 间隙透出分隔线，今天为 accent 6% 底 + accent 描边 + accent 胶囊日号，非本月灰显；
  每天最多 4 个分类圆点，超出显示「+N」；跨天任务是一条连续彩条（跨周每行一截，标题只在真实起始日或周首显示）；
  右侧 248 宽「当天面板」（日期标题、「今天 · 共 n 项 · 待办 n 项」、当天任务 / 已完成分组）；点条目打开编辑窗，双击空白格按日新建
- **甘特图**（`Pages/GanttPage.cs` + `Pages/GanttCanvas.cs`）：顶部显示范围「12/11 – 12/24 · 14 天」+ 周 / 双周 / 月 / 季度分段控件 + 「今天」；
  今天为红色虚线 + 红胶囊；按分类分组（「分类 · N」）；有区间的画条、无截止的画方点 + 右侧标题；日期轴在**底部**；左右拖动或滚轮平移
- **全部任务**（`Pages/TasksPage.cs`）：工具条 = 分类筛选 chip（带色点）+「显示已完成」开关 +「共 N 项」；扁平行（标题 / 分类点 / 优先级 /
  meta 行：项目、截止时间、子任务进度）；**有子任务的行可展开/收起**，展开后逐条勾选子任务，完成时自动推算父任务进度
- **已完成**（`Pages/DonePage.cs`）：标题 +「N 项」；行 = 绿色勾选 + 删除线标题 + 分类点 + 优先级 + 右侧完成时间，最近完成在前
- **回顾与总结**（`Pages/ReviewPage.cs` + `Pages/ReviewCharts.cs`）：三张 KPI 卡（已完成 / 逾期 / 待办）、近 7 天完成柱状图、
  时间分布环形图 + 图例、任务明细表
- **设置**（`Views/SettingsView.cs`）：卡片依次为 外观（主题、字体大小、8 种字体颜色）/ 常驻条（行距、不透明度、模糊度、底色、锁定）/
  提醒与日历共享（到期提醒、开机自启、导出 .ics、备份、打开数据目录）/ 云同步 / 冲突归档 / 数据与退出，页脚显示当前版本号。
  不透明度默认 72%，模糊度默认 0
- 已完成的任务只在工作台里看：「全部任务」打开「显示已完成」即可回看与取消完成（常驻条不列已完成，见上文）

### 任务编辑窗

- 双击日历某天：打开编辑器，**起始日期自动带入该天 09:00**，结束留空 = 无截止
- 日期默认：**起始 = 今天 09:00**（若 09:00 已过则取「现在往后取整到 15 分钟」）；结束日期和时间都留空时自动保存为无期限，填写日期但不填时间时默认 18:00
- **点日期框弹悬浮日历**（自绘，与工作台月历同一风格）：点日即回填该日期，时间沿用框里现有的值，可再按 ▲▼ 微调；也可直接手输日期
- 结束行「**一天/一周**」按钮：起始 +1 天 / +7 天并带 18:00，两次点击即建好一段
- 校验：结束早于起始、日期格式错误、标题为空都会在窗内红字提示并阻止保存
- **一屏放下默认表单**：分类/优先级/项目合成一行，软期限并成一行，子任务列表高度收敛，常规不需要滚动；
  **窗口高度贴合内容**（`SizeToContent=Height`），内容少时不再留大块空白
- **子任务输入框**：回车或点「+ 添加」即加入列表；列表为空时不显示空壳，避免误点
- **分类下拉**每项前有对应色的小圆角色块；**优先级下拉**的「高/中/低」文字本身按高=红、中=琥珀、低=灰上色
- 最大高度按屏幕工作区自适应（`min(788, 可用高-56)`），内容放不下时才滚动；右侧不再和滚动条重叠

### 稳定性

- 关闭工作台 = 隐藏，常驻条右键「打开工作台 / 设置」可随时唤回（修复了此前整程序退出的闪退）
- 全局异常写 `%LOCALAPPDATA%\DayBarData\error.log`；达到 2 MiB 时滚动为 `error.log.1`，避免无限增长

## 任务模型

| 字段 | 说明 |
|---|---|
| 标题 / 备注 | — |
| 分类 | 工作 / 学习 / 生活 / 个人（彩色区分，深色主题用暗色调） |
| 优先级 | 高 / 中 / 低 |
| 结束时间 | **设定结束时间**（逾期变红）或 **最近完成即可**（默认，不标红、不占日历格） |
| 软期限 | 「最近完成即可」任务可加「本周内」，只轻提示一次 |
| 项目标签 | 可自建 |
| 子任务 | 勾选后父任务进度按子任务比例计算 |

## 界面

v4.1.1 工作台（与 macOS 版同一套布局；截图为演示数据，不是真实任务）：

| 工作台·日历 | 工作台·甘特图 |
|---|---|
| ![日历](docs/mockups/live/v411-calendar.png) | ![甘特图](docs/mockups/live/v411-gantt.png) |

| 工作台·全部任务 | 工作台·已完成 |
|---|---|
| ![全部任务](docs/mockups/live/v411-tasks.png) | ![已完成](docs/mockups/live/v411-done.png) |

| 工作台·回顾与总结 | 工作台·设置 |
|---|---|
| ![回顾与总结](docs/mockups/live/v411-review.png) | ![设置](docs/mockups/live/v411-settings.png) |

| 新建 / 编辑任务 | 常驻条（待办） |
|---|---|
| ![编辑](docs/mockups/live/v411-editor.png) | ![常驻条](docs/mockups/live/v411-sidebar.png) |

| 快速录入 | 到点提醒 |
|---|---|
| ![快速录入](docs/mockups/live/quickadd.png) | ![提醒](docs/mockups/live/v411-toast.png) |

## 运行 / 构建

开发需要 **.NET 10 LTS SDK**（具体版本见 `global.json`）。发布目录为 **win-x64 自包含版本**，只运行时不需要另装 .NET。解决方案同时包含核心回归测试，NuGet 使用锁定文件还原。

改动走特性分支 + PR（`main` 受保护），Windows 与 macOS 两台机器上的 agent 协作约定见 `AGENTS.md`。

```powershell
# 开发运行
dotnet run --project src/DayBar

# 还原、格式检查、构建与测试
dotnet restore DayBar.sln --locked-mode
dotnet format DayBar.sln --verify-no-changes --no-restore
dotnet build DayBar.sln -c Release --no-restore -warnaserror
dotnet test DayBar.sln -c Release --no-build

# 检查直接和传递依赖的已知漏洞（发现后退出码非零）
./tools/check_vulnerabilities.ps1 -Solution DayBar.sln

# 发布绿色版（自带运行库目录，目标机无需安装 .NET）
dotnet publish src/DayBar -c Release -o dist
```

已发布的程序：`dist/DayBar.exe`（同目录 dll 为运行库，需整体拷贝）。

v4.1.4 打包产物：

- **Windows 安装包（唯一交付物）**：`release/DayBar-4.1.4-win64-Setup.exe`（约 30 MB，Velopack 安装器：开始菜单 / 桌面快捷方式、静默安装 `-s`；未签名）
- SHA256 见 `release/SHA256SUMS.txt`
- **macOS 安装包**：`dist/DayBar-4.1.3.dmg`（这一版 mac 端没有改动，仍是 4.1.3；两端版本号从此允许不同步）

4.1.3 起 Windows 端只发布安装版，不再出绿色版 zip。
历史包：`release/DayBar-4.1.3-win64-Setup.exe`（含「覆盖安装丢数据」缺陷，装 4.1.4 即修复）、`release/DayBar-4.1.2-win64-Setup.exe`、`release/DayBar-4.1.1-win64-Setup.exe`、`release/DayBar-4.0-win64-Setup.exe`、`release/DayBar-4.0-win64.zip`、`release/DayBar-3.7-win64.zip`。

安装包由 Velopack 生成：

```powershell
dotnet publish src/DayBar -c Release -o artifacts/publish/win-x64   # 自包含产物（csproj 已固定 win-x64 + SelfContained）
# 发布目录 = 上面产物 + README.md + docs/使用说明.md
vpk pack --packId DayBar --packVersion 4.1.4 --packDir <发布目录> --mainExe DayBar.exe --channel win-x64 --runtime win-x64
```

应用内只接了 `VelopackApp.Build().Run()` 安装钩子（src/DayBar/Program.cs），**没有配置更新源**，
所以目前不会自动更新；增量更新要等接入发布渠道（并签名）后再启用。

> 不要用 `-p:PublishSingleFile=true` 打包：当前 XAML 资源在单文件模式下会报
> `No precompiled XAML found for DayBar.App`，启动即崩。

### 调试钩子（开发用）

| 环境变量 | 作用 |
|---|---|
| `DAYBAR_VIEW` | 启动时的页面：`日历` / `甘特图` / `全部任务` / `已完成` / `回顾与总结` / `设置`（旧名 `甘特` / `全部` / `回顾` 仍可用） |
| `DAYBAR_THEME=dark\|light` | 强制主题（不改配置） |
| `DAYBAR_DEBUG=1` | 输出调色板/常驻条调试信息到 error.log |
| `DAYBAR_QUICKADD=1` | 启动即打开快速录入窗（验收用） |
| `DAYBAR_TOAST_SEC=90` | 提醒卡自动关闭秒数（默认 12，调试可加长） |

## macOS 原生版（v4.1）

macOS 上是**原生 SwiftUI 重写版**：工作台 + WidgetKit 桌面小组件，与 Windows 版功能对等
（日历 / 甘特图 / 全部任务 / 已完成 / 回顾与总结 / 设置、云同步、到期提醒、全局热键、登录自启）。

**常驻形态的差别**：Windows 端是自绘的贴边悬浮条；macOS 端有两条并行的常驻路径：

- **菜单栏图标**（自写 `NSStatusItem`，不是 SwiftUI 的 `MenuBarExtra`——后者拿不到右键事件）
  - **左键** → 弹出待办列表：按「今日到期 / 本周内 / 待安排」分组，可直接勾选完成，点标题唤起工作台编辑
    - 弹层宽度 225pt（原来的 3/4），高度按任务条数自适应，最小 = 宽×1.2、最大 = 宽×2.5
    - macOS 风格半透明材质（`.regularMaterial`），跟系统菜单一个观感
  - **右键** → 操作菜单：打开工作台 / 快速录入 / 立即同步 / 退出 DayBar
    - 配色跟着工作台的主题走（`menu.appearance = NSApp.appearance`），
      落点在菜单栏下沿之外，不遮菜单栏
- **系统桌面小组件**（WidgetKit，小 / 中 / 大三种尺寸，同样分四组、可勾选完成、点标题唤起编辑）

**工作台**：

- **日历**：星期头与格子严格对齐；进入即加载当天任务；点格子只重算一次索引，跟手
- **甘特图**：时间轴长度可切「周 / 双周 / 月 / 季度」（默认双周），「今天」默认落在左侧黄金分割位，
  轴上的日期标注**对应网格线**（某一天 0 点那条线），「今天」的小胶囊放在图顶端，不会和日期标注重叠；任务条可点开编辑
- **全部任务**：顶部分类按钮前面带对应颜色的圆点（蓝=工作 / 红=学习 / 绿=生活 / 橙=个人），
  任务编辑面板里的分类、优先级也用同一套带色圆点的按钮

> ⚠️ 桌面小组件**不是系统应用专属**，第三方 App 一样能用。但 macOS 的「编辑小组件」面板
> 只收录**已安装**（在 `/Applications`）的 App——从 `dist/macos/` 这类构建目录直接运行，
> 工作台能开，面板里却搜不到 DayBar。排查：`pluginkit -mAvv | grep -i daybar`，
> 看 `Path` 是否指向 `/Applications`。

### 外观设置（macOS）

设置页的「外观」三项都真正生效：主题（跟随系统 / 浅色 / 深色）、字体大小、字体颜色。

- 主题落在 `NSApp.appearance`（`nil` = 跟随系统），与 `Palette` 里的动态色一起切；
- 字体大小是全局缩放：所有视图走 `Palette.font(...)`，改一处全体等比缩放；
- 字体颜色覆盖 `Palette.text`。

> Windows 端的「常驻条」设置（不透明度 / 模糊度 / 行间距 / 锁定）在 macOS **不提供**——
> macOS 没有贴边悬浮窗，常驻形态是小组件 + 菜单栏。那些字段仍原样同步，
> 免得多设备同步时把 Windows 端的值抹掉。

### 架构：一个业务层，两个前端

```
src/DayBar.Core/     业务层（数据 / 同步 / 自然语言解析 / ics 导出）——Windows 与 macOS 共用
src/DayBar/          Windows 端 Avalonia 界面（net10.0-windows）
src/DayBar.Agent/    macOS 后台进程 daybar-agent（.NET）：持库、跑同步、提供 socket
macos/Sources/       macOS 前端（SwiftUI 工作台 + WidgetKit 小组件）
```

macOS 端**不重写业务逻辑**：agent 是一个独立的 .NET 进程，SwiftUI 主程序和小组件都是它的客户端，
通过 Unix domain socket 通信（一行一个 JSON）。这样同步协议里那些微妙逻辑（outbox 按 `created_at`
折叠、首次同步「先拉后推」的引导顺序……）跟 Windows 端是**同一份代码、同一批测试**，
不存在「两个实现行为不一致」的隐患。代价是 `.app` 里带了一份 .NET 运行时（自包含发布，约 88 MB）。

### 构建

需要 **.NET 10 SDK** + **完整 Xcode**（SwiftUI 的 `@State`/`@Environment` 是宏实现，
编译期要加载 `libSwiftUIMacros` 插件，只随完整 Xcode 分发）。脚本会自动把 `DEVELOPER_DIR`
指向 `/Applications/Xcode.app`，不用改全局 `xcode-select`。

```bash
# 一条命令产出 dist/macos/DayBar.app（含 agent、图标、签名）
./macos/build.sh

# 只做类型检查（改完 Swift 源码快速验证）
export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -typecheck \
  macos/Sources/Shared/*.swift macos/Sources/App/*.swift
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -typecheck \
  macos/Sources/Widget/*.swift
```

产物是 **ad-hoc 签名的免签名版**（自用分发，不公证）。首次运行后：
主程序会写入 `~/Library/LaunchAgents/top.daybar.app.agent.plist` 并用 `launchctl` 加载，
**登录自启**由此生效；agent 挂了由 launchd 自动重启（主程序退出不影响同步，小组件照样是新的）。

### 安装（图形化拖拽）

macOS 上没有「安装程序」，把 `.app` 拖进 `/Applications` 就是安装。仓库带了一个 DMG 打包脚本，
产出标准镜像，**双击后把 DayBar 拖进 Applications 图标即可**，全程图形界面：

```bash
# 一条龙：构建 → 校验 → 签名 → 生成 dist/DayBar-<版本>.dmg
./macos/package-dmg.sh --build

# 发给别人时需要 Developer ID 签名 + 公证（自用可跳过）
./macos/package-dmg.sh --identity "Developer ID Application: 名字 (TEAMID)" --notarize --keychain-profile daybar
```

**装完还差最后一步：把小组件拖到桌面。** macOS 不允许 App 自行摆放小组件，必须手动添加：

1. 首次启动一次 DayBar（宿主 App 必须运行过，系统才会把它的 widget 收进画廊）；
2. 右键桌面空白处 → **编辑小组件** → 搜 **DayBar** → 拖到桌面；
3. 小 / 中 / 大三种尺寸，可在同一面板里切换。

> ⚠️ **必须装进 `/Applications`**（或 `~/Applications`）。直接从 `dist/macos/` 这类构建目录运行，
> 工作台能正常打开，但小组件画廊里**搜不到**——macOS 的画廊只收录已安装的 App。
> 排查命令：`pluginkit -mAvv | grep -i daybar`，看 `Path` 是否指向 `/Applications`。

### macOS 上的数据位置

| 内容 | 路径 |
|---|---|
| 数据库 | `~/Library/Application Support/DayBar/daybar.db`（与 Windows 端同一套结构，可同步） |
| socket | `~/Library/Application Support/DayBar/agent.sock` |
| 小组件快照 | `~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/widget-snapshot.json` |
| 日志 | `~/Library/Application Support/DayBar/error.log` |

免签名的 App 拿不到 App Group entitlement，所以小组件与主程序**不共享容器**，
而是「主程序直接写小组件的容器目录」——两者指向同一个文件，实测可读写。

### 快捷键与深链

| 操作 | macOS |
|---|---|
| 快速录入 | `Ctrl + Option + D`（Carbon 热键，**不需要**辅助功能权限） |
| 立即同步 | `Cmd + Shift + R` |
| 快速录入面板 | `Cmd + Shift + D` |
| 打开某条任务 | `daybar://task/<uid>`（小组件点标题即走这条） |

架构决策与踩坑记录见 [`docs/macOS开发计划.md`](docs/macOS开发计划.md)。

## 数据位置

`%LOCALAPPDATA%\DayBarData\daybar.db`（SQLite），与安装目录 `%LOCALAPPDATA%\DayBar` **平级、在安装目录之外**——覆盖安装新版时安装器只动安装目录，不会再把数据库一起清掉。

- 从旧版（≤ 4.1.3，库在安装根目录里）升级：安装钩子和首次启动都会把旧库搬过来（先看旧根目录，再按文件时间从新到旧看安装器留下的 `DayBar.<随机>` 回滚目录）。新位置已有库时**绝不覆盖**；旧库损坏到打不开时，原样留一份 `daybar.db.unreadable-<时间戳>` 供手工恢复；任何失败都不阻塞启动。
- 首次启动灌的 7 条示例任务**只存在本机**，不登记同步、登录云同步后也不会被推上云端；你亲手编辑或勾选某一条后，它就转成普通任务照常同步。
- 删除该文件会重新生成示例数据。测试和 UI 自动化可用 `DAYBAR_DATA_DIR` 指向隔离目录。

### 隐私与安全边界

- 未登录云同步时：应用无账号、无后台同步，**不发起任何网络请求**；开机启动只写当前用户的 `HKCU\...\Run`。
- 登录云同步后：任务与账号级偏好经你自己部署的 Worker 传输（请绑定 HTTPS 域名）；服务器地址与登录 token 只保存在本机数据库。
- **SQLite 数据库和备份均未加密**：Windows 文件权限不是加密，能读取这些文件的人就能读取任务内容。备份文件也应按同等敏感级别保管。
- CI 每周通过 Dependabot 跟踪 NuGet 与 GitHub Actions 更新，并在每次构建时检查已知依赖漏洞。
- `tools/` 下的数据库调试脚本可直接修改数据；`seed_demo.py` 默认使用新的临时目录，任何已有数据库或真实库必须显式确认并先备份。

## 目录

```
.github/workflows/ci.yml  Windows 锁定还原、格式、零警告构建、测试、漏洞检查、发布验收
                        （另有 macOS job：Core/Agent/测试 + Swift 类型检查 + .app 打包）
AGENTS.md              双机（Windows + macOS）agent 协作约定：分支、PR、锁文件、跨端边界
src/DayBar.Core/        业务层（Windows 与 macOS 共用，不依赖任何 UI 框架）
  Models/TaskItem.cs    任务 / 子任务模型
  Services/Store.cs     SQLite 数据层
  Services/SyncService.cs / SyncStore.cs / SyncJson.cs   云同步引擎与协议
  Services/QuickParse.cs / Ics.cs / Log.cs / MainViewModel.cs
  Services/TaskLabels.cs    分类与优先级的文本标签（替代 UI 层的 Palette 依赖）
  Services/TaskReminder.cs  到期判定（Windows 端与 agent 共用同一份逻辑）
src/DayBar.Agent/       macOS 后台进程 daybar-agent
  Program.cs            入口：持库、跑同步、提醒轮询、小组件命令轮询
  AgentServer.cs        Unix domain socket 服务端（一行一个 JSON）
  Commands.cs           命令分发与 DTO 映射
  WidgetBridge.cs       小组件快照写出 / 命令读取
src/DayBar/
  Program.cs            应用入口
  App.axaml(.cs)        Avalonia 应用与启动、全局异常捕获
  Models/TaskItem.cs    任务 / 子任务模型（跨天区间 SpanFrom/SpanTo、RemindedAt 两分钟重试间隔）
  Services/Store.cs     SQLite 数据层（含 Backup 快照与同步三表：outbox / sync_state / sync_conflicts）
  Services/SyncService.cs    云同步引擎：30s 推拉循环、退避重试、冲突归档、首次引导上传
  Services/SyncStore.cs      同步队列/游标/凭据/冲突归档的数据访问
  Services/SyncJson.cs       同步 DTO 与账号级设置白名单（与 server/daybar-api.js 字段一一对应）
  Services/Backdrop.cs  壁纸采样 + 高斯模糊（常驻条毛玻璃底）
  Services/QuickParse.cs  自然语言解析（日期/时间/时长/分类/优先级/项目）
  Services/ReminderService.cs  20 秒轮询到期任务并弹提醒卡
  Services/Ics.cs       iCalendar 导出（全天/定时事件、优先级、完成状态）
  Services/Startup.cs   开机自启（HKCU Run）
  Services/AppSettings.cs  设置项（主题/字号/透明度/模糊/颜色/锁定/尺寸/提醒）
  Services/Palette.cs   主题与调色板
  Services/Win32.cs     沉底、非激活窗口、圆角、全局热键钩子（GlobalKeyHook）等原生调用
  Services/MainViewModel.cs  任务集合与分组；数据库提交成功后才更新共享集合
  Views/Ui.cs           控件工厂（文字、按钮、勾选框、图标）
  Views/MonthCalendar.cs     月历控件（工作台视图，跨天连条、跨周分行自绘）
  Views/SidebarWindow.cs     常驻条（只做待办：拖动缩放、锁定、自绘右键菜单）
  Views/MainWindow.cs        工作台四视图 + 侧栏
  Views/SettingsView.cs      设置页（含云同步登录/状态/冲突归档）
  Views/TaskEditorWindow.cs  任务编辑窗
  Views/QuickAddWindow.cs    快速录入窗（M5）
  Views/ReminderToast.cs     右下角提醒卡（M5）
  Views/LoginWindow.cs       云同步登录/注册窗（M8）
  Views/Charts.cs            甘特图 / 柱状图（自绘）
macos/                  macOS 原生版
  build.sh              编译 + 组装 .app/.appex + ad-hoc 签名 + 校验
  Sources/Shared/       Models（IPC 契约）/ DayBarClient（socket 客户端）/ AgentLauncher / Palette
  Sources/App/          SwiftUI 工作台：AppMain / WorkbenchView / 五个视图 / 编辑器 / 设置 / 登录 / 快速录入
  Sources/Widget/       WidgetKit 小组件：快照读取、勾选意图（AppIntents）、三种尺寸视图
  Tools/WidgetPreview.swift  离线把小组件渲染成 PNG（开发用，不进 .app）
tests/DayBar.Tests/     解析、事务、ViewModel 原子性、提醒窗口、云同步端到端协议测试（net10.0，Windows/macOS 都能跑）
server/
  daybar-api.js          同步服务端：零依赖 Cloudflare Worker（单文件）
  schema.sql             D1 表结构（幂等可重复执行）
  DEPLOY.md              控制台粘贴式部署步骤
docs/
  开发计划.md            调研结论、选型、里程碑
  使用说明.md            交付版使用手册
  同步设计.md            4.0 云同步协议与取舍（架构/冲突/幂等/安全）
  mockups/live/           真机截图：README 展示的 v4.1.1 工作台与开发计划引用的几张
                         （历史截图与早期草图已清理，需要时从 git 历史取回）
tools/
  cap.ps1 / zoom2.ps1                  按窗口标题截图 / 局部放大
  top_wb.ps1 / restore_wb.ps1          临时置顶、恢复窗口位置（自动化验收用）
  click.ps1 / dblclick.ps1 / move.ps1 / drag.ps1 / type_into.ps1   鼠标键盘注入
  dumpwins.ps1 / focus_at.ps1 / hit.ps1 / focus.ps1                窗口枚举与命中测试
  setdb.py / dbsettings.py / inspect_db.py / seed_demo.py          数据与设置调试
  _scratch/                            一次性调试脚本（历史留档，可删）
```

## 后续规划

- M5（已完成 v3.7）：自然语言快捷录入 + 全局热键 + 到点提醒
- M6（已完成 v3.7）：`.ics` 导出（Outlook / 系统日历可导入或订阅）
- M7（已完成 v3.7）：版本号与页脚、开机自启、数据备份、便携版 zip 打包
- M8（已完成 v4.0）：云同步——自部署 Cloudflare Worker + D1、多设备任务/偏好同步、冲突归档
- 后续可做：真正的自动更新（需发布渠道/签名）、已完成任务按周/按项目归档视图、Outlook 双向同步
- macOS 适配：v4.1 已完成原生 SwiftUI 版（工作台 + WidgetKit 小组件 + agent 进程），详见上文与 `docs/macOS开发计划.md`
- v4.1.1（Windows 已跟进）：工作台整体重做，与 macOS 版同一套布局（左侧导航 + 日历 / 甘特图 / 全部任务 / 已完成 / 回顾与总结 / 设置六页）；日历双击空白格新建任务；提醒按档位提醒、每档只响一次；点提醒卡标题直接打开任务编辑窗；「稍后提醒」改为本机 10 分钟后补弹一次，不再改动任务截止时间、也不推同步；提醒状态只记本机
- v4.1.2：外观设置（主题 / 字号 / 字体颜色 / 常驻条外观与布局）改为**设备级、只存本机**，不再随账号同步——本机改动不上传，服务器上的旧外观值也不回灌、远端删除也忽略；升级后首次同步会自动清掉旧版本残留的外观同步痕迹（本机已存的外观值原样保留）。任务与提醒开关照常同步。macOS 版已同步到 4.1.2 并重打 dmg
- v4.1.2 顺带修掉一个跨设备的旧 bug：账号级设置（提醒开关）在**登录之后**修改不再同步到其他设备——`Store.SaveSettings` 原先「先写新值再读旧值比较」，读到的就是刚写进去的新值，于是永远判定「没变化」而跳过入队，全程不报错。现改为先读旧值再写新值
- v4.1.3（Windows）：工作台侧栏可折叠（收起后 52 宽只留图标，页脚只留居中的展开按钮）、右缘可拖拽调宽（168–220），折叠状态与宽度只存本机；折叠/展开图标换成一对实心 SVG（展开 = 粗竖条、收起 = 细竖条，画的是当前状态）；设置页底部新增「关于」卡片（版本 / 运行环境 / 数据目录）。macOS 版不含这些改动
- v4.1.3（macOS）：① **后台常驻**——关掉工作台不再退出，菜单栏图标、到期提醒、同步继续留着；点 Dock 图标把工作台叫回来（重开只会有一个工作台）。② **升级不丢数据**——任务、外观参数、登录态都在 app 包外，覆盖安装新版即可；并且升级后自动把还在跑的后台 agent 换成新版本（以前 launchd 不重载 job，跑的是上一个构建，界面新后台旧）。③ 删光任务后重启不再灌回示例任务（以前只按「库里有没有任务」判断，把用户删光的库当成首次启动）。④ 打包瘦身：.app 88MB → 18MB，DMG 38MB → 10MB；强制 https、日志不再打印任务标题、签名失败不再吞错。⑤ 顺带修掉测试用的假 HTTP 服务器 Dispose 死锁（会让全量测试整个挂住）
- v4.1.4（Windows）：修掉覆盖安装丢数据——数据目录从安装根目录 `%LOCALAPPDATA%\DayBar` 移到 `%LOCALAPPDATA%\DayBarData`，安装器覆盖安装碰不到它；升级时安装钩子与首次启动都会把旧库搬过来（新位置已有库绝不覆盖，损坏库留 `daybar.db.unreadable-<时间戳>` 副本）。首次启动的 7 条示例任务不再登记同步、不再推上云端，用户亲手编辑或勾选后才转正。macOS 版无改动，仍是 4.1.3
