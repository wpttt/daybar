# DayBar

桌面上的待办日历条。任务按日历排开，贴在屏幕右侧随时能看，也能按日历回看、做阶段性总结。
数据存在本机，离线可用；要在多台电脑之间同步，自己部署一个 Cloudflare Worker 就行。

<p align="center">
  <img src="docs/mockups/live/v411-calendar.png" alt="工作台">
</p>

截图为演示数据。

[![CI](https://github.com/wpttt/daybar/actions/workflows/ci.yml/badge.svg)](https://github.com/wpttt/daybar/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Avalonia](https://img.shields.io/badge/Avalonia-11.3-8B5CF6)
![SQLite](https://img.shields.io/badge/SQLite-3-003B57?logo=sqlite&logoColor=white)
![Cloudflare Workers](https://img.shields.io/badge/Cloudflare_Workers-F38020?logo=cloudflare&logoColor=white)
![SwiftUI](https://img.shields.io/badge/SwiftUI-F05138?logo=swift&logoColor=white)
[![License: MITNC-1.1](https://img.shields.io/badge/License-MITNC--1.1-red.svg)](https://github.com/the-shop/mitnc/blob/v1.1/LICENSE)

## 功能

- **常驻条**：贴在桌面最底层，不置顶、不抢焦点，其他窗口可以盖住它。只列未完成的任务，按今日到期、本周、以后到期、待安排、逾期分组，可以直接勾选完成。底色是背后壁纸的高斯模糊。解锁后能拖动、能缩放。
- **一句话建任务**：`Ctrl+Alt+D` 唤起，输入「明天 10:00 预算评审 90分钟 工作 高」回车就建好。日期、时间、时长、分类、优先级、项目都能从这一句话里解析出来。
- **到期提醒**：有结束时间的任务在到期前 1 天、1 小时、15 分钟和到期时各提醒一次，过期后每小时再提醒一次，共 5 次。提醒卡里可以直接完成，也可以延后 10 分钟。
- **工作台**：日历、甘特图、全部任务、已完成、回顾与总结、设置六个页面。全部任务可以按分类或项目筛选，两者只能选一种；回顾页可以选统计时段，并按项目看完成情况。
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
- [docs/macOS开发计划.md](docs/macOS开发计划.md)：macOS 端的架构与取舍
- [AGENTS.md](AGENTS.md)：双机协作的分支、PR 与验证约定

## 许可

[MITNC-1.1](LICENSE)：MIT + No Capture License，SPDX 标识 `LicenseRef-MITNC-1.1`（[协议原文与官方说明](https://github.com/the-shop/mitnc/blob/v1.1/LICENSE)）。

`NC` 是 **No Capture**，不是 Creative Commons 的 NonCommercial。除「被排除方」外，使用、复制、修改、再分发、Fork、转售、拿去商用都是自由的。1.0 版直接点名 Anthropic，1.1 版改成按行为判定——谁干出那种事谁被排除，Anthropic 现有的政策正好落在排除条件里。

**谁被排除**：同时满足「训练或委托训练通用/基础大模型」与下列任一条的实体（连带其 Controlled Group：母子公司、姐妹公司、前身、受让人、合资企业、受资助代理）：

- **非对称研究限制**：对外提供的模型通过策略、分类器或能力上限，阻断或实质削弱公众的合法科研、软件、安全或 AI/ML 研究（预训练、架构、分词器、优化器、扩缩规律），而内部或特权模型不受此限制。
- **非对称 VIP 门禁**：把前沿模型或能力层级只提供给邀请制、酌情审核、政府指定或独家伙伴，对外拿不到同等能力。

连带排除：仅在该集团履职期间的人员、承包商与代理；以及为该集团托管、微调、评测、运营或商用其模型并向其供给训练/评测数据的第三方云厂商或平台（仅限该范围，不牵连其无关产品与开源团队）。

**安全港**（不触发排除）：公开开源无限制权重；窄口径安全防护（仅针对违法行为、CSAM、NCII、CBRN、恶意攻击）；制裁、出口管制或法律强制；每个模型家族一次最长 90 天的非商用预发布或红队窗口；VIP 门禁情形另含严格内部模型、180 天内的非商用同行评审检查点、单客户定制模型等；公开的定价、配额与客观排队。

**你的 AI 工具照常能用**：非排除方可以把自己的代码发给任意第三方 AI 服务，对方只允许做临时的会话级推理，不得留存、训练、评测或蒸馏。

**退出通道**：被排除方公开且可验证地整改满 30 天后，权利自动恢复，不追既往。

需要注意：

- 这是 source-available（源码可见），不是 OSI 认证的开源协议——OSD §5 禁止歧视特定人群，GitHub 会显示为「其他/自定义许可」。
- 与只接受 OSI 协议的仓库（Fedora、F-Droid、CRAN、Debian main）以及 GPL/AGPL copyleft 不兼容。
- 已经爬走的数据收不回：协议只约束今后的使用（Claude Code 克隆本仓库、把本项目用于训练等），无法追溯撤回此前已进入训练语料的内容。
- 历史版本仍是 MIT：v4.1.5 及更早的发行版按 MIT 发布，权利不受影响；MITNC 从本仓库当前版本起生效。
