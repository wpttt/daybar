# DayBar macOS 版开发计划

本文记录 macOS 原生版的架构决策与实施路线。起点是 `v4.0` 分支（`8a94e9e`），Windows 版功能完整、
云同步已上线。macOS 版目标：**功能与 Windows 版对等，常驻形态改为 WidgetKit 桌面小组件**。

---

## 1. 关键决策（2026-12-13 与用户确认）

| 决策点 | 结论 |
|---|---|
| UI 技术栈 | **全 SwiftUI 重写**（工作台 + 小组件），不用 Avalonia |
| 业务层 | **复用现有 C# 代码**，不重写同步协议 |
| C# ↔ Swift 边界 | **独立进程（daybar-agent）+ Unix domain socket** |
| 桌面常驻 | **WidgetKit 系统桌面小组件**，不预留悬浮窗兜底 |
| 首版范围 | 全功能对等（工作台四视图 + 同步 + 提醒 + 热键 + 自启） |
| 分发 | 仅自用，免签名 + ad-hoc 签名，不公证 |

### 1.1 为什么业务层能 100% 复用

审计结论：`src/DayBar` 约 80% 的文件不含任何 Windows 绑定代码，且业务层本身不依赖 Avalonia：

| 模块 | Avalonia 依赖 | 归属 |
|---|---|---|
| `Models/TaskItem.cs` | 无 | Core |
| `Services/Store.cs`（SQLite） | 无 | Core |
| `Services/SyncService.cs` / `SyncStore.cs` / `SyncJson.cs` | 无 | Core |
| `Services/QuickParse.cs`（自然语言录入） | 无 | Core |
| `Services/Ics.cs`（日历导出） | 无 | Core |
| `Services/MainViewModel.cs`（分组/筛选/CRUD） | 无 | Core |
| `Services/AppSettings.cs` / `Log.cs` | 无 | Core |
| `Services/Palette.cs`（调色板） | **有** | UI 侧 |
| `Services/ReminderService.cs`（提醒） | **有**（DispatcherTimer + Toast 窗口） | UI 侧 |

同步协议（`docs/同步设计.md`）与服务端实现（`server/daybar-api.js`）与桌面端无关，
**Mac 端零改动**。服务器地址在登录窗手填，填 `https://api.wpthere.top` 即与 Windows 端同账号同数据。

### 1.2 为什么用独立进程而不是把 .NET 嵌进 Swift

把 C# 业务层暴露给 Swift 有三条路：

| 方案 | 代价 | 风险 | 结论 |
|---|---|---|---|
| .NET 运行时嵌入（hostfxr） | 需要在 Swift 进程里托管 GC、线程、异步回调 | 高 | 否 |
| NativeAOT + C ABI | `Microsoft.Data.Sqlite` 的 AOT 适配、`System.Text.Json` 需改源生成、`Task` 无法直接导出需包同步阻塞层、裁剪标注 | 中高 | 否 |
| **独立进程 + Unix socket** | 一个 console 宿主，复用 `DayBar.Core` 原样；Swift 侧 `NWConnection` 客户端约 350 行 | **低** | **采用** |

选独立进程的决定性理由：**同步层一行不改**。`SyncService` 里最微妙的部分——outbox 按
`created_at` 折叠、首次同步的「先拉后推」引导顺序——在 C# 侧已有专门测试
（`OutboxCollapse_PrefersNewerTimestamp_OverNewerRowid`）。用 Swift 重写等于把这份复杂度
重新推导一遍，风险收益比不划算。

代价是 `.app` 内多带一份自包含 .NET 运行时（约 70 MB），对自用完全可接受。

---

## 2. 总体架构

```
┌─ DayBar.app（Swift 6 / SwiftUI）────────────────────────────┐
│  MenuBarExtra 托盘 · 工作台四视图 · 任务编辑器 · 设置 · 登录   │
│  快速录入窗 · UNUserNotificationCenter 原生通知              │
│  Carbon 全局热键                                               │
└───────────────┬──────────────────────────────────────────────┘
                │ Unix domain socket（JSON Lines）
┌───────────────▼──────────────────────────────────────────────┐
│ daybar-agent（.NET 10 console，自包含）                      │
│  DayBar.Core：Store / SyncService / QuickParse / Ics         │
│  + 命令分发 + 小组件快照写出 + 提醒检测                        │
│  + SQLite 唯一写入者                                          │
└───────────────┬──────────────────────────────────────────────┘
                │ HTTPS
        Cloudflare Worker + D1（api.wpthere.top）
                ▲
┌───────────────┴──────────────────────────────────────────────┐
│ DayBarWidget.appex（SwiftUI + WidgetKit）                    │
│  读 widget-snapshot.json 渲染 · 写 widget-commands.json       │
└──────────────────────────────────────────────────────────────┘
```

### 2.1 三条进程边界上的契约

**① Swift GUI ↔ agent（Unix socket，JSON Lines）**

请求 `{"id":1,"cmd":"tasks.list","args":{...}}`，响应 `{"id":1,"ok":true,"data":{...}}`。
agent 侧额外推送 `{"event":"tasks.changed"}` / `{"event":"settings.changed"}` /
`{"event":"reminder","task":{...}}` 事件。

**② agent ↔ 小组件（文件，经小组件容器目录）**

- agent 写入 `~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/widget-snapshot.json`；
- 小组件从 `NSHomeDirectory() + "/Library/Application Support/DayBar/"` 读同一个文件（沙盒下 `NSHomeDirectory()`
  正是该容器目录）；
- 小组件的「完成」按钮写同目录下的 `widget-commands.json`，agent 取走执行。

**为什么必须绕这一圈（2026-12-13 实测结论）**：WidgetKit 扩展被强制要求 App Sandbox，
PlugInKit 会直接拒绝未沙盒化的 appex：

```
[com.apple.PlugInKit:discovery] rejecting; Ignoring mis-configured plugin at [...appex]: plug-ins must be sandboxed
```

而沙盒进程**够不到真实家目录**——`com.apple.security.files.user.read-write` 只在容器内生效，
实测 `/Users/<user>/Library/Application Support/DayBar` 全部不可写（容器 HOME 被重定向到
`~/Library/Containers/<bundle-id>/Data`）。免费 Apple 账号又拿不到 App Group entitlement。

因此「主程序直接写小组件容器目录」是免付费账号下唯一可行的共享通道：
主程序未沙盒化，可以直接写另一个 bundle 的容器目录；小组件在自己的容器里读到的是同一个文件。
实测已通过（主程序写入 → 沙盒进程读回）。

这样做的原因：WidgetKit 扩展是独立进程，既调不到 C# 业务代码，也不该并发写 SQLite。
走文件后**只有 agent 一个写者**，无 WAL/锁竞争，小组件侧是纯展示 + 一条命令。

**③ 小组件 → GUI（深链）**

小组件点某条任务 → `daybar://task/<uid>` → GUI 启动并跳到任务编辑器。
需要在 `Info.plist` 注册 `CFBundleURLTypes`。

### 2.2 数据放在哪：为什么升级不会丢东西

所有用户数据都在 **app 包之外**，所以「把新版拖到 /Applications 覆盖旧的」
不需要任何迁移步骤：

| 内容 | 位置 | 说明 |
|---|---|---|
| 任务、子任务、设置（外观/字号/提醒开关）、同步游标 | `~/Library/Application Support/DayBar/daybar.db` | SQLite，agent 独占写入 |
| 登录凭据（access token） | macOS 钥匙串 `top.daybar.app.sync` / `sync.token` | 库里只存 `keychain:sync.token` 这个指针 |
| 账号信息（邮箱、userId、服务器地址） | 同上库的 `settings` 表 | `sync.*` 开头 |
| 小组件快照 | `~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/` | 小组件自己的容器 |
| 开机自启 | `~/Library/LaunchAgents/top.daybar.app.agent.plist` | `ProgramArguments` 指向 `/Applications/DayBar.app/...`，路径不随版本变 |

`.app` 包里只有代码与资源，**没有任何用户数据**——包被替换、被删除重装都不影响数据。

⚠️ 唯一的例外是 **agent 进程**：launchd 的 job 不会因为 `.app` 被换掉就重新加载，
跑着的还是上一个构建（后台是旧的、界面是新的，等于只升级了一半）。
现在的做法：agent 通过 `meta.get` 报告自己的**启动时刻**，
主程序拿它跟 bundle 里那个 agent 文件的写入时刻比，早于就是旧的 → `kickstart -k` 换掉。

---

## 3. 相对 Windows 版的能力映射

| 能力 | Windows 版实现 | macOS 版实现 | 复用 |
|---|---|---|---|
| 任务 CRUD / 子任务 / 进度 | `Store.cs` | agent | ✅ 原样 |
| 分组（今日到期/本周内/待安排/已完成） | `MainViewModel` | agent 计算，Swift 渲染 | ✅ 原样 |
| 自然语言快速录入 | `QuickParse.cs` | agent | ✅ 原样 |
| 云同步 / 幂等 / 冲突归档 | `SyncService.cs` | agent | ✅ 原样 |
| `.ics` 导出 / 数据备份 | `Ics.cs` / `VACUUM INTO` | agent | ✅ 原样 |
| 日历 / 甘特 / 回顾 / 全部任务 四视图 | Avalonia 自绘 | **SwiftUI 重写** | ❌ 重写 |
| 任务编辑器 / 设置页 / 登录页 | Avalonia | **SwiftUI 重写** | ❌ 重写 |
| 桌面常驻 | 无边框悬浮窗（沉桌面层） | **WidgetKit 小组件 + 菜单栏图标** | ❌ 换形态 |
| 到点提醒 | 自绘 toast 窗 | **UNUserNotificationCenter**（原生通知） | ❌ 换实现 |
| 全局热键 | `WH_KEYBOARD_LL` | **Carbon `RegisterEventHotKey`**（免辅助功能权限） | ❌ 重写 |
| 开机自启 | `HKCU\...\Run` | **LaunchAgent** | ❌ 重写 |
| 托盘 | `TrayIcon` | **自写 `NSStatusItem`**（左键待办列表 / 右键操作菜单） | ❌ 重写 |
| 打开数据目录 | `explorer.exe` | `NSWorkspace.open` | ❌ 重写 |

**业务逻辑复用率约 100%**；被重写的是 UI 层与平台集成层。

### 3.1 WidgetKit 换掉悬浮窗的得失

**得到的（原先在 Windows 上最难移植的三件事直接免费）**

- 小组件天然位于壁纸之上、窗口之下 → 不用再 hack `HWND_BOTTOM`
- 点击小组件不激活 App → 不用移植 `WS_EX_NOACTIVATE`（macOS 无等价 API）
- 系统自动提供 vibrancy 毛玻璃 → 不用移植 `Backdrop.cs` 的壁纸裁剪模糊

**失去的**

- 细长竖条几何（系统只给 small/medium/large）
- 实时拖拽移动与缩放（由系统小组件摆放机制接管）
- 常驻条不透明度/模糊度的手动调节（交给系统外观）

---

## 4. 实施路线

| 阶段 | 内容 | 产出 | 风险 | 状态 |
|---|---|---|---|---|
| **P0** | 装 .NET 10 SDK；建 `mac` 分支；写本文 | 计划落库 | 低 | ✅ 完成 |
| **P1** | 抽出 `DayBar.Core`（业务层去 Avalonia 依赖），Windows 端改为引用 Core | Windows 端构建绿灯 + 27 测试通过 | 低 | ✅ 完成：Core/Agent/测试 0 warning；Windows Avalonia 工程在 macOS 上交叉编译同样 0 error |
| **P2** | **WidgetKit spike**：手工组装 `.app` + `.appex`，ad-hoc 签名，验证系统能加载与刷新小组件 | 可运行的小组件原型 | **高（先做）** | ✅ 完成：`pluginkit` 列出 `top.daybar.app.widget(0.1.0)` |
| **P3** | `daybar-agent`：socket 服务、命令分发、快照写出、提醒检测；Swift 侧 `DayBarClient` | GUI 与 agent 打通 | 中 | ✅ 完成：22/22 冒烟测试通过 |
| **P4** | SwiftUI 工作台：四视图、编辑器、设置、登录、快速录入、原生通知、托盘、热键 | 完整 Mac 应用 | 中 | ✅ 完成：8 个视图 + 外壳，源码零错误零警告类型检查 |
| **P5** | WidgetKit 完整小组件：分组显示、勾选按钮、深链跳转 | 常驻形态达成 | 中 | ✅ 完成：三种尺寸离线渲染出图，深链跳转实测通过 |
| **P6** | 打包脚本、LaunchAgent 自启、CI 加 macOS job、文档同步 | 可交付 | 低 | ✅ 完成：88 MB `.app`，`codesign --verify --deep --strict` 通过 |

**P2 排最前的原因**：免签名 + ad-hoc 签名的 WidgetKit 扩展能否被系统加载与刷新，无法事先保证。
先花 1 天验证，失败时还有充裕时间调整方向；若把它放在最后才发现不可用，前面全部白做。

### 4.1 构建与打包

本机装了完整 Xcode 27.2（只是 `xcode-select` 指向 CommandLineTools），仍不用 `xcodebuild`：
`swiftc` 直接编译 WidgetKit 代码（`swiftc -target arm64-apple-macosx14.0 … -framework WidgetKit` 通过），
`actool`/`iconutil`/`sips`/`codesign`/`plutil` 均在 `/usr/bin`。因此 `.app` 与 `.appex` 全部**手工组装**：

```
DayBar.app/Contents/
├── Info.plist                  # CFBundleIdentifier / CFBundleURLTypes(daybar://)
├── MacOS/DayBar                # swiftc 产物
├── MacOS/daybar-agent/         # 自包含 .NET 运行时 + agent 可执行文件
├── Resources/AppIcon.icns      # iconutil 由 PNG 生成
└── PlugIns/DayBarWidget.appex/Contents/
    ├── Info.plist              # NSExtensionPointIdentifier = com.apple.widgetkit-extension
    └── MacOS/DayBarWidget
```

**签名顺序（踩过坑，别改）**：

1. 逐个签 `Contents/MacOS/daybar-agent/` 里的每个文件——`Contents/MacOS` 是代码位置，
   里面每个文件都算「嵌套代码」，不签的话 `codesign --verify --strict` 报
   `code object is not signed at all`。托管程序集也能签（`Format=generic`）。
2. 签 `.appex`，**必须带 entitlements**（`com.apple.security.app-sandbox` +
   `files.user.read-write` + `files.user.read.read-only`）。
3. 最后签外层 `.app`，**不要加 `--deep`**。

> `--deep` 会用外层 app 的参数**重新签**嵌套代码，把 appex 的 sandbox entitlements 抹掉
> （`codesign -d --entitlements -` 显示为空）。后果是 PlugInKit 以
> `plug-ins must be sandboxed` 拒绝加载小组件——表现为 `pluginkit` 里查不到这个扩展，
> 但签名校验却「一切正常」，非常隐蔽。

### 4.2 SDK 标记：决定系统给不给新外观

macOS 画哪一套外观，看的是二进制 `LC_BUILD_VERSION` 里记的 **SDK 版本**，
跟「跑在哪个系统上」无关：

| 标记 | 画出来的外观 |
|---|---|
| ≥ 26 | macOS 26 (Tahoe) 起的 Liquid Glass 新外观：侧栏是独立浮动的圆角面板、选中项是圆角胶囊、图标带圆角底色 |
| < 26 | 老外观：侧栏与内容区紧贴、中间一条 2px 分隔线、选中项是直角高亮、图标没有底色 |

CI 在 `macos-15` runner（Xcode 16 / SDK 15.5）上编译：这套符号最老，装到
macOS 14/15/16/25 都不会缺符号。但标记只有 15.5 → macOS 26/27 的用户拿到的是老外观。

`macos/build.sh` 第 5 步用 `vtool` 把标记抬到 26.0：

- 系统按标记画新外观；
- 二进制里引用的符号仍全是 SDK 15.5 时代的 → macOS 14~25 照样能启动
  （那些系统本来就没有新外观可画，会自动退回旧样式）。

Apple 只给了「退出新外观」的 `UIDesignRequiresCompatibility`，**没有**「进入新外观」的开关，
能改的只有标记本身。

⚠️ 标记只影响**外观**。用新 SDK 编译的包（SDK 26.5）会引用 macOS 14/15/16 上
根本不存在的 SwiftUI / stdlib 符号，装到那些系统上直接起不来 —— 那种包不能发给老用户。
所以 `build.sh` 把「编译时 SDK」记进 `artifacts/macos/build-info.txt`，CI 断言它 < 26。

**发布版必须一套包适配所有受支持的 macOS**（2026-12-29 用户明确要求）：

| 要求 | 由什么保证 | 违反了会怎样 |
|---|---|---|
| macOS 14 / 15 / 16 装上能启动 | 编译时 SDK < 26（只引用老系统上就有的符号） | **闪退**（不是报错，是起不来） |
| 最新一代 macOS 装上的是适配该系统的版本 | SDK 标记 >= 26（画 Liquid Glass 新外观） | 装上去是老外观，看着像没升级 |

两条**由脚本强制**，不靠人记：

- `macos/build.sh` 把判定写进 `build-info.txt` 的 `distributable=yes|no`；
- `macos/package-dmg.sh` 出包前读它，不满足直接失败并说明原因；
  本机自测要跳过用 `--allow-new-sdk`；
- CI 额外断言 `distributable=yes`。

⚠️ 由此得出一条发布纪律：**发布包只能由 SDK < 26 的工具链产出**（CI 的 `macos-15`
runner 是 SDK 15.5）。装了新 Xcode 的开发机（比如本机 SDK 27.2）编出来的 `.app`
本地自测没问题，但**发出去会让 macOS 14/15/16 的用户装完闪退**——
`package-dmg.sh` 现在会拦下来，别绕过它。

**顺带消失的一处瑕疵**：老外观下 NavigationSplitView 的分隔线是 **2px**
（实测 x=382、383 两列都是暗像素），看上去就是「一条线右边又多了一条线」；
新外观只有 1px（x=381 一列）。所以那条线不是我们画错的，是老外观自带的——标记改掉后一并消失，不用改代码。

**已验证**（2026-12-25，macOS 27.3）：把 release 的 15.5 二进制标记改成 26.0、重签后启动，
侧栏渲染与本地 27.2 SDK 构建**像素级一致**（分隔线同为 x=381 一列、侧栏底色同为 234/235/240、
侧栏开关按钮同为圆形玻璃按钮）；未改标记的 15.5 版则是老外观（分隔线 2px、方形开关按钮、accent 蓝图标）。
另外标记改成 30.0（高于运行中的系统版本）也能正常启动。

> ⚠️ 比对外观时务必让两个 app 处于**相同的焦点状态**：窗口激活与未激活的渲染差别很大
> （未激活时红绿灯变灰、选中项变灰、图标不带上色），拿激活态的图和未激活态的图比会得出
> 完全错误的结论。`screencapture -l` 对被完全遮挡的窗口还可能返回陈旧画面，
> 稳妥做法是启动后立刻抓、且用同一套脚本抓每一个版本。

---

## 5. 实机验证结论

| # | 风险项 | 状态 |
|---|---|---|
| 1 | ad-hoc 签名的 WidgetKit 扩展能否被系统加载、能否按 `WidgetCenter.reloadTimelines` 刷新 | ✅ **已验证**（2026-12-13/14）：加 `com.apple.security.app-sandbox` entitlement 后 `pluginkit` 正常列出 `top.daybar.app.widget(0.1.0)`；离线渲染三种尺寸均正常出图 |
| 2 | 免签名（无 App Group）时扩展如何与主程序共享数据 | ✅ **已验证**：主程序写小组件容器目录 `~/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar/`，沙盒扩展从 `NSHomeDirectory()` 相对路径读回，实测可读写 |
| 3 | Carbon `RegisterEventHotKey` 在无辅助功能权限下是否稳定唤起 | ✅ **已验证**：签名调对了（见 4.1 注释里的 API 形状），`RegisterEventHotKey` 不需要辅助功能权限 |
| 4 | `UNUserNotificationCenter` 在免签名 `.app` 中是否需要额外 entitlement | ✅ **已验证**：免签名 `.app` 无需额外 entitlement 就能弹通知。⚠️ 但**用户必须授权**：拒绝过之后 `add(request)` 照样返回成功、通知却被静默丢弃（见 5.2 第 13 条） |
| 5 | 小组件的交互按钮（AppIntents）在免签名下能否写回命令文件 | ✅ **已验证**：`ToggleDoneIntent` 用 `Int` 作参数（AppIntents 不支持 `Int64`），写命令文件由 agent 轮询执行 |
| 6 | LaunchAgent 拉起 agent 后，Unix socket 的路径长度是否触及 macOS 104 字节上限 | 用 `~/Library/Application Support/DayBar/agent.sock`，约 60 字节，安全 |
| 7 | 沙盒小组件读取 `~/Library/Containers/<其他 bundle>` 之外的路径 | 已证否：沙盒 HOME 被重定向，`files.user.read-write` 只在容器内生效 |
| 8 | 多个 agent 实例抢同一个数据库 | ✅ 已解决：agent 启动时抢 `DataDir/agent.lock`（`FileShare.None` → `flock`），抢不到就安静退出 |

### 5.1 构建环境的两处关键事实

- **必须用完整 Xcode 的工具链**。SwiftUI 的属性包装器（`@State`/`@Environment`…）是宏实现，
  编译期要加载 `libSwiftUIMacros` 插件——它**只随完整 Xcode 分发**，CommandLineTools 里没有。
  本机装了 Xcode 27.2 但 `xcode-select` 指向 CommandLineTools，因此构建脚本里显式
  `export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer`（不需要 sudo 改全局设置）。
- 手工组装 `.app` / `.appex` 完全可行：`swiftc` 编译 + `iconutil`/`sips` 生成资源 +
  `codesign` 签名，四个工具 `/usr/bin` 下都有。

### 5.2 二十五个「不报错但功能是坏的」坑

macOS 上这类问题特别费时间，因为**所有步骤都显示成功**：

1. **窗口恢复状态**：macOS 会记住窗口标识并尝试恢复。若残留的记录指向一个已不存在的场景
   （比如 spike 阶段的 `SwiftUI.WindowGroup<SpikeView>`），系统会尝试恢复那个窗口，
   结果新应用**一个窗口都开不出来**，而进程活着、`applicationDidFinishLaunching` 也跑了。
   排查线索：`log show --predicate 'process == "DayBar"'` 里能看到
   `savedIdentifier=SwiftUI.WindowGroup<...>`。
   ⚠️ 别用「构建时删掉 Saved Application State」来绕：那是在拿用户的数据当临时文件使。
   现在改成根上不写——`AppMain` 里设 `NSQuitAlwaysKeepsWindows = false`，
   系统不再保存窗口状态，也就没有陈旧状态可恢复。
2. **`--deep` 抹掉嵌套代码的 entitlements**：见 4.1。
3. **`ImageRenderer` 渲染不出 `Link`**：`Link` 在 ImageRenderer 里会被画成「不支持」的黄色占位块，
   看起来像布局坏了。离线预览小组件要用 `NSHostingView` + `cacheDisplay`。
4. **从构建目录直接运行 → 工作台能开，但小组件画廊里搜不到**（2026-12-14 实测）：
   macOS 的「编辑小组件」面板只收录**已安装**（在 `/Applications` 或 `~/Applications`）的 App。
   从 `dist/macos/DayBar.app` 直接双击时，主程序一切正常，但 `pluginkit` 虽能列出
   `top.daybar.app.widget`，画廊面板里却搜不到 DayBar——**扩展本身完全正常，位置不对而已**。
   排查：`pluginkit -mAvv | grep -i daybar` 看 `Path` 指向哪儿；
   移到 `/Applications` 后 `killall chronod` 刷新缓存即可。
   注意 `chronod` 的日志才是真相：
   `log show --predicate 'eventMessage CONTAINS[c] "daybar"' --last 10m`
   看到 `Updated extension` + `Launching process` 才算系统真的接管了扩展。
5. **agent 变成主程序的子进程，launchd 失去监管**（2026-12-14 实测）：启动流程里
   `bootstrap()` 和 `ensureRunning()` 都会走到 `startViaLaunchctl()`，而它原本**每次都先
   `bootout`**。第二次 bootout 把 launchd 刚拉起来的 agent 杀了 → `waitUntilReady` 等不到
   socket → 回退到 `spawnDirect()` → agent 的 PPID 变成主程序，launchd 那边
   `launchctl print` 显示 `state = not running` + `last exit code = 0`
   （`KeepAlive` 的 `SuccessfulExit=false` 意味着退出码 0 就不重启）。
   表面完全正常：agent 在跑、socket 通、同步正常，但**「agent 崩了 launchd 自动重启」的保证
   没了**。修法：`installLaunchAgent()` 返回「内容是否变了」，只有变了才 bootout 重新加载；
   没变时 job 已加载就绝不能动它。
6. **重连把 agent 反复杀掉，agent 永远起不来**（2026-12-14 实测）：`DayBarClient` 的重连
   定时器每 5 秒跑一次，只要没连上就 `relaunch()` → `launchctl kickstart -k`（**先杀后起**）。
   而 agent 从被拉起到 socket 就绪要好几秒，下一次 tick 又把它杀掉再拉一个新的 →
   无限 churn。表现：`launchctl print` 里 `runs` 一直涨、`state = spawn scheduled`、
   socket 文件在但 `connection refused`、launchd 的 KeepAlive 根本没机会生效。
   修法两处：`kickstart` **去掉 `-k`**（job 已加载就交给 launchd 的 KeepAlive），
   以及 `reconnect()` 加**防重入**标志（`await waitUntilReady()` 最长 10 秒，
   期间定时器还会再触发，两次重连叠加就会互杀）。
   排查线索：`launchctl print gui/$(id -u)/top.daybar.app.agent | grep -E 'state|runs'`，
   `runs` 持续增长就是 churn。
7. **外观设置全是死的**（2026-12-14 实测）：设置页有「主题 / 字体大小 / 字体颜色」，
   值也确实存进了 `settings_kv`，但**没有任何代码读它们**——
   视图里 121 处 `.font(.system(size:))` 全写死，颜色固定 `Palette.text`，
   深浅色则由 `NSColor` 按**系统**外观解析（没人设过 `NSApp.appearance`）。
   表现：设置页滑块拖得动、存得下，界面上一点变化都没有。
   修法：`Palette` 增加运行时的 `fontScale` / `textColorOverride`，
   视图统一走 `Palette.font(...)`；`ThemeRuntime.apply` 在设置加载时落到运行时，
   主题则设 `NSApp.appearance`（`nil` = 跟随系统）。
   **新增外观项时别再写死字号**——一律用 `Palette.font(size)`，
   否则下次改设置又会「存得下但不生效」。
   验证：`macos/Tools/AppearancePreview.swift` 用真实 Palette 离屏渲染不同
   fontScale / textColorIndex 的对比图（macos/Tools/ 下，和 WidgetPreview 一个路子）。
8. **旧读线程把新连接的状态也弄坏 → 每 5 秒重连一次**（2026-12-15 实测）：
   `DayBarClient` 重连时 `socket.connect()` 会先 `close()` 旧 fd，
   而阻塞在旧 fd 上的读线程醒来后会把 `connected` 改成 false——
   连的是**新**连接，状态却被**旧**线程改掉了。于是界面一直挂着
   「未连接到后台服务」，每 5 秒重连一次；而每次重连都会重新读一遍设置、
   重新落一次外观，**表现就是「点一下主题，窗口隔几秒闪一次、颜色来回跳」**。
   修法：给连接加「代数」`connectionGeneration`，读线程收尾时只有在
   「我还是当前这一代」时才允许改 `connected`；另外 `reconnect()` 里
   若 socket 还连着就直接返回，不要重连。
   排查线索：界面顶部出现「未连接到后台服务」但 agent 那边连接数正常，
   就是这个坑（连接数正常 = socket 是通的，只是状态标志被改坏了）。
9. **SwiftUI 的窗口不跟着 `NSApp.appearance` 变**（2026-12-15 实测）：
   `WindowGroup` 创建窗口那一刻就按当时的系统外观把窗口定好了色，
   之后只设 `NSApp.appearance` 不一定带得动它。
   症状很典型：工作台还是浅色，而同一进程里的原生菜单已经变深色了——
   用户看到的就是「右键菜单是深色的、跟工作台不是一个配色」和
   「深色主题点了完全没反应」。
   修法：设完 `NSApp.appearance` 之后**逐个窗口同步外观**
   （`window.appearance = target`，`nil` = 跟随 App），并在场景 onAppear 时
   `ThemeRuntime.reapplyAppearance()` 再贴一次（新建的窗口也要跟上）。
   附带：`NSMenu` 也要显式 `menu.appearance = NSApp.appearance`，
   否则菜单永远按系统外观画，工作台改了主题它不变。
10. **macOS 菜单控件会把图形压成单色**（2026-12-15 实测）：
    `Picker(pickerStyle: .menu)` / `Menu` 的**图标**只渲染文字；
    就算换成 `Circle` 形状，菜单控件也会把它栅格化成单色模板图——
    四个分类前面的小圆点全是同一个颜色，分不出是哪个分类。
    修法：这类「色点 + 文字」的选择器**不要用菜单控件**，
    改成自绘的按钮组（圆点自己画，颜色一定是分类色）。
    同理，`Palette` 里的颜色必须是 `static let`：
    写成 `static var text: Color { ... }` 会每次访问都新建 Color，
    SwiftUI 认为颜色一直在变 → 视图反复重绘（窗口闪动的隐形推手）。
11. **提醒状态参与同步 → 另一台设备提醒过，本机就再也不响**（2026-12-15 实测）：
    `reminded_at` 原本在 `SyncJson.ToDto` 里，pull 通道的 `ApplyServerTask`
    又会用服务端的值覆盖本地的 `reminded_at`。于是
    **Windows 端提醒过的任务，mac 端就再也不会弹**——因为「本机提醒时刻」
    被别的设备的提醒记录顶掉了。
    症状：同一个任务 Windows 有 toast、mac 端毫无反应，而 agent 日志里
    一次提醒判定都没有。
    修法：**提醒状态是设备本地的**，既不进同步 DTO，
    也不接受服务端下发的值；改成记「已提醒到第几档」
    （`TaskItem.RemindedStage` + `tasks.reminded_stage` 列）。
    写提醒状态要走专用的 `Store.UpdateReminderState`，别走 `UpdateTask`——
    那会把一次提醒变成一次同步推送，一个任务凭空多出 6 个版本变动。
    排查线索：`SELECT id,title,reminded_at FROM tasks` 里
    `reminded_at` 有值、但那个任务从没在本机弹过，就是这个坑。
12. **通知挂在窗口上 → 窗口一关，提醒跟着丢**（2026-12-15 实测）：
    `.onChange(of: client.pendingReminder)` 挂在 `WindowGroup` 的内容上，
    窗口一关视图就销毁，提醒事件没人接。
    修法：通知改由 `AppDelegate` 统一弹（进程常驻，跟窗口无关），
    窗口只是「展示」不是「接收端」。
13. **系统通知授权被拒 → 提醒一条都不会响，而代码里一切正常**（2026-12-15 实测）：
    `UNUserNotificationCenter.add(request)` 在没有授权时**不报错**，
    框架照样返回 `hasError: 0`，但守护进程会把通知丢掉。
    本机实测状态是 `authorizationStatus == .denied`（1），
    所以「mac 端毫无反应」的真正原因不是代码，是**用户早前拒绝过通知授权**。
    排查线索（NSLog 走 stderr，被 `open` 启动时是 /dev/null，一条都留不下，
    必须用 os_log）：
    `log show --info --predicate 'subsystem == "top.daybar.app"'`
    → `通知授权状态 status=1 banner=2`（1 = 已拒绝）。
    修法：设置页显示「系统通知未授权」+「去开启」按钮
    （`x-apple.systempreferences:com.apple.Notifications-Settings.extension`），
    再配一个「发送测试通知」按钮，把「系统通知这条路」和「提醒判定」分开验证。
14. **补发没有上限 → agent 每次重启都把陈年逾期的任务弹一遍**（2026-12-15 实测）：
    提醒判定写成「只要这一档还没提醒过就补」的话，
    装更新/重启机器之后，一堆早就逾期的任务会一次性弹出来（实测 4 条），
    用户看到的是「一开机就是十条通知」。
    修法：给每一档加**补发窗口**（提前一天 12 小时 / 提前一小时 45 分钟 /
    提前 15 分钟 20 分钟 / 到期 30 分钟 / 逾期每小时 30 分钟），
    超窗就不补。agent 启动后还要先等 8 秒再开始扫，
    给主程序重连的时间（否则推出去没人接），并且把最近 10 分钟的提醒留一份底，
    等客户端连上来补发给它。
15. **`SaveSettings` 先写后读 → 账号级设置永远进不了同步队列**（2026-12-16 实测）：
    `Store.SaveSettings` 的写法是「先把新值写进 settings 表，再 SELECT 出来当『旧值』比较」，
    于是读回来的**就是刚写进去的新值**，`旧值 == 新值` 恒成立，
    每个键都被判定「没变化」而跳过 outbox 登记。
    后果：`remindEnabled` 改了永远不推给别的设备——本机立刻生效（UI 直接读内存），
    另一台还是老样子，**全程零报错、零日志**。
    为什么之前没发现：首次同步走的是 `EnqueueBootstrap` 引导路径（按「没有版本号」补登记），
    不经过这段比较逻辑，所以「第一次同步能带上」把问题掩盖住了；
    只有「登录之后再改设置」才会暴露。
    修法：**先读旧值、再写新值、最后按「旧值 ≠ 新值」决定是否入队**。
    这条对 Windows 端同样生效（两端共用 `DayBar.Core`）。
    教训：判断「值有没有变」必须在**写之前**拿旧值，写完再读等于没读。
16. **设置页版本号硬编码 → 发版后忘了改，显示的还是旧版本**（2026-12-16 实测）：
    mac 设置页底部原本写死 `Text("DayBar 0.1.0 (macOS)")`，
    打包脚本把版本号写进 `CFBundleShortVersionString`，但这行字跟它没有任何关系——
    已经发到 0.1.2 了，设置页还写着 0.1.0，**不报错，只是信息是错的**。
    修法：改成从 `Bundle.main` 读 `CFBundleShortVersionString`，以后发版自动跟上。
17. **自动重连从来没生效过**（2026-12-18 实测）：
    `DayBarClient.reconnect()` 用 `socket.isConnected` 判断「还连着」，
    而 `isConnected` 只看 fd 开没开。agent 死了以后客户端这头的 fd **仍然是打开的**
    （内核只关对端那侧）——于是每次重连都误判「还连着」直接 return，
    退避计时器白转，agent 挂了之后界面永远挂「未连接到后台服务」。
    症状极有迷惑性：重连逻辑**看起来在跑**（定时器在、次数在涨），就是永远连不上。
    修法两处：读线程发现断线就 `socket.close()`（关掉之后 `isConnected` 才真的
    表示「还连着」）；`reconnect()` 改看 `connected` 状态位。
    排查线索：杀掉 agent 后看界面是否在几秒内自己恢复（批 4 实测 6 秒内恢复）。
18. **深链打开的任务被丢弃**（2026-12-18 实测）：
    `openTask()` 是「立刻发通知 + 清空 uid」，而通知发出去的时候
    工作台窗口可能还没挂上（深链、通知点击、菜单栏点任务都走这条路）——
    没人收，任务就无声无息地丢了。表现：点深链 `daybar://task/<uid>` 什么也不发生，
    没有任何报错。
    修法：新增 `TaskOpener`（请求先记下，工作台 `.onAppear` 时来取；
    视图已经活着则当场送到），三条路共用一套事件驱动机制。
    别再用「每 200ms 重发一次通知、最多 6 次」——又慢又吵，窗口开得更慢时照丢。
19. **裁剪（PublishTrimmed）会把反射序列化整个搞坏**（2026-12-18 实测）：
    开 `PublishTrimmed=true` 能把 agent 从 85MB 裁到 25MB，但 .NET SDK 会连带
    把 `System.Text.Json` 的**反射解析器整个删掉**，运行时报
    `Reflection-based serialization has been disabled for this application`——
    而 IPC 与同步协议全是靠反射序列化 DTO 的，一开就全线崩（socket 连上但不回话）。
    把 `JsonSerializerIsReflectionEnabledByDefault` 打开也救不回来：解析器本身已被裁掉。
    **两个坑叠在一起**，且都不会报错、只是静默不生效：
    a. 保留清单的 item 名是 `TrimmerRootDescriptor`（不是 `TrimmerDescriptor`）；
    b. 程序集名要写**发布时的真名**——`DayBar.Agent` 的 csproj 里
       `<AssemblyName>daybar-agent</AssemblyName>`，所以是 `daybar-agent`；
    c. 光保留程序集还不够：**DTO 的无参构造**也会被裁掉（ILLink 看不见反射调用，
       `IpcRequest` 整个 app 里没有任何地方 new 过），运行时报
       `Deserialization of types without a parameterless constructor`。
    修法：`src/DayBar.Agent/linker.xml` 里把 STJ 整个程序集、加上我们两个程序集
    的全部类型（`<type fullname="*" preserve="all" />`，写在 type 上才保留构造函数）
    都保留下来。
    验证方式：拿裁剪版与未裁剪版**同时**跑一遍 agent，逐条比对 15 个命令的
    JSON 输出（逐字节一致才算过），别只看「能启动」。
    效果：agent 85MB → 14MB，.app 88MB → 18MB，DMG 38MB → 10MB。
20. **「库里没任务」不等于「首次启动」**（2026-12-18 实测）：
    首启会灌 7 条示例任务让用户看到它能干什么，判定条件原先只看
    `Tasks.Count == 0`。但用户把任务**全删光**之后重启，库里同样一条不剩——
    于是示例任务又冒出来，看起来像是应用不认你的删除，反复删反复出现。
    运行期刷新（同步落地）已经绕开过这个坑（走 `ReloadFromStore`），
    但**进程重启**这条路没绕开。
    修法：库里两种「空」要用**建表之前**的快照区分开——`Store.IsFreshDatabase`
    （建表前查 `sqlite_master` 里有没有 `tasks` 表）+ 一进程最多灌一次的 `_seeded` 标记。
    排查线索：删光任务 → 重启 agent → `tasks.list` 又变 7 条。
21. **SwiftUI：关掉最后一个窗口 = 整个 App 退出**（2026-12-19 实测）：
    `WindowGroup` 的默认行为是「最后一个窗口关掉就退出」。
    对一个常驻菜单栏的应用来说，这等于「关掉工作台 = 菜单栏图标、到期提醒、
    全局快捷键一起没了」，用户会以为软件崩了。
    修法：`AppDelegate.applicationShouldTerminateAfterLastWindowClosed` 返回 `false`，
    配合 `applicationShouldHandleReopen`（点 Dock 图标把工作台叫回来）。
    排查线索：关掉窗口后 `pgrep DayBar` 还在，但菜单栏图标没了 → 是图标跟着窗口走了。
22. **升级后后台跑的还是旧 agent**（2026-12-19 实测）：
    launchd 的 job 不会因为你把新的 .app 拖进 /Applications 就重新加载——
    `ProgramArguments` 路径没变（还是 `/Applications/DayBar.app/...`），
    launchd 认为 job 没变，跑着的还是**上一个构建**的 agent。
    表现：界面是新的、后台是旧的；改了功能却「没生效」，还容易误判成 bug。
    修法：agent 通过 `meta.get` 报告自己的**启动时刻**，
    主程序拿它跟 bundle 里那个 agent 文件的写入时刻比，早于就是旧的 → `kickstart -k` 换掉。
    ⚠️ **不能比文件哈希**：旧进程的路径上已经是新文件了，比出来永远「一样」。
    也不能靠版本号：版本号不随每次构建变（约束里也要求不 bump）。
23. **仓库里留着中间产物，聚焦搜索会搜出两个 DayBar**（2026-12-19 用户反馈）：
    `dist/macos/DayBar.app` 是打包用的中间产物，留在项目目录里会被 Spotlight 索引，
    于是机器上出现两个 DayBar（/Applications 一个、项目目录里一个），
    搜出来两个、点错的那个还是旧版本，看着像装了两份。
    修法：`package-dmg.sh` 打完包把中间产物删掉（`KEEP_APP=1` 可保留），
    另配 `macos/clean.sh` 清理旧版本 DMG 与过期截图。交付物只有一个 DMG。
24. **重开工作台会开出两个**（2026-12-19 实测）：
    关掉工作台后点 Dock 图标，屏幕上出现**两个**工作台。
    两条路各开一个：SwiftUI 的 `WindowGroup` 自己响应 reopen 会开一个，
    应用这边 `applicationShouldHandleReopen` 里 `openWindow(id:)` 又开一个。
    ⚠️ 而且**不能立刻**自己开：SwiftUI 的响应是**异步**的，
    此刻去查「有没有工作台窗口」一定查不到（窗口还没建好）→ 自己那次必然多开一个。
    修法：reopen 时**先等 0.45 秒**再判断要不要补开；
    再加一道兜底 `WorkbenchWindow.keepSingle()`，把多出来的工作台关掉
    （不变量：屏幕上永远只有一个工作台）。
    排查线索：`tell application "System Events" to tell process "DayBar" to get count of windows`。
25. **测试用的假 HTTP 服务器也会 Dispose 死锁**（2026-12-19 实测）：
    `tests/DayBar.Tests/MiniHttpServer` 用的是**同步** `AcceptSocket()`，
    .NET 在 Unix 上让 `TcpListener.Stop()` 等挂起的 accept 结束，
    而 accept 只在有新连接时才结束 → `Stop()` 永远等不到 → **整个测试进程卡死**
    （不是失败，是挂住，连 `--blame-hang` 都只显示「测试跑着跑着卡死」）。
    症状迷惑性极强：断言全过了（卡在 `using` 释放时），看起来像产品代码坏了。
    跟 4.0 起 agent 的 Dispose 死锁是同一类（那边修在 `AgentServer.AcceptLoopAsync`）。
    修法：改用**可取消的异步 accept**（`AcceptSocketAsync(ct)`），
    Dispose 顺序必须是「先 Cancel → 再等 accept 循环退出 → 最后 Stop」。
    抓现场的办法：`dotnet-dump collect -p <testhost 进程> --type Mini` + `clrstack -all`。

### 5.3 离线渲染小组件（开发用）

`macos/Tools/WidgetPreview.swift` 读真实快照 `widget-snapshot.json`，按三种尺寸渲染成 PNG，
不用往桌面拖小组件就能验证渲染：

```bash
cd /Users/wpt/GitHub/daybar
export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -o /tmp/widgetpreview \
  macos/Sources/Widget/WidgetShared.swift macos/Sources/Widget/ToggleDoneIntent.swift \
  macos/Sources/Widget/DayBarWidget.swift macos/Tools/WidgetPreview.swift \
  -framework SwiftUI -framework WidgetKit -framework AppIntents
DAYBAR_WIDGET_DIR="$HOME/Library/Containers/top.daybar.app.widget/Data/Library/Application Support/DayBar" \
  /tmp/widgetpreview /tmp/widget-out
```

（`DAYBAR_WIDGET_DIR` 是给非沙盒进程用的环境变量口子：小组件在沙盒里 `NSHomeDirectory()`
被重定向到容器目录，而预览工具不在沙盒里，得显式指过去。）

### 5.4 离屏渲染工作台界面（开发用）

`macos/Tools/UiSnapshot.swift` 连上正在跑的 agent，把工作台几个视图
（日历 / 甘特图 / 全部任务 / 菜单栏待办列表 / 任务编辑器）用**真实数据**渲染成 PNG，
用来肉眼核对对齐、间距、配色：

```bash
cd /Users/wpt/GitHub/daybar
export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
APPFILES=$(ls macos/Sources/App/*.swift | grep -v AppMain.swift)   # AppMain 有 @main，会抢 _main
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -o /tmp/uisnapshot \
  macos/Sources/Shared/*.swift $APPFILES macos/Tools/UiSnapshot.swift \
  -framework SwiftUI -framework AppKit
/tmp/uisnapshot /tmp/ui-out
```

注意：离屏渲染的窗口**没有系统外观**，NSColor 的动态色会解析成深色变体，
所以**配色**要在真机上看（`screencapture -l <窗口id>` 可以只抓某一个窗口），
离屏图只用来对**布局**。

## 6. 0.2.0 升级计划（macOS）

> 对应 Windows / Core 的 0.2.0 改动。**已于 2026-12-29 在 Mac 上实施完毕**（分支 `feat/macos-420-align`）：
> 必做项（6.3）与概览页对齐（6.4）都已做完，版本号提到 0.2.0。
> 下面这份清单保留作实施记录与口径依据。

### 6.0 实施结果（2026-12-29）

| 项 | 状态 | 落点 |
|---|---|---|
| 6.3 必做项（编辑器 / 菜单栏 / 全部任务 / 快速录入 / 悬停文案 / 导航改名 / 提醒文案） | ✅ 已完成 | `macos/Sources/App/*`、`macos/Sources/Shared/Models.swift` |
| 6.4 概览页（热力图 / 三面板 / KPI 联动 / 默认视图） | ✅ 已完成 | 新增 `macos/Sources/App/OverviewView.swift`（原 `ReviewView.swift` 已删除） |
| 概览数据来源 | ✅ 新增 `tasks.overview` IPC 命令（只增不改） | `src/DayBar.Agent/Commands.cs`、`src/DayBar.Agent/Ipc.cs`、`docs/IPC契约.md` 4.4.1 |
| 版本号 0.1.5 → 0.2.0 | ✅ | `macos/build.sh`、`docs/使用说明.md` |

实施中与本清单的两处偏差（都已按 Windows 端实际行为对齐）：

1. **分段选择器文案**用「仅起始时间（每日 9:00 提醒）」而不是「每日 09:00 提醒」——
   Windows 端 `TaskEditorWindow` 就是「9:00」，两端字面一致更重要。
2. **新建任务的默认起始时间**保留「今天 09:00；若已过则往后取整到 15 分钟」——
   这正是 Windows 端 `TaskEditorWindow` 的算法（不是清单里建议的「统一成今天 09:00」）。

本机验证：`dotnet test` 108 项全绿、`swiftc -typecheck`（App/Shared、Widget、Tools）零错误、
`bash macos/build.sh artifacts/macos` 产出 18 MB 的 `.app` 且 `codesign --verify` 通过；
真正的分发包仍由 CI（`macos-15` runner，SDK 15.5）出——本机只有 SDK 27.2，
用它编出来的包引用了 macOS 14/15/16 上不存在的符号，发不出去。

### 6.1 目标与原则

- **目标**：本次只做 macOS 端对齐，不引入新功能；把 Swift 界面与交互按 Core 的 0.2.0 规则改过来，使 mac 版与 Windows 版行为一致，并把版本从 0.1.5 提到 0.2.0。
- **原则一：Core 已就位，Swift 只做适配**。`daybar-agent` 引用 `src/DayBar.Core`，Core 已按 0.2.0 规则改好（分组、提醒、日历、甘特、quickParse 全部生效），Swift 端**不重复实现业务判定**，只改 UI 展示、表单读写与文案。
- **原则二：验证靠 macOS CI 兜底**。本机（Windows）无法编译 Swift，Swift 改动靠 CI 的 `build-test-macos`（`swiftc -typecheck` + `macos/build.sh`）验证；Windows 端已本地验证，PR 描述里写明两端验证方式。
- **原则三：协议只增不改**。`softDue` 字段保留（兼容旧数据与老客户端），新增概览统计若走 IPC 只增命令、不改既有命令语义。

### 6.2 当前状态

- **Core 共享代码已升级**（本分支 `src/DayBar.Core/`）：
  - `TaskItem` 的 `BarFrom` / `BarTo` / `RangeText` 已去除软期限（`RangeText` 仅起始时显示「起始 · M月d日 HH:mm」）；
  - `TaskReminder` 支持「仅起始」每日 09:00 提醒（档位基址 `StageDailyBase = 100`），不再读 `SoftDue`；
  - `MainViewModel` / `TaskQuery` 把仅起始任务归入「待安排」（按 `StartAt` 排序）；
  - `CalendarQuery` 仅起始任务只占起始日当天（`due = null`，不产生 `bars`）；
  - `GanttQuery` 仅起始任务只画 `StartAt` 起点（`isPoint = true`）；
  - `QuickParse` 无日期时生成仅起始任务（`Start = 今天 09:00`，`HasDeadline = false`）；
  - 新增 `OverviewStats.Build(IEnumerable<TaskItem> tasks, DateTime today, int rangeDays)`，返回 `Done` / `Overdue` / `Pending` 三个列表与 `YearHeat` 全年每日计数（按任务覆盖日计数，含已完成；仅起始只计 `StartAt` 当天）。
- **Windows 端已升级**：导航「回顾与总结」改名「概览」并设为默认视图；概览页顶部全年日历热力图、7/30 天完成柱状图改造、时间分布与项目统计宽屏并排、三面板任务明细、KPI 可点击定位且数字 = 面板条数；甘特图悬停与日历一致。
- **macOS 端**：✅ 已于 2026-12-29 对齐（见 6.0）。下述「本次未改」的描述是实施前的状态快照。
- **影响方式**：`daybar-agent` 引用 `DayBar.Core`，Core 的新行为会立即作用到 macOS 的 agent / APP（分组、提醒、日历、甘特、quickParse），而 Swift UI 还按旧假设展示。因此必须按下面清单把 UI 对齐，否则会出现「有软期限开关但保存后无效」「无期限文案与实际仅起始不一致」等问题。

### 6.3 变更清单（按文件）

#### 1. `macos/Sources/App/TaskEditorView.swift`

- 顶部注释（3–4 行）与 `labelColumnWidth` 注释（50 行）里的「软期限」文案改掉。
- 状态：删除 `softOn`（36 行）、`softDate`（37 行）；保留 `hasDeadline`（33 行）、`start`、`due`。
- `deadlineSection`（203–249 行）：
  - Picker 两个选项改为 `Text("设定结束时间")`（tag true）与 `Text("仅起始时间（每日 09:00 提醒）")`（tag false），去掉「最近完成即可（无期限）」。文案带提醒提示，避免用户不知道「仅起始」会每天 09:00 提醒；若嫌长可简写为「仅起始时间」并在下方说明行补充。
  - `hasDeadline == true` 分支保持：起始 DatePicker + 结束 DatePicker + 一天 / 一周。
  - `hasDeadline == false` 分支：删掉「软期限」整行（Toggle `设软期限（仅轻提示）` + DatePicker，235–243 行），改为一行说明（如「仅起始：不设结束时间，每天 09:00 提醒一次直到完成」）。
  - 建议：`hasDeadline == false` 时也显示「起始」DatePicker（或把起始行提到 Picker 外、两种模式都可见），因为仅起始任务 `StartAt` 必填。
- `seed()`（336–369 行）：
  - 删除 `t.soft` → `softOn` / `softDate` 的读取（349–354 行）。
  - 新建分支：`hasDeadline = false`，`start = defaultStart()`，`due = nextDayAt18(start)`；不再初始化 `softDate`。
  - 旧数据兼容：即使 `t.softDue` 非空也忽略（Core 已不读它）。
- `defaultStart()`（371–388 行）：0.2.0 规则「缺省今天 09:00」。当前实现若 `initialDate == nil` 且 09:00 已过，会取「现在往后取整到下一个 15 分钟」；建议与 Windows 核对并统一为「缺省今天 09:00」（或保留现行为但明确写入文档）。`initialDate != nil` 时取该天 09:00 的逻辑保留。
- 删除 `defaultSoftDay`（390–392 行）。
- `save()`（442–496 行）：
  - `t.hasDeadline = hasDeadline`；`t.startAt = Epoch.ms(start)`。
  - `hasDeadline == true`：校验 `due >= start`，`t.dueAt = Epoch.ms(due)`，`t.softDue = nil`。
  - `hasDeadline == false`：`t.dueAt = nil`，**`t.softDue = nil`**（不再写软期限，也不再做 `softDate >= startDay` 校验）。
  - 新建 `TaskDTO(...)`（450–455 行）的 `softDue` 传 `nil`。
- 校验提示：结束时间早于起始的报错保留；删除「软期限不能早于起始日期」。

#### 2. `macos/Sources/App/MenuTaskList.swift`

- 文件头注释（5–12 行）的分组说明更新：本周内只按 `DueAt`；待安排 = `hasDeadline=false`（仅起始），不再提软期限。
- 行尾时间显示（约 132 行 `if let due = task.deadline`）：`hasDeadline == false` 的任务 `dueAt` 为 `nil`，目前什么都不显示。建议补 `else if let start = task.start` 显示 `StartAt`（或「仅起始」标记），避免仅起始任务在菜单栏没有任何时间提示；格式可复用 `DayBarFormat`。
- 分组本身来自 agent 的 `tasks.grouped`（Core 已改），客户端不用改分组逻辑。

#### 3. `macos/Sources/App/AllTasksView.swift`

- `deadlineText`（397–400 行）当前 `guard task.hasDeadline, let due = task.deadline else { return "无期限" }`。改为：
  - `hasDeadline == true` 且有 `due` → `TaskTime.deadline(due)`；
  - `hasDeadline == false` → 显示 `start`（如「起始 M月d日 HH:mm」）或「仅起始」，不再显示「无期限」。
- `metaRow`（367–395 行）与排序注释（8–9 行）检查是否还假设「无期限」；排序由 agent 的 `tasks.sorted` 决定，客户端只改文案。
- 逾期图标 `task.isOverdue`（382 行）在 `Models.swift` 已按 `hasDeadline` 判定，无需改。

#### 4. `macos/Sources/App/QuickAddView.swift`

- 解析结果摘要（77–91 行）：`p.hasDeadline` 为 false 时当前显示「无期限」（83 行），改为「仅起始」或显示解析出的 `startAt`。
- `save()`（172–189 行）：`hasDeadline: p.hasDeadline`，`dueAt: p.hasDeadline ? (p.dueAt ?? p.startAt) : nil`，`softDue: nil`。确认 `startAt` 在仅起始时用 `p.startAt`（Core `QuickParse` 无日期时已给今天 09:00）。
- 若 `QuickParseDTO` 的 `summary` 已由 Core 返回「仅起始」，优先直接用 `summary`，避免 Swift 再拼一套文案。

#### 5. 其余 Swift 适配

- `macos/Sources/App/CalendarView.swift`：`metaText`（527–538 行）对仅起始任务显示 `start`（目前已是 `开始 …`）；确认跨天/单日判定走 agent 的 `tasks.calendar`（Core 已改单日）。悬停文案（376、460–461 行）与 Windows 0.2.0 对齐为「标题 + 时间 + 状态」。
- `macos/Sources/App/GanttView.swift`：301 行 `.help("\(b.title)（无截止时间）")` 建议改为「仅起始」或与日历一致的悬停文案；`isPoint` 位置由 Core 决定（`StartAt`）。
- `macos/Sources/Shared/Models.swift`：`TaskDTO.softDue` 保留（协议兼容），可保留 `soft` 计算属性但标注 deprecated；`isOverdue`（42 行）已按 `hasDeadline` 判定，保持。
- `macos/Sources/App/WorkbenchView.swift`：导航「回顾与总结」改名「概览」、默认视图改 `.review`（见 6.4）。
- `macos/Sources/Widget/DayBarWidget.swift`（224 行）与 `WidgetShared.swift`（37 行）：`hasDeadline` 判定已兼容；小组件分组来自 agent 快照，无需改逻辑；检查文案是否出现「无期限」。
- 全局搜索确认：`Get-ChildItem macos -Recurse -Filter *.swift | Select-String -Pattern 'softDue|\.soft\b|无期限|最近完成即可'`，逐条清理。

#### 6. 提醒逻辑（`NotificationPresenter.swift` / `AppMain.swift` / `SettingsView.swift`）

- **判定已在 Core / agent 侧，Swift 只做展示**：`TaskReminder.FindAllDue` 由 `src/DayBar.Agent/Program.cs` 的 `ReminderLoop`（约 210–255 行）轮询，命中后写 `RemindedStage` / `RemindedAt` 并广播 `reminder` 事件；`macos/Sources/Shared/DayBarClient.swift`（432–440 行）收到后转成 `ReminderEvent`，`NotificationPresenter.postReminder` 弹原生通知。仅起始任务的每日档位是 `TaskReminder.StageDailyBase = 100` 起（`stage = 100 + (today - firstDay).TotalDays`），单调递增，错过整天不补发（`GraceFor` 对 `stage >= 100` 给 15 小时），已完成不提醒。
- **`NotificationPresenter.swift`（52–59 行）**：`if event.stage >= 4 { .timeSensitive }`。仅起始每日档位 `stage >= 100` 也会命中，语义上每日 09:00 值得打断，**保留现状**，但把注释从「到期（stage >= 4）以后」补一句「每日提醒档位从 100 起，同样按最后期限处理」；`identifier` 已带 `stage`，每天档位不同，不会互相覆盖；`threadIdentifier = "task-\(key)"` 保证同一任务多天提醒归到一条线程，保持。
- **`SettingsView.swift` 提醒卡**：检查文案是否只提「到期提醒」，补成「到期提醒 + 仅起始任务每日 09:00 提醒」，与 0.2.0 行为一致；`postTest()` 不需要改。
- **不建议在 Swift 侧重写 Stage 计算**：Core 已实现且 Windows 端已验证，Swift 再算一遍容易出现「宽限 15 小时 / StageDailyBase=100 / 每日 09:00 边界」不一致。若未来要在无 agent 场景下本地判定，必须对齐 `GraceFor` 与 `StageDailyBase` 并补单测，当前不做。

### 6.4 概览页（✅ 已完成，2026-12-29）

> 以下为 macOS 概览页与 Windows 0.2.0 对齐的设计，**已于 2026-12-29 实施完毕**（提交 `7e81d61`，随 PR #35 合并）。下面记录的是最终落地形态，不是待办。

1. **导航改名与默认视图**（`WorkbenchView.swift`）：
   - `NavSection.review` 标题「回顾与总结」→「概览」（`WorkbenchView.swift` 第 30 行），图标改为 `square.grid.2x2`（第 41 行）。
   - `@State private var section: NavSection = .review`（第 10 行），使启动默认进入概览。
   - `content` 的 `.review` 分支（第 174 行）传入 `selectedDate` 绑定，供热力图点击跳转日历。
2. **全年任务日历热力图**（`OverviewView.swift` 顶部）：
   - 数据来源：优先在 Core 新增 IPC 命令（如 `tasks.overview`）返回 `OverviewStats.Result`（Done / Overdue / Pending / YearHeat）；协议只增不改，不动 `tasks.stats`。
   - Swift 侧新增 `OverviewDTO`，`DayBarClient` 加对应调用。
   - 展示：当前自然年，按任务覆盖日计数（含已完成），仅起始任务只计 `StartAt` 当天；accent 蓝色深浅映射；悬停显示「日期 + 任务数」；点击把 `selectedDate` 设为当天并切到 `.calendar`。
   - 布局可用 12 个月 × 每月小格，或 53 周 × 7 行；与 Windows 对齐即可。
3. **完成柱状图**（`OverviewView.swift` 第 452 行 `WeeklyBarChart`）：
   - 近 7 天：横轴用星期；近 30 天：横轴用具体日期，间隔随宽度自适应（按可用宽度抽稀标签）。
   - 柱条统一颜色，今天不做特殊着色（去掉当前「今天 accent、其余 accent 0.35」）。
4. **时间分布与项目统计并排**：宽屏用 `HStack` 并排，窄屏 `VStack`；沿用现有 `categories` / `projects` 数据。
5. **三面板任务明细**：
   - 面板：已完成 / 逾期 / 待办；宽屏三列、窄屏竖排；面板内 `ScrollView` 滚动。
   - 数据来自 `OverviewStats.Result.Done/Overdue/Pending`；待办含逾期（同一条可同时出现在逾期和待办）。
   - 每行可点击打开 `TaskEditorView`（复用 `WorkbenchView` 的 `.sheet(item: $editorTarget)` 机制）；悬停统一 `.help` 显示「标题 + 时间 + 状态」。
6. **KPI 与面板联动**：KPI 数字直接取三个列表的 `Count`（待办含逾期）；点击 KPI 滚动定位到对应面板（可用 `ScrollViewReader` + `scrollTo`）。
7. **甘特图悬停与日历一致**：统一为「标题 + 时间 + 状态」的 `.help` 文案（`GanttView.swift` 与 `CalendarView.swift`）。
8. **版本号**：见 6.5 版本与发布（`macos/build.sh` 的 `VERSION` 改 `0.2.0`）。

**改造范围**（仅对齐阶段）：

- `macos/Sources/App/WorkbenchView.swift`：导航标题、默认视图、`.review` 分支传 `selectedDate`、复用 `.sheet(item: $editorTarget)` 打开任务编辑。
- `macos/Sources/App/OverviewView.swift`：顶部热力图、`WeeklyBarChart` 坐标与配色、时间分布与项目统计并排、三面板、KPI 联动与滚动定位。
- `macos/Sources/Shared/DayBarClient.swift` 与 `macos/Sources/Shared/Models.swift`：仅在 Core 新增 `tasks.overview` 命令后，增加调用与 `OverviewDTO`；不动 `tasks.stats`。
- `macos/Sources/App/CalendarView.swift`：接收热力图点击传入的 `selectedDate` 并切到当天。

**测试方法**：

- 布局用 `macos/Tools/UiSnapshot.swift` 离屏渲染 `review`（用法见 5.4；离屏图只对布局，配色要真机看）。
- 类型检查用 `swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -typecheck macos/Sources/Shared/*.swift macos/Sources/App/*.swift`，与 CI `build-test-macos` 一致。
- 最终由 CI 兜底，并在 Mac 上真机手测热力图点击、KPI 定位、默认视图。

### 6.5 版本与发布

- **版本号**：从 `0.1.5` 提到 `0.2.0`。仓库没有独立 `macos/Info.plist` 文件，plist 由构建脚本生成：
  - `macos/build.sh` 第 30 行 `VERSION="${DAYBAR_VERSION:-0.2.0}"` 是**唯一的版本号来源**（默认值随发版改）；
  - `macos/build.sh` 220–221 行主程序 `Info.plist` 的 `CFBundleShortVersionString` / `CFBundleVersion` 与 252–253 行小组件 `Info.plist` 都取自 `${VERSION}`，改 `VERSION` 即可；
  - `macos/package-dmg.sh` 第 62 行从 `CFBundleShortVersionString` 读取版本，第 171 行产出 `dist/DayBar-$VERSION.dmg`，无需改脚本；
  - 同步 `docs/使用说明.md` macOS 章节里的安装包名（`DayBar-0.1.5.dmg` → `DayBar-0.2.0.dmg`）与版本号。
- **版本号体系已改为 `0.x`**（2026-12-29，原 `4.x` → `0.x`；映射 `3.7.0`→`0.0.7`、`4.1.5`→`0.1.5`、`4.2.0`→`0.2.0`）：
  macOS 侧**没有第二处版本号真值来源**，改 `macos/build.sh` 的 `VERSION` 一处即可全链路跟上——
  Swift 侧设置页读 `Bundle.main` 的 `CFBundleShortVersionString`（`SettingsView.swift`），不硬编码版本；
  `package-dmg.sh` 从 plist 读版本再拼 DMG 文件名，也不硬编码。
  发 `v0.x.y` 时记得把 `VERSION` 默认值改成同一个号，或出包时用 `DAYBAR_VERSION=0.x.y` 覆盖，
  否则产出的 DMG 文件名会跟 tag 对不上。
- **重新出 DMG**：产物为 `dist/DayBar-0.2.0.dmg`（CI 的 `DayBar-macos-dmg` artifact）。
  ⚠️ **发布包必须由 SDK < 26 的工具链产出**（见 4.2 的「发布版必须一套包适配所有受支持的 macOS」）：
  在装了新 Xcode 的机器上直接跑 `bash macos/build.sh && bash macos/package-dmg.sh`，
  `package-dmg.sh` 会因为「装到 macOS 14/15/16 会闪退」而**拒绝出包**——
  这不是脚本坏了，是它在拦下一个装不上的包。要发布就取 CI 的 artifact；
  `macos/clean.sh` 可清理旧包。
- **发布验证清单**：
  - 构建：`dotnet restore/build/test` 与 `bash macos/build.sh artifacts/macos` 全过，`codesign --verify` 通过。
  - CI：`build-test-macos` 的 `swiftc -typecheck` 与 `.app` 打包通过（Windows 端已本地验证，`build-test-publish` 也应通过）。
  - 实际弹提醒：新建「仅起始时间」任务，当天 09:00 后创建则次日 09:00 弹「每日提醒」，完成后再不弹；「设定结束时间」任务的提前/到期/逾期提醒正常。
  - 编辑器两种模式：`设定结束时间` 可设起始 + 结束并校验 `due >= start`；`仅起始时间` 只设起始、保存后 `dueAt`/`softDue` 均为空、无软期限行与开关。
  - 概览页（若做对齐阶段）：默认进「概览」，热力图/柱状图/三面板/KPI 定位正常。

### 6.6 与 Core 的边界

- **业务规则只在 Core 一份**：任务时间规则（仅起始 / 设定结束时间）、提醒档位（`TaskReminder.StageDailyBase = 100`、每日 09:00、错过不补、已完成不提醒）、待安排分组（`TaskQuery`）、日历单日（`CalendarQuery`）、甘特起点（`GanttQuery`）、`QuickParse` 缺省仅起始、`OverviewStats` 统计，全部在 `src/DayBar.Core/`，经 `daybar-agent` 的 IPC 暴露给 Swift。
- **Swift 优先复用、不重复实现**：分组、排序、提醒判定、日历/甘特坐标、解析结果都直接消费 agent 返回值；Swift 只做展示与表单读写。需要新数据时优先在 Core 加方法、在 Agent 加只增命令，而不是在 Swift 重写一遍规则（两端不一致风险高）。
- **IPC 契约**：0.2.0 的 Core 规则已在 `docs/IPC契约.md` 同步（`quickParse` 无日期返回仅起始、`待安排` 按 `startAt` 排序且不再按 `softDue` 分组、日历仅起始只占起始日、甘特 `isPoint` 取 `startAt`、`TaskDTO.softDue` 保留弃用、`tasks.stats` 语义未变）。若概览对齐新增 `tasks.overview`，必须同步更新 `docs/IPC契约.md`，且**只增不改**（新增命令/DTO，不改 `tasks.stats` 等既有命令语义，保证向后兼容）。
- **字段兼容**：`softDue` 保留在 DTO / 数据库 / 同步 JSON 中，仅停止读写；不要删字段。

### 6.7 提交与合并记录

- **已实施完毕**（2026-12-29，PR #35，合并于 `f5715b7`），实际拆成两个提交：
  - `80a8d17 feat(macos): 同步 0.2.0 仅起始时间规则与编辑器`——必做项（6.3）；
  - `7e81d61 feat(macos): 概览页对齐 Windows 0.2.0`——概览页对齐（6.4）单独一个提交，便于必要时整块回退。
- 分支按 AGENTS.md：`feat/macos-420-align`，一次只开一个分支。
- **PR 依赖**：已满足——Windows 端 Core 改动（`TaskReminder`、`TaskQuery`、`CalendarQuery`、`GanttQuery`、`QuickParse`、`OverviewStats`）先合入 `main`，macOS PR 后合，避免只合 Swift 而 Core 旧版。
- PR 描述写明：macOS 端改动靠 CI `build-test-macos` 兜底、Windows 端已本地验证；必做项与可选项分开列出。

### 6.8 验证步骤（照 AGENTS.md 的 macOS 命令）

在 Mac 仓库根目录执行：

```bash
dotnet restore src/DayBar.Agent/DayBar.Agent.csproj
dotnet build src/DayBar.Core/DayBar.Core.csproj -c Release -warnaserror
dotnet build src/DayBar.Agent/DayBar.Agent.csproj -c Release -warnaserror
dotnet test tests/DayBar.Tests/DayBar.Tests.csproj -c Release
bash macos/build.sh artifacts/macos
```

补充 Swift 类型检查（与 CI `build-test-macos` 一致）：

```bash
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -typecheck \
  macos/Sources/Shared/*.swift macos/Sources/App/*.swift
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 -typecheck \
  macos/Sources/Shared/*.swift macos/Sources/Widget/*.swift
```

验收点：

- `dotnet test` 全绿（含 Core 0.2.0 新增的 `OverviewStatsTests`、`ViewModelAndReminderTests` 等）。
- `bash macos/build.sh artifacts/macos` 成功产出 `.app` / `.dmg`，`codesign --verify` 通过。
- 实机手测：
  1. 新建「仅起始时间」任务，保存后 `dueAt` 为空、`softDue` 为空；次日 09:00 收到「每日提醒」，完成后再不提醒；当天 09:00 之后创建的任务，次日 09:00 才开始提醒。
  2. 新建「设定结束时间」任务，结束早于起始被拦截；提前 1 天 / 1 小时 / 15 分钟 / 到期 / 逾期每小时提醒正常。
  3. 仅起始任务出现在「待安排」、日历只占起始日、甘特只画起点。
  4. 菜单栏 / 全部任务 / 快速录入不再出现「无期限」「软期限」。
  5. （对齐阶段）概览页热力图、柱状图、三面板、KPI 点击、默认视图正常。

### 6.9 风险与注意

- **`SoftDue` 协议字段保留**：Core 与同步协议仍保留 `softDue` 字段以兼容旧数据与老客户端；新保存任务写 `null`，但不要从 DTO / 数据库 / 同步 JSON 中删除该字段，否则老版本或跨端同步会丢字段。
- **`TaskStats` 旧口径 vs 新 `OverviewStats`**：`tasks.stats`（`TaskStatsDTO`）语义未变，菜单栏计数与「已完成」页仍用它；`OverviewStats` 已通过**新增**的 `tasks.overview` 命令（`OverviewDTO`）暴露给两端概览页。整个过程**只增不改**，没有动 `tasks.stats` 的既有字段含义，老客户端不认新命令也不受影响。
- **macOS 概览页已改**：`ReviewView.swift` 已改名 `OverviewView.swift` 并重写（热力图 / 三面板 / KPI 定位 / 默认视图），`tasks.stats` 的语义一个字没动。
- **Core 变更先于 macOS UI 生效**：`daybar-agent` 重新编译后会立刻按新规则分组 / 提醒 / 计算日历与甘特，而旧 Swift UI 仍可能展示软期限或「无期限」。因此**必须按必做项把 UI 一起改掉**再发 macOS 包；只更新 agent 不发新 App 会造成界面与行为不一致。
- **旧数据兼容**：已有 `hasDeadline=false` 且带 `softDue` 的旧任务，Core 已忽略 `softDue`；UI 不应再读取或展示它。`hasDeadline=false` 但 `StartAt` 为空的老数据，`TaskItem.RangeText` 会显示「无期限」，属于兼容兜底。
- **提醒档位**：仅起始任务使用 `TaskReminder.StageDailyBase = 100` 起的独立档位，每天 09:00 一次，错过整天不补发（宽限 15 小时）；不要把它和截止提醒档位混算。
- **构建与平台**：Windows 上无法编译 Swift，macOS 改动必须靠 Mac 本地或 CI 的 `build-test-macos` 验证；改 Core / Agent 时两端都要跑 `dotnet test`。
- **版本号与锁文件**：升级版本只改 `macos/build.sh` 的 `VERSION` 与文档中的安装包名；不要顺手改 `packages.lock.json`。

### 6.10 Windows 端第二轮 UI 优化对齐（0.2.1）

> 对应 Windows 端的 PR #41 / #42 / #43（2026-12-30 ~ 12-31）。
> **已于 2027-01-02 在 Mac 上实施完毕**（分支 `feat/macos-color-scheme-align`）。

**核心变化：「字体颜色」→「配色方案」，语义从「改所有正文字色」改成「只驱动强调色」。**

| Windows 端改动 | macOS 端处理 |
|---|---|
| 新增 `Scheme` / `OnScheme` / `Title` 三个颜色 | `Palette.scheme` / `Palette.onScheme` / `Palette.title`；`Palette.text` 改为固定跟随明暗主题 |
| 色板扩到 12 色、按色相排列 | PR #41 已同步（`Palette.textChoices` + `textChoicesDisplayOrder`），本次只沿用 |
| 色板名称（朱红→红、暖橙→橙 等） | **已统一**：macOS 端也改成「蓝 / 红 / 橙 / 绿 / 紫」，与 Windows 端 `Palette.TextChoiceNames` 同名。色值与存储索引两端一致，已保存的配置不会换色 |
| 选中态（chip / 分段按钮 / 开关 / 柱状图 / 热力图 / 今天标记）改用方案色 | 26 处 `Palette.accent` → `Palette.scheme`；语义状态色（同步中）保持固定色 |
| 页面标题用标题色 | 6 处页面 / 板块标题 → `Palette.title` |
| 概览「全年任务日历」→「任务分布」+ 年份切换器 | 同名改法。年份切换需要 `tasks.overview` 支持按年 → Core `OverviewStats` 加 `year` 参数（**只增不改**），老客户端不传参数仍是当前年。**面板名后续按用户要求改成「任务热力图」**（见 6.11） |
| 日历页移除顶部「共 N 项待办 · 逾期 N 项」 | 已移除 |
| 全部任务「全部分类」去掉前导圆点 | 已改：分类色圆点保留在具体分类上；「全部分类」没有对应颜色，不带圆点 |
| 设置项标签统一 12pt Medium | 5 处行标签 + Toggle 标签已改 |
| 滑块自绘细轨小圆钮 | **不做**：保留 macOS 原生 `Slider`（系统控件更符合平台习惯） |
| 甘特「今天」改胶囊 + 靶心图标 | 已改（`target` 图标 + 方案色胶囊 + 对比字色） |

**明确不适用的部分**（macOS 端没有对应形态）：

- **常驻条那套改动**：圆角 8、八方向缩放、锁按钮悬停才显示、+ 按钮更小、跟随壁纸更新、托盘沉底 —— macOS 桌面形态是 WidgetKit 小组件，没有可拖拽的悬浮条。
- **侧栏分类标题用分类色系** —— macOS 菜单栏列表没有分类标题分组。
- **PR #42 / #43 的悬浮日历浮层** —— macOS 用的是系统 `DatePicker(.compact)`，没有这个浮层。

**两端仍存在的差异**（留给后续统一，本次未擅自改 Windows 端）：

1. Windows 端色板选中描边仍用固定主题蓝 `Palette.Accent`，macOS 端用的是方案色 `Palette.scheme`（选了哪个方案，描边就跟着变）。

**已消除的差异**（2027-01-02 追加，macOS 端主动向 Windows 端看齐）：

- **色板名称**：macOS 端原先叫「藏蓝 / 朱红 / 暖橙 / 松绿 / 黛紫」，现统一为「蓝 / 红 / 橙 / 绿 / 紫」，
  与 Windows 端 `Palette.TextChoiceNames` 同名。**色值与存储索引都没动**，已保存的配置不会换色。
- **项目筛选项的 `folder` 图标**：已去掉，chip 里只留文字（与 Windows 端 `Kit.Chip` 一致）。
  任务行里的项目标签仍带 `folder` 图标——那是列表内容，不是筛选控件。

**Windows 端待修（本次未动 Windows 文件）**：`Palette.TextChoiceNames` 按**显示顺序**排列，
但唯一使用点 `SettingsView.cs` 的 `help: Palette.TextChoiceNames[index]` 传的是**存储索引**，
导致设置页色板悬停提示 12 个里错 10 个。色块颜色本身是对的（走 `TextChoiceColor(index)`）。
修法：把名称数组改回存储顺序，或加一个按存储索引取名的方法。

**兼容性提醒**：配色方案的语义变了。老用户升级后，原来选的「字体颜色」不再染正文——
正文恢复跟随主题，只有强调色跟着变（与 Windows 端行为一致）。
色板按索引存储、索引没动，所以不会换色，只是同一个色从「染字」变成「染强调」。

### 6.11 第三轮界面完善（用户 2027-01-02 提的 7 项）

> 全部改动在**本地分支** `chore/macos-color-names` 上，**未推送、未开 PR**：
> 按用户要求「改完先给本机手动验证步骤，验证通过并明确要求后再提交 PR」。

| # | 需求 | 处理 |
|---|---|---|
| 1 | 概览：年份数字不要千分位；周日为每周首日；面板名「任务分布」→「任务热力图」；副标题到「概览」与到面板上边缘等距 | 年份改 `Text(verbatim:)`（`Text("\(year) 年")` 走 `LocalizedStringKey`，整数被按 locale 加千分位）；热力图 `offset` 由 `(weekday + 5) % 7` 改 `weekday - 1`、左侧星期标签「一/三/五」→「日/二/四」；面板改名；`header` 的 `VStack` spacing `2 → 14`（= 外层 spacing，等距） |
| 2 | 日历：选中日在四个角时红框被圆角切掉一个角、贴边那条线变细 | 选中框内缩 2pt + 四角格子取同心圆角 `10 − 2 = 8`（`UnevenRoundedRectangle`），圆心与月格圆角重合 |
| 3 | 全部任务：(1) 具体项目要前置图标；(2) 勾选圆圈到左边界与到标题等距；(3)「显示已完成」移到最右、计数放到项目筛选排最右端 | (1) 非「全部项目」的 chip 前加 `folder` 图标（覆盖 6.10「去掉 folder 图标」那条）；(2) 展开按钮从「圆圈与标题之间」挪到**标题后面**（原来无子任务时还要 18pt 透明占位，圆圈到标题永远多 18pt），行左内边距与圆圈→标题间距统一成一个常量 `checkGap`；(3) 已改 |
| 4 | 已完成列表太挤，参考 Windows 端 `DonePage` 重排 | 弃用系统 `List`，改成与「全部任务」同一套自绘扁平行 + 1px 分隔线：勾选框 → 标题（带删除线）→ 分类圆点 → 优先级 → 完成时间（右对齐，`DayBarFormat.stamp`），整行可点开编辑器、有 hover 底色 |
| 5 | 设置页文案与悬停改造（4 小项） | 见下 |
| 6 | 侧栏收起/展开动画卡顿、展开时右上角闪现多余按钮 | **未改代码**，见下 |
| 7 | 窗口标题「DayBar 桌面日历」→「DayBar」 | `AppMain.swift` 的 `WorkbenchWindow.title` 与 `build.sh` 的 `CFBundleDisplayName` 一起改；`existing()` / `keepSingle()` 加 `sheetParent == nil` 过滤（标题变短后 sheet 窗口也可能带同名标题，不排除会把正在用的 sheet 关掉） |

**第 5 项（设置页）明细**：

- (1) 顶部文案「所有修改自动保存。」→「所有修改将自动保存。」
- (2) 「外观」下面的灰色说明文字删掉，内容并进标题旁的悬停提示，改为用户给的新文案。
- (3) 卡片名「提醒与日历共享」→「提醒与共享」，灰色说明文字删掉；「到期提醒」一行改成
  **标题 → 悬停小 i → 间隔 → 开关**（小 i 紧跟标题、离开关一段距离，避免悬停时误触开关）；
  四个按钮旁的小 i 图标全部删掉，悬停说明改挂在**按钮本身**（`FlatButton` 新增 `help:` 参数）；
  **修复「打开数据目录」点击无效**。
- (4) 「云同步」下面的说明文字删掉，悬停提示改为用户给的新文案。

**「打开数据目录」为什么之前点了没反应**：`DayBarClient.openDataDir()` 只向 agent 要了一下
`dataDir`（agent 侧 `Commands.cs` 只 `Ok(AgentPaths.DataDir)` 返回路径字符串），
拿到的路径被直接丢掉，**没有任何打开动作**。现在改名 `dataDirPath()`（只返回路径，
本文件被主程序与小组件两边编译，打开访达是 AppKit 的事，放设置页里做），
设置页拿到后用 `NSWorkspace.activateFileViewerSelecting` 打开；拿不到路径或目录不存在时
在按钮下方给一行红字，不再静默失败。路径仍然问 agent 而不是写死
`~/Library/Application Support/DayBar`：`--data-dir` 可以把数据目录指到别处。

**第 6 项（侧栏动画）为什么没改**：

用探针实测（`NSSplitView` 分隔线位置每 4–8ms 采样 + 工具栏视图树逐帧比对，
窗口宽 980 / 1040 / 1100 / 1180 都跑过）：

- 侧栏宽度动画**本身是连续的**：收起/展开各 28–30 次宽度变化、最大帧间隔 9–33ms，
  没有跳变；我们这侧的布局分支（`OverviewView` 的 820 / 900 断点）在所有测过的宽度下
  都没有在动画中途翻结构（内容区视图数全程不变）。
- 动画期间 AppKit 确实会**销毁并重建一个工具栏条目视图**（收起移除 1 个、展开新增 1 个），
  系统侧栏开关按钮的位置也随侧栏宽度从 x≈132 挪到 x≈96。这是 AppKit 自己在重排统一工具栏，
  属于系统行为。
- 试过且**无效**的写法（都不是我们能改的）：`.toolbar(removing: .sidebarToggle)`、
  `.toolbar(.hidden, for: .windowToolbar)`（挂 detail 或挂 `NavigationSplitView` 上都不生效，
  工具栏条目数与 `isVisible` 都不变）、`toolbarStyle = .automatic / .expanded`。
  `window.toolbar = nil` / `isVisible = false` 能让条目抖动归零，但那等于**去掉整个窗口工具栏**，
  标题栏与侧栏开关按钮一并消失——代价比问题大，不做。
- **后半条（收起时保留只显示图标的窄侧栏）按用户给的条件跳过**：当前是原生
  `NavigationSplitView`，收起时侧栏整体消失；要保留窄图标栏必须改成自绘 HStack 布局，
  属于「非原生重绘」，用户已声明这种情况下跳过、保持现状。




### 6.12 第四轮界面完善（用户 2027-01-02 提的 7 项 + 当轮修订）

第三轮之后用户又提了 7 项细节，第一遍实现后用户复核又给了 7 条修订（方向修正、否决遮罩方案、统一边距与大标题）。下表是**最终生效的状态**，被否决的旧做法见各小节。

| # | 用户要求 | 处理 |
|---|---|---|
| 1 | 概览热力图首日保持周日；左侧星期只标一/三/五，且**与对应格子中心对齐**；概览大标题按第 7 项统一去掉 | `YearHeatmap` 星期标签行号 `0/2/4`（日/二/四）→ `1/3/5`（一/三/五）；标签 y 直接取对应行格子中心 `gridTop + row*(cell+cellGap) + cell/2`（`.leading` 锚点的 y 是文本垂直中心，不能再减半个字高）。**像素实测**：标签中心 246.5 / 298.5 / 350.0 对行中心 247 / 298 / 350，误差 ≤1px@2x |
| 2 | 日历与甘特图的「今天」按钮样式统一（以日历为准），增强按下效果 | 新增 `TodayButtonStyle`（`DayBarStyle.swift`）：日历原样式（方案色字 + 同色 10% 淡底胶囊、无图标）；按下时底色变实心、字色翻成 `onScheme`、整体缩到 94%，80ms 弹回。两处都改用它 |
| 3 | 全部任务勾选框与已完成视图勾选框水平位置一致 | 用户明确「**已完成的 16pt 不动，把全部任务右移**」。新增 `RowMetrics`（`checkGap = 16` / `checkboxSize = 13`），`AllTasksRow` 与 `DoneRow` 共用。**实测**：两页勾选圈左边缘落在同一根竖线（17–18pt，差值为字形弧度边缘，视觉一致） |
| 4 | 已完成列表行增加项目信息（浅色文字） | `DoneRow` 在标题后加 `folder` 图标 + 项目名，`Palette.text3`；无项目的行不占位 |
| 5 | 设置三板块说明展开在标题下方、删悬停图标；到期提醒文案；**逾期机制按新提示修改** | 见下面两小节 |
| 6 | 六个视图顶栏：**默认隐藏顶栏背景、「DayBar」始终显示**，光标进入才给背景着色，隐藏/着色都是渐变；甘特图去掉最外圈圆角矩形、调整绘图区背景 | 重写 `WorkbenchChrome.swift`（`TitlebarTintView` alpha 0↔1 动画，标题恒 visible）；甘特图外层 `.background(Palette.card, in: RoundedRectangle)` + 描边删掉改铺 `Palette.bg`，绘图区 `.background` 从 `Palette.bg` 改成 `Palette.card`。见「顶栏」小节 |
| 7 | 侧栏展开时右上角闪现的多余按钮（用户录屏）；**遮罩不算正经办法** | 根因 = SwiftUI 根视图 `minWidth` 与侧栏宽度相加超窗宽，工具栏条目被清空后 AppKit 补溢出指示器。去掉根视图 `minWidth`，改窗口 `contentMinSize = 980×640`，见「溢出按钮」小节 |

**第 5 项（设置页）明细**：

- `SettingsCard` 的 `info` 不再渲染成标题旁的小 i 图标，改为**直接展开在标题下方**（`Palette.text3` 11pt）；
  三个板块（外观 / 提醒与共享 / 云同步）标题旁的小 i 全部消失。
  行内的细节解释（「到期提醒」的档位规则）仍保留小 i。
- 板块名保持 **「提醒与共享」**（用户曾提「任务与提醒 / 任务提醒与数据共享」，后确认是笔误，实际就是「提醒与共享」）；
  标题下展开的说明只留一句「**任务提醒与数据共享。**」，详细规则由板块内设置项承载。
- 「到期提醒」悬停文案按用户给定原文替换。

**第 5 项（逾期提醒机制，跨端共享 Core）**：

`TaskReminder` 的逾期规则从「到期后每小时一次、共 5 次」改为
**「逾期后每天 06:00–21:00 每 3 小时一次（06/09/12/15/18/21 点），一直提醒到任务完成」**。

- 旧常量 `StageOverdueFirst` / `StageOverdueLast` / `OverdueRepeats` 删掉，
  新增 `StageOverdueBase = 1000` + `OverdueFirstHour` / `OverdueStepHours` / `OverdueSlotsPerDay` / `OverdueLastHour` / `OverdueInterval`。
- 档位 = `1000 + 距到期日天数 × 6 + 当天第几个槽位`，单调递增（必须大于 `StageDailyBase = 100` 才不撞号）。
- 逾期档位是**持续**的，不能像前四档那样一次枚举完，改由 `TryLatestOverdueSlot` 只算
  「不晚于 now、且**严格晚于**到期时刻」的最后一个槽位（最多回看 2 天）。
- 补发窗口 = 一个提醒间隔（3 小时）：保证同一时刻最多补一条，21:00 那条不会拖到次日 06:00 跟新的一条挤在一起。
- 文案：逾期 24 小时内给「已逾期 N 小时」，超过给「已逾期 N 天」。
- `tests/DayBar.Tests/ViewModelAndReminderTests.cs` 同步重写逾期相关用例（`dotnet test` 111/111）。

**第 6 项（顶栏）实测数据**：

改之前六个视图的顶栏底色**有三种**：概览 / 日历 `(248,249,251)`、甘特图 / 已完成 / 设置 `(253,254,254)`、
全部任务 `(255,255,255)`。原因是 AppKit 的滚动口袋会把内容区顶部的颜色镜像到标题栏——
内容区顶部是卡片白的视图顶栏就白一条。最终六个视图**全部是 `(248,249,251)`**，与内容区同色。

第一遍实现成了「默认隐藏标题文字，光标进入才显示」并给顶栏铺卡片色，方向与用户要的相反（用户要的是
**标题始终显示、顶栏背景默认不显示、光标进入才给背景着色渐变**），已重写为：

`WorkbenchChrome` 做三件事，都按**视图类名**找目标（动画期 AppKit 会重建标题栏条目视图，
一次性设置会在重建后失效）：

1. `titlebarAppearsTransparent = true` + `backgroundColor = NSColor(Palette.bg)`，`titleVisibility = .visible`，
   并在 `sweep()` 里把 `NSToolbarTitleView.alphaValue` 始终断言为 1：默认「DayBar」常显、顶栏无额外底色；
2. 顶栏上盖一个 `HoverSensorView`（`hitTest` 返回 nil，不拦点击）：光标进入/离开时用
   `NSAnimationContext`（0.15s easeOut）把 `TitlebarTintView`（绘制 `Palette.card`）的 alpha 在 0↔1 间渐变；窗口失焦时收回；
3. 断言窗口 `contentMinSize = 980×640`（第 7 项根因修复）。

**端到端实测（真实 bundle 窗口）**：六视图顶栏底色全为 `(248,249,251)` 与内容区同色；标题 alpha 恒 1.0；
着色 alpha 默认 0.0 → 进入 1.0 → 离开 0.0；像素级确认着色层真的画出（底色 `246→255→246`）。

**踩过的四个坑（都是探针实测才发现的）**：

- **`updateTrackingAreas()` 不会自动触发**：感应层加进视图树后 `trackingAreas` 一直是 0，
  等于没接线（表现：光标进顶栏没着色）。必须显式 `installTrackingArea()` 一次。
- **默认模式的 `Timer` 在侧栏动画期间几乎不触发**：动画时 run loop 进 event-tracking 模式，
  定时器必须 `RunLoop.main.add(timer, forMode: .common)`。
- **SwiftUI 会在窗口建好后重置窗口属性**（实测约 2.5s 后 `titlebarAppearsTransparent` 又变回 `false`）：
  只在 `apply` 里设一次不够。所以 `sweep()` 每轮都重新断言窗口属性，另加一个 0.2s 的常驻 keeper 兜底。
- **窗口不能靠标题 / identifier 找**：实测 SwiftUI 给的 identifier 是 `main-AppWindow-1`（不等于 `"main"`），
  标题又取决于 Info.plist 与 `onAppear` 时机。改用 `WindowAccessor`（`NSViewRepresentable` + `viewDidMoveToWindow`）让视图自报窗口。

**第 7 项（溢出按钮）根因与修复**：

用户录屏逐帧分析（120fps，352 帧）：右上角那个圆形 `»` 按钮在**帧 283..302（约 167ms）**可见，
从窗口右缘滑入再消失。探针确认它是 `NSToolbarClippedItemsIndicator`（父链
`NSView ← ContentHolderView ← NSGlassEffectView ← NSToolbarPlatterView`），
`NSToolbarClippedItemsIndicatorViewer` 在展开动画 t=160ms 出现、t=318ms 移除。

- **先做过但被用户否决的方案**：轮询藏按钮 + 右上角纯色遮罩 `TitlebarMaskView`。
  遮罩确实盖住了，但用户明确「遮罩不算正经办法，且它的存在打断侧栏展开动画」，已整套删除。
- **根因实测**：溢出出现时 `toolbar.visibleItems = 0`、三个 item 的 `isVisible` 全是 false
  ——SwiftUI 在侧栏动画期间把工具栏整体清空，AppKit 补一个 `NSToolbarClippedItemsIndicator`。
- **触发阈值实测**：窗口宽 ≥ 1156 不触发；1156 = 980（`AppMain` 根视图 `.frame(minWidth: 980)`）
  + 176（侧栏宽）。即 SwiftUI 把根视图 `minWidth` 压给了详情列，窄窗口展开侧栏时约束冲突 → 工具栏条目清空。
- **修复**：`AppMain` 根视图去掉 `.frame(minWidth: 980)`（只保留 `.frame(minHeight: 640)`），
  改由 `WorkbenchChrome` 设置并持续断言窗口 `contentMinSize = 980×640`。
  **实测**（GrowProbe 对照三个变体）：980 / 1020 / 1060 / 1100 / 1156 / 1180 / 1240 / 1400
  八个宽度下溢出按钮全部消失。
- 附带发现：窗口在 980 宽展开侧栏时会被 AppKit 撑宽到 1156（显示侧栏时保持详情列宽度的标准行为），
  不是本次引入的问题。

**后续修订（同一轮复核）——边距统一与大标题统一**：

- **六个视图边距**：新增 `PageMetrics.inset = 16`（`DayBarStyle.swift`），六视图左右上边距全部走它
  （统一前各页 16/20/10/9/12/8 各不相同）；任务行右内边距也以它为基准。
- **大标题只留设置**：用户问「概览/已完成/设置有大标题、其他三个没有」怎么统一；确认不存在能覆盖六视图的
  统一标题体系，按用户建议**只保留设置的大标题（22pt bold），删掉概览和已完成的大标题**。
  - 概览 header 只留一行「今天 · M月d日 · 今日已完成 N 项」（11pt `Palette.text3`）；
  - 已完成 header 改成工具行「最近完成的在前 + 共 N 项」，与全部任务工具行同高同边距，避免顶部悬空尴尬。

**第三轮复核（2027-01-02 晚）——顶栏只覆盖右侧 + 磨砂随悬停/滚动渐变 + 列表右侧留白**：

用户复核后提出 3 点：

1. **顶栏显示不贯穿侧栏**，只保留右侧主界面顶部（参考本地安装版）；标题「DayBar」始终显示；
2. **概览 / 日历 / 设置页面上滚时内容与顶栏重叠**：顶栏显示时要带**半透明磨砂**质感，
   且显示交互改为：光标移入渐变显示、移出渐变消失；页面上滚时渐变显示、滚回顶部渐变消失；
3. **全部任务 / 已完成列表右端不顶边**（文字与网格线），至少给滚动条留足空间。

实现（重写 `WorkbenchChrome.swift` + `DayBarStyle.swift` 加 `PageMetrics.listInset`）：

- **顶栏层 `TitlebarBarView`**：`NSVisualEffectView(material: .headerView, blendingMode: .withinWindow)`
  + 一层 `Palette.card` 30% 叠色 + 底部 1px `Palette.line`。水平范围从**侧栏右缘到窗口右缘**
  （侧栏收起时从 0 铺满）；纵向高度取 `NSTitlebarContainerView` 的 frame（拿不到才退回 52pt）。
  默认 alpha 0，`NSAnimationContext` 0.18s easeOut 在 0↔1 间渐变。
- **侧栏边界跟随**：识别侧栏 split item（只认 `NSGlassEffectView`，不认普通 `NSVisualEffectView`，
  后者详情列里也可能出现）；监听 `NSSplitView.didResizeSubviewsNotification` + 0.6s 的 60fps 跟随定时器。
- **显示条件**：`hovering || contentScrolled`。`HoverSensorView` 只盖右侧顶栏；滚动监听扫描详情列里
  宽度过半且顶边顶到标题栏下方的 `NSScrollView`，监听 `contentView.boundsDidChangeNotification`，
  `clip.bounds.origin.y + contentInsets.top > 2` 视为离顶。
- **列表两侧留白**：`PageMetrics.listInset = 30`（页面边距 16 + 滚动条留白 14），
  全部任务 / 已完成的工具行、项目筛选行、行内容、hover 底色、行分隔线、表头分隔线
  统一左右各 30（第四轮复核后左端也改成 30，与右端对称）。
  实测 980 宽两个列表分隔线 left=206pt（含侧栏 176 → 留白 30）、right=949.5pt（右缘留白 30.5pt）。

**实测（探针，真实 bundle 窗口）**：

- 渐变不是硬切：probe 读 `layer.presentation()?.opacity` 采样 0.18 → 0.37 → 0.57 → 0.77 → 0.92 → 1.00；
  滚回顶部 0.88 → 0.67 → 0.46 → 0.26 → 0.10 → 0；深色模式同样正常（bar (38,42,50) 与背景 (26,29,36) 区分）。
- 侧栏折叠：`split.setPosition(0)` 后 bar 从 (176,708,1004,52) 立即跟到 (0,708,1180,52)；
  展开回去又回到 176 起。
- 概览 / 设置滚动触发顶栏：滚动后 pres=1.00，回顶 pres=0.00；全部任务 / 已完成有工具栏隔开，
  列表本身不顶到标题栏，不触发顶栏。
- 踩坑：`sweep()` 每 0.2s 调 `refreshVisibility(animated: false)` 会瞬间掐断 0.18s 渐变动画
  （改为 sweep 不再写 alpha）；滚动监听命中一级 `NSScrollView` 后直接 return，避免每 0.2s 钻进
  列表行视图（LazyVStack）做全树遍历。

**第四轮复核（2027-01-02 深夜）——顶栏更通透 + 日历自适应顶栏 + 列表两侧对称留白 + 字号悬停清理**：

1. **顶栏叠色 45% → 30%**（`WorkbenchChrome.swift` `TitlebarTintView`），磨砂更通透。
2. **日历格子按窗口高度自适应 + 接入顶栏滚动逻辑**（`CalendarView.swift`）：
   - 外层改 `GeometryReader` + `ScrollView`，`available = geo.size.height`（GeometryReader 拿到的高度
     实测已扣掉顶栏安全区：窗口 692 高给 640、760 高给 708，**不能**再减 `safeAreaInsets.top`，
     否则多出 52pt 底部空白）；内容 `minHeight: available`，月格填满窗口高度、随窗口缩放伸缩。
   - 新增 `laneCap(forAvailableHeight:)`：按每行实际高度倒推横条泳道上限（3/2/1/0），放不下的条收进「+N」，
     矮窗口下不再被最小内容高度顶出窗口、与顶栏重叠。实测 980×640（含字号 1.5×）docH = clipH = 640，
     无滚动余量、无重叠；万一字号/窗口极端仍超出，`ScrollView` 可滚，`WorkbenchChrome` 的滚动监听
     会自动把顶栏渐变显示出来。
3. **全部任务 / 已完成列表两侧对称留白**：`PageMetrics.listTrailing` 改名 `PageMetrics.listInset = 30`，
   工具行、项目筛选行、表头分隔线、行内容、行分隔线、**行 hover 底色**统一左右各 30
   （hover 底色改到 `.padding(.horizontal, listInset)` 之内侧、与行内容同宽）。
   实测 980 宽两个列表分隔线 left=206pt（= 侧栏 176 + 30）、right=949.5pt（距右缘 30.5pt），两端对称。
4. **设置「字体大小」去掉悬停小 i 与说明**：原文明写「界面与常驻条一起放大」，macOS 无常驻条，
   该说明不适用，`sliderRow` 调用不再传 `info`。
