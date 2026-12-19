# DayBar 4.0 服务端部署（Cloudflare Worker + D1）

整套后端是一个零依赖单文件 Worker（`server/daybar-api.js`），控制台粘贴即可部署，无需安装 Node/wrangler。全程约 10 分钟。

## 0. 前置

- 已登录 [dash.cloudflare.com](https://dash.cloudflare.com)（你已具备）
- **直接用你已有的 `daybar-probe` 库，不需要新建**。Worker 代码只认绑定变量名 `DB`，不认库名；`schema.sql` 只新增 4 张表（users/tasks/settings_kv/change_log），不碰库里已有的 `probe` 表，互不干扰。
- 域名已托管在 Cloudflare（已具备：wpthere.top）

## 1. 执行 schema

1. 左侧 **Storage & Databases → D1 SQL Database** → 选 **daybar-probe** 库
2. 切到 **Console** 标签
3. 打开 `server/schema.sql`，**全文**复制粘贴进 Console 执行

**怎么确认执行成功**：不要去解读 Console 的成功提示（不同版本显示不一样），直接在 Console 里再执行这条验证查询：

```sql
SELECT name FROM sqlite_master WHERE type='table' AND name IN ('users','tasks','settings_kv','change_log');
```

- ✅ 成功：返回 **4 行**（users / tasks / settings_kv / change_log）
- ❌ 少于 4 行或报错：最常见原因是粘贴不完整（复制时截断了）。重新完整复制整个文件再执行一次即可——SQL 是幂等的（`IF NOT EXISTS`），重复执行无副作用，已建好的表不会被重建或清空。

**报错了怎么办**：把报错原文发我。`already exists` 类错误不应出现（有 IF NOT EXISTS 保护）；其他错误大概率是粘贴截断或复制进了多余字符。

## 2. 创建 Worker

1. 左侧 **Workers & Pages** → **Create** → **Start from Hello World**
2. 名字 `daybar-api` → Deploy
3. **Edit code** → 删除默认内容，把 `server/daybar-api.js` 全文粘贴 → 右上角 **Deploy**

> **Deploy 后看到 `{"error":"missing_binding","detail":"D1 binding \"DB\" is not configured"}` 是预期行为，不是失败**：代码部署成功了，只是还没做第 3 步的 D1 绑定。代码启动时自检 `env.DB`，缺绑定时主动报这个错（`daybar-api.js:43`），正是为了让你在绑定前就能确认"代码已上线"。继续第 3 步，绑定后这个错误自然消失。

## 3. 绑定 D1

Worker → **Settings → Bindings → Add → D1**：

- Variable name：`DB`（必须，代码里 `env.DB`）
- Database：选 **daybar-probe**

## 4. 配置密钥

Worker → **Settings → Variables and Secrets**：

| 名称 | 类型 | 值 |
|---|---|---|
| `JWT_SECRET` | Secret | 任意 ≥32 字符随机串（不要用示例值！） |
| `INVITE_CODE` | Secret（可选） | 注册邀请码；不设=注册开放；设了=注册必须携带 |
| `ALLOW_HTTP` | 变量（可选，默认不要设） | 设为 `1` 时放行明文 http；默认所有明文 http 请求 308 跳 https（保留方法与请求体），https 响应带 HSTS |
| `PASSWORD_ITERATIONS` | 变量（可选） | 注册时 PBKDF2-SHA256 的迭代数，默认 `20000`（免费层 10 ms CPU 限额内的稳妥值）；升到 Workers Paid 后可设 `100000`。取值范围 10000~1000000，非法值回落默认。登录按账号里存的迭代数校验，**调大只影响新注册，老账号照常能登** |

生成随机密钥示例（本机 PowerShell）：

```powershell
-join ((1..64) | ForEach-Object { '{0:x}' -f (Get-Random -Max 16) })
```

## 5. 绑定自定义域名

Worker → **Settings → Domains & Routes → Add → Custom domain**：

- 填 `api.wpthere.top` → 确认，等状态 **Active**（1–5 分钟）

> 与 probe.wpthere.top 同流程，你已操作过一次。

## 6. 验收

部署后可先本地自测再线上验收：

```text
本地（改完代码后回归）：node server/test.mjs   → 93/93 通过（真实 Worker 代码 + node:sqlite，需 Node ≥ 22.5）
线上（部署完成后告诉我，我用本机直连跑）：
GET  https://api.wpthere.top/health        → 200 {"ok":true,"db":true}
POST /auth/register（带邀请码）              → 200 + token
POST /sync/push 1 条任务 → /sync/pull 校验往返 → 数据一致
```

> **本地自测报 `ERR_UNKNOWN_BUILTIN_MODULE: node:sqlite`**：你的 PATH 里 Node 是 v22.1.0，`node:sqlite` 要 **22.5+** 才有。两个选择：
> 1. 升级 Node（22.5+ 或 24+）；
> 2. 不升级——本地自测只是回归工具，**线上验收不依赖它**（accept.mjs 只用 fetch，任何 Node ≥ 18 都能跑）。部署验收照常进行。

## 7. 已有部署的升级（change_log 压缩 + 可调 PBKDF2）

已经部署过旧版 `daybar-api.js` 的，按这三步升级（不用停服，不动已有数据）：

1. **加两个索引**（幂等，重复执行无副作用）。D1 → **daybar-probe** → Console，执行：

   ```sql
   CREATE INDEX IF NOT EXISTS ix_change_entity ON change_log(user_id, entity, entity_id, seq);
   CREATE INDEX IF NOT EXISTS ix_change_created ON change_log(created_at);
   ```

   新库直接跑 `server/schema.sql` 全文即可（已包含这两条）。

2. **更新 Worker 代码**：Workers & Pages → `daybar-api` → **Edit code** → 用新的 `server/daybar-api.js` 全文替换 → **Deploy**。

3. **（可选）配 Cron 触发器**：Worker → Settings → Triggers → Add Cron Trigger → `0 3 * * *`（每天 03:00 UTC）。不配也行：`/sync/push` 成功后会在后台自动压缩（每个 isolate 最多 6 小时一次）。

验证：本地 `node server/test.mjs` → 93/93 通过；线上 `GET /health` → 200；正常推拉一次，Worker 日志（Logs → Real-time logs）里会出现 `[daybar] compact {...}`，`deleted: 0` 说明没有可压缩的过期历史。

## 附：日常运维

- **备份**：D1 控制台 → 库 → **Export**，或依赖 Time Travel（免费层 7 天点恢复）
- **change_log 体积**：自动压缩——只删「已被同一实体的更新行取代、且超过 30 天」的历史行；每个实体的最新一行与墓碑永久保留，所以任意游标的拉取都是最终状态、客户端无需改动。稳态行数 ≈ 实体数 + 已删除实体数。规则与取舍见 `docs/同步设计.md` §4.6
- **日志**：Worker → **Logs → Real-time / Past logs**
- **免费额度**：10 万请求/天、D1 5M 行读/天，个人任务应用远用不完
  - `/sync/push` 已按组批写入：50 个 op ≈ 13 次查询（旧实现 3N+1 = 151 次），单次同步不会打爆 D1 的每日查询/行读额度
  - 幂等重放按 `user_id` 限定（`change_log.origin` 的全局 UNIQUE 只是兜底）：别人的 `op_id` 不会被当成你的重放，撞车时返回 `conflict / op_id_collision`
- **忘记密码**：D1 Console 执行
  ```sql
  SELECT id, email FROM users WHERE email = '你的邮箱';
  -- 单用户场景可直接删号重注册（数据会级联删除，慎用）：
  -- DELETE FROM users WHERE email = '你的邮箱';
  ```
- **注册风控**：`INVITE_CODE` 强烈建议设置（免费层额度是全账户共享的，别让陌生人注册）
  - 注册接口另有按来源 IP 的限流：10 分钟内超过 20 次返回 `429 too_many_attempts`（防邀请码爆破、批量枚举注册邮箱）；登录按邮箱连续失败 10 次锁 60 秒。两者都是单 isolate 内存计数（尽力而为，跨 isolate 不共享），内存占用有上限，超限后限流器整体放行
- **错误信息**：500 响应只返回 `{"error":"internal"}`，SQL / 表结构 / 路径等细节只写进 Worker 日志（Logs → Real-time logs，搜 `[daybar] unhandled`），排查线上问题时看日志
