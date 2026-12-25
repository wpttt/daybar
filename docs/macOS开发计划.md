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
| **P2** | **WidgetKit spike**：手工组装 `.app` + `.appex`，ad-hoc 签名，验证系统能加载与刷新小组件 | 可运行的小组件原型 | **高（先做）** | ✅ 完成：`pluginkit` 列出 `top.daybar.app.widget(4.1.0)` |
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
| 1 | ad-hoc 签名的 WidgetKit 扩展能否被系统加载、能否按 `WidgetCenter.reloadTimelines` 刷新 | ✅ **已验证**（2026-12-13/14）：加 `com.apple.security.app-sandbox` entitlement 后 `pluginkit` 正常列出 `top.daybar.app.widget(4.1.0)`；离线渲染三种尺寸均正常出图 |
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
    mac 设置页底部原本写死 `Text("DayBar 4.1.0 (macOS)")`，
    打包脚本把版本号写进 `CFBundleShortVersionString`，但这行字跟它没有任何关系——
    已经发到 4.1.2 了，设置页还写着 4.1.0，**不报错，只是信息是错的**。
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

