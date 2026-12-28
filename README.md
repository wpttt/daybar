# DayBar

<p align="center">
  <img src="src/DayBar/Assets/logo.ico" alt="DayBar 图标" width=100>
  <br>DayBar
</p>

<p align="center">
  <a href="https://github.com/wpttt/daybar/actions/workflows/ci.yml"><img src="https://github.com/wpttt/daybar/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/Avalonia-11.3-8B5CF6" alt="Avalonia 11.3">
  <img src="https://img.shields.io/badge/SQLite-3-003B57?logo=sqlite&logoColor=white" alt="SQLite 3">
  <img src="https://img.shields.io/badge/Cloudflare_Workers-F38020?logo=cloudflare&logoColor=white" alt="Cloudflare Workers">
  <img src="https://img.shields.io/badge/SwiftUI-F05138?logo=swift&logoColor=white" alt="SwiftUI">
  <a href="https://github.com/the-shop/mitnc/blob/v1.1/versions/MITNC-1.0/LICENSE"><img src="https://img.shields.io/badge/License-MITNC--1.0-red.svg" alt="License: MITNC-1.0"></a>
</p>

## DayBar 是什么？

- 桌面上的待办日历条。
- 任务按日历排开，贴在屏幕右侧随时能看，也能按日历回看、做阶段性总结。
- 数据存在本机，离线可用；要多设备同步，自己部署一个 Cloudflare Worker 就行。

<p align="center">
  <img src="docs/mockups/live/v411-calendar.png" alt="工作台" width=700>
  <br>截图为示例数据
</p>

## 功能

- **常驻条**：贴在桌面最底层，不置顶、不抢焦点，其他窗口可以盖住它。只列未完成的任务，按今日到期、本周、以后到期、待安排、逾期分组，可以直接勾选完成。底色是背后壁纸的高斯模糊。解锁后能拖动、能缩放。
- **一句话建任务**：`Ctrl+Alt+D` 唤起，输入「明天 10:00 预算评审 90分钟 工作 高」回车就建好。日期、时间、时长、分类、优先级、项目都能从这一句话里解析出来。
- **到期提醒**：有结束时间的任务在到期前 1 天、1 小时、15 分钟和到期时各提醒一次，过期后每小时再提醒一次，共 5 次；只有开始时间的任务每天 9:00 提醒一次，直到完成。提醒卡里可以直接完成，也可以延后 10 分钟。
- **工作台**：概览、日历、甘特图、全部任务、已完成、设置六个页面，默认进「概览」。全部任务可以按分类或项目筛选，两者只能选一种；概览页可以选统计时段，看全年任务日历、完成柱状图、分类与项目统计，以及已完成 / 逾期 / 待办三栏任务。
- **日历导出**：把全部任务导出成 `.ics`，导入 Outlook 或系统日历。
- **云同步（可选）**：多台电脑登录同一账号，同步任务。服务端是单文件的 Cloudflare Worker 加 D1，部署步骤见 [server/DEPLOY.md](server/DEPLOY.md)。不登录时没有任何网络请求。

## 安装

| 平台 | 安装包 | 说明 |
|---|---|---|
| Windows | `release/DayBar-4.1.5-win64-Setup.exe` | 约 25 MB，自带 .NET 运行库，支持静默安装 `-s` |
| macOS | `dist/DayBar-4.1.5.dmg` | 拖进「应用程序」，再到「编辑小组件」里把 DayBar 加到桌面 |

Windows 安装包没有签名，SmartScreen 会提示未知发布者，选「更多信息 → 仍要运行」即可。
目前没有配置更新源，升级要重新下载安装包，覆盖安装不会动数据。

## 构建

需要 .NET 10 SDK，版本固定在 `global.json`。

```powershell
dotnet run --project src/DayBar                                      # 开发运行
dotnet restore DayBar.sln --locked-mode
dotnet format DayBar.sln --verify-no-changes --no-restore
dotnet build DayBar.sln -c Release --no-restore -warnaserror
dotnet test DayBar.sln -c Release --no-build
```

打包 Windows 安装包用 Velopack：

```powershell
dotnet publish src/DayBar -c Release -o artifacts/publish/win-x64
vpk pack --packId DayBar --packVersion 4.1.5 --packDir <发布目录> --mainExe DayBar.exe --channel win-x64 --runtime win-x64
```

不要加 `-p:PublishSingleFile=true`：单文件模式下 XAML 资源加载失败，启动即崩。

macOS 端需要 .NET 10 SDK 和完整 Xcode，一条命令产出 `.app`：

```bash
./macos/build.sh
```

## 数据与隐私

- 数据库在安装目录之外：Windows 是 `%LOCALAPPDATA%\DayBarData\daybar.db`，macOS 是 `~/Library/Application Support/DayBar/daybar.db`。从 4.1.3 及更早的 Windows 版升级时，旧库会自动搬到新位置。
- 数据库和备份文件没有加密，能读到文件的人就能读到任务内容。
- 登录云同步后，任务经你自己部署的 Worker 传输，请绑定 HTTPS 域名。服务器地址和登录 token 只存在本机。
- 设置页的「备份数据」会生成一份数据库快照。恢复时先退出 DayBar，用备份文件覆盖 `daybar.db` 再打开。

## 文档

- [docs/使用说明.md](docs/使用说明.md)：日常操作与常见问题
- [docs/同步设计.md](docs/同步设计.md)：同步协议、冲突与幂等处理
- [server/DEPLOY.md](server/DEPLOY.md)：部署同步服务端
- [AGENTS.md](AGENTS.md)：双机协作的分支、PR 与验证约定

## 许可

[MITNC-1.0](LICENSE)
