# DayBar 4.0 服务端部署（Cloudflare Worker + D1）

整套后端是一个零依赖单文件 Worker（`server/daybar-api.js`），控制台粘贴即可部署，无需安装 Node/wrangler。全程约 10 分钟。

## 0. 前置

- 已登录 [dash.cloudflare.com](https://dash.cloudflare.com)（你已具备）
- 你的 D1 数据库（`daybar-probe` 或新建 `daybar` 均可，下文以 **daybar** 为例）
- 域名已托管在 Cloudflare（已具备：wpthere.top）

## 1. 执行 schema

1. 左侧 **Storage & Databases → D1 SQL Database** → 选 **daybar** 库
2. 切到 **Console** 标签
3. 打开 `server/schema.sql`，全文复制粘贴进 Console 执行（幂等，可重复执行）

> 已有 `daybar-probe` 库里的 `probe` 表不影响；正式表与它互不干扰。

## 2. 创建 Worker

1. 左侧 **Workers & Pages** → **Create** → **Start from Hello World**
2. 名字 `daybar-api` → Deploy
3. **Edit code** → 删除默认内容，把 `server/daybar-api.js` 全文粘贴 → 右上角 **Deploy**

## 3. 绑定 D1

Worker → **Settings → Bindings → Add → D1**：

- Variable name：`DB`（必须，代码里 `env.DB`）
- Database：选 daybar

## 4. 配置密钥

Worker → **Settings → Variables and Secrets**：

| 名称 | 类型 | 值 |
|---|---|---|
| `JWT_SECRET` | Secret | 任意 ≥32 字符随机串（不要用示例值！） |
| `INVITE_CODE` | Secret（可选） | 注册邀请码；不设=注册开放；设了=注册必须携带 |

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
本地（改完代码后回归）：node server/test.mjs   → 46/46 通过（真实 Worker 代码 + node:sqlite，需 Node ≥ 22.5）
线上（部署完成后告诉我，我用本机直连跑）：
GET  https://api.wpthere.top/health        → 200 {"ok":true,"db":true}
POST /auth/register（带邀请码）              → 200 + token
POST /sync/push 1 条任务 → /sync/pull 校验往返 → 数据一致
```

## 附：日常运维

- **备份**：D1 控制台 → 库 → **Export**，或依赖 Time Travel（免费层 7 天点恢复）
- **日志**：Worker → **Logs → Real-time / Past logs**
- **免费额度**：10 万请求/天、D1 5M 行读/天，个人任务应用远用不完
- **忘记密码**：D1 Console 执行
  ```sql
  SELECT id, email FROM users WHERE email = '你的邮箱';
  -- 单用户场景可直接删号重注册（数据会级联删除，慎用）：
  -- DELETE FROM users WHERE email = '你的邮箱';
  ```
- **注册风控**：`INVITE_CODE` 强烈建议设置（免费层额度是全账户共享的，别让陌生人注册）
