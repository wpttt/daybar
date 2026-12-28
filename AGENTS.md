# AGENTS.md — 双机 agent 协作开发约定

本仓库由 Windows 与 macOS 两台机器上的 agent 共同开发。**任何 agent 开工前先读完本文件。**

## 1. 分支与 PR（硬性）

- `main` 受保护：GitHub 分支保护要求「PR + 两个 CI 检查通过」，本地 `.githooks/pre-push` 也会拦截直接推 `main`。
- **所有改动在特性分支上做**，分支名 `<type>/<scope>-<short>`，例如 `fix/win-sidebar-drag`、`feat/server-change-log-compaction`、`docs/agents-guide`。
  - type：`feat` / `fix` / `chore` / `docs` / `build` / `refactor` / `perf` / `test`；scope：`win` / `macos` / `core` / `agent` / `server` / `ci` / `docs`。
- 流程：`git switch main && git pull --ff-only` → 建分支 → 小步提交 → 本地验证 → `git push -u origin <branch>` → 开 PR → 等 `build-test-publish`（Windows）与 `build-test-macos`（macOS）两个检查通过 → 合并 → 删分支。
- 一次只开一个分支；不要在别人的分支上追加无关改动；不要 force push 已推送的分支。
- 本机没有 `gh`，开 PR 由人在 GitHub 网页点「Compare & pull request」；agent 推送分支后把 PR 标题与验证结论写清楚即可。
- **PR/Issue/评审评论里的中文必须保证 UTF-8**：不要在 Windows PowerShell 5.1 里用 `Invoke-RestMethod -Body @{...}|ConvertTo-Json` 直接发中文（默认按 ISO-8859-1 发送，中文会变成 `?` 乱码，标题、正文、merge commit 都会中招）；应调用 `curl.exe` 发送 UTF-8 文件（`--data-binary "@payload.json"`），或用保存为 UTF-8 BOM 的 `.ps1` 脚本 + `[Text.Encoding]::UTF8.GetBytes`；提交/推送后回读核对一次。

### 每台机器一次性配置

```bash
git config core.hooksPath .githooks
git config --global user.name "W*** P*"
git config --global user.email "*****@***.**"
```

## 2. 代码边界（哪些文件是跨端的）

| 目录 | 归属 | 说明 |
|---|---|---|
| `src/DayBar.Core/` | 跨端共享 | 业务层：SQLite、同步引擎、解析、提醒判定。**不依赖任何 UI 框架**，Windows 与 macOS 共用 |
| `src/DayBar.Agent/` | 跨端共享 | macOS 后台进程（Unix socket，一行一个 JSON），依赖 Core |
| `server/` | 跨端共享 | Cloudflare Worker 同步服务端（`daybar-api.js`）+ `schema.sql` + `test.mjs` |
| `src/DayBar/` | 仅 Windows | Avalonia UI（Avalonia 编不了 Swift，Mac 上无法编译） |
| `macos/` | 仅 macOS | SwiftUI 工作台 + WidgetKit 小组件（Windows 上无法编译） |
| `tests/DayBar.Tests/` | 跨端共享 | xunit 回归测试，Windows 与 macOS 都要能跑 |
| `docs/`、`README.md` | 共享 | 文档 |

规则：

- 改 `Core` / `Agent` / `server` / `tests` 等共享代码时，**必须同时考虑两端**：本地能编译的那一端跑通后，另一端由 CI 兜底，PR 描述里写明「哪一端本地验证过、哪一端只靠 CI」。
- 只改单端文件时，不要顺手「顺手优化」另一端的文件。
- 改 IPC 契约（`src/DayBar.Agent` 与 `macos/Sources` 之间的 JSON）必须同步更新 `docs/IPC契约.md`；改同步协议必须更新 `docs/同步设计.md`。协议变更要保证向后兼容：**服务端先上线，客户端后升级**。
- `server/schema.sql` 的变更必须幂等（`CREATE ... IF NOT EXISTS`），并在 `server/DEPLOY.md` 补「已有部署如何升级」的步骤。**agent 不自行部署服务端**，合并后由人按 DEPLOY.md 操作。

## 3. 本地验证（推送前必须做）

Windows（PowerShell，需要 .NET 10 SDK，版本见 `global.json`）：

```powershell
dotnet restore DayBar.sln --locked-mode
dotnet format DayBar.sln --verify-no-changes --no-restore
dotnet build DayBar.sln -c Release --no-restore -warnaserror
dotnet test DayBar.sln -c Release --no-build
```

macOS：

```bash
dotnet restore src/DayBar.Agent/DayBar.Agent.csproj
dotnet build src/DayBar.Core/DayBar.Core.csproj -c Release -warnaserror
dotnet build src/DayBar.Agent/DayBar.Agent.csproj -c Release -warnaserror
dotnet test tests/DayBar.Tests/DayBar.Tests.csproj -c Release
bash macos/build.sh artifacts/macos
```

服务端（任一端，Node ≥ 22.5）：

```bash
node server/test.mjs
```

- 只改 `src/DayBar/`（Avalonia）时，macOS 端不需要本地验证，靠 CI。
- 只改 `macos/`（Swift）时，Windows 端不需要本地验证，靠 CI 的 `swiftc -typecheck` 与 `.app` 打包。
- 改共享代码时，**两端都要跑 `dotnet test`**。

## 4. 锁文件（NuGet）

- 四个 `packages.lock.json` 已入库，CI 用 `--locked-mode` 还原；当前锁文件与平台无关（只有 `net10.0`，没有 `net10.0/win-x64`、`net10.0/osx-arm64` 这类按平台生成的条目）。
- **只有新增或升级 NuGet 包时才允许改锁文件**；普通改代码不要跑 `dotnet restore --force-evaluate`，也不要提交还原时顺带改动的锁文件。
- 改完锁文件后确认里面没有出现按平台（RID）生成的条目，否则另一台机器的锁定还原会报 NU1004。拿不准就 `git checkout -- <锁文件>` 还原。

## 5. 提交与仓库卫生

- 一个提交只做一件事；提交信息 `<type>(<scope>): <中文摘要>`，例如 `fix(core): 首次引导不再清空未同步的 outbox`。
- 提交前先 `git status`：不要提交 `bin/`、`obj/`、`artifacts/`、`dist/`、日志、临时文件（已在 `.gitignore`）。
- 不要提交任何密钥（`JWT_SECRET`、`INVITE_CODE`、登录 token、SSH 私钥）。
- 一次性调试脚本放 `tools/_scratch/`（已忽略），不要留在仓库里。
- 截图：只保留被文档引用的，放 `docs/mockups/live/` 并在文档里引用；`docs/mockups/` 根目录是截图工具的输出目录，已被 `.gitignore` 忽略，不要往里提交图片。
- 不要改 `global.json` 的 SDK 版本；不要碰 `.agent-teams/`、`.memsearch/`、`.dsh/`。
