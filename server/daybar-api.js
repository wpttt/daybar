/**
 * DayBar 4.0 同步 API — Cloudflare Worker（单文件，零依赖，可直接粘贴到控制台部署）
 * 部署步骤见 server/DEPLOY.md；协议设计见 docs/同步设计.md。
 *
 * 路由：
 *   GET  /health                健康检查（含 D1 连通性）
 *   POST /auth/register         注册 {email, password, display_name?, invite_code?}
 *   POST /auth/login            登录 {email, password}
 *   GET  /auth/me               当前用户信息（校验 token）
 *   GET  /sync/pull?cursor=N    增量拉取（cursor=0 全量重放）
 *   POST /sync/push             批量推送（幂等 + 乐观并发，per-op 结果）
 *
 * 绑定与密钥（Worker 设置里配置）：
 *   D1 绑定变量名：DB
 *   Secret：JWT_SECRET（必填，随机 64 位十六进制）
 *   Secret/变量：INVITE_CODE（可选；设置后注册必须携带）
 *   变量：PASSWORD_ITERATIONS（可选，PBKDF2 迭代数，默认 20000；付费版可设 100000）
 *
 * 同步协议要点：
 *   - 实体只有两种：task（含内嵌 subtasks 快照）、setting（按 key）。
 *   - change_log.seq 是全局单调游标；客户端按 user 过滤增量拉取。
 *   - push 的每个 op 携带 base_version（客户端已知的服务端版本；0/null = 新建）。
 *     服务端版本不匹配 → 返回 status=conflict + 服务器当前快照，绝不静默覆盖。
 *   - 幂等：op_id 在 change_log.origin 上有唯一索引；同一 op_id 重放直接返回首次结果。
 *   - 删除为墓碑：change_log 记 op=delete、payload=null；实体行物理删除。
 *   - change_log 压缩：每个实体保留最新一行 + 最近 COMPACT_KEEP_DAYS 天内的历史行，
 *     墓碑永久保留（见 compactChangeLog）。任意游标拉到的都是最终状态，客户端无需改动。
 */

const PASSWORD_ITERATIONS_DEFAULT = 20000; // PBKDF2-SHA256 迭代数默认值（免费层 10ms CPU 限额内的稳妥值）
const TOKEN_TTL = 90 * 24 * 3600;  // 登录 token 有效期（秒）
const MAX_OPS = 100;               // 单次 push 的最大 op 数
const PULL_LIMIT = 500;            // 单次 pull 返回的最大变更数
const MAX_BODY = 512 * 1024;       // 请求体上限（字节）
const COMPACT_KEEP_DAYS = 30;      // change_log：被新版本取代的历史行保留天数（最新行与墓碑永久保留）
const COMPACT_CHECK_INTERVAL_MS = 6 * 3600_000; // 单个 isolate 多久检查一次是否需要压缩

// 注册时使用的 PBKDF2 迭代数：可用 Worker 变量 PASSWORD_ITERATIONS 覆盖（10000~1000000，非法值回落默认）。
// 登录按账号里存的迭代数校验，所以调大只影响新注册，老账号照常能登。
function passwordIterations(env) {
  const n = Number(env?.PASSWORD_ITERATIONS);
  return Number.isInteger(n) && n >= 10000 && n <= 1000000 ? n : PASSWORD_ITERATIONS_DEFAULT;
}

const te = new TextEncoder();
const td = new TextDecoder();

class HttpError extends Error {
  constructor(status, code, detail) { super(detail || code); this.status = status; this.code = code; this.detail = detail; }
}

export default {
  async fetch(request, env, ctx) {
    const url = new URL(request.url);
    const local = url.hostname === 'localhost' || url.hostname === '127.0.0.1' || url.hostname === '::1';

    // 明文 http 一律 308 跳 https（保留方法与请求体，客户端自动跟随）。
    // 本机调试（localhost）与显式 ALLOW_HTTP=1 时放行。
    if (url.protocol === 'http:' && !local && String(env.ALLOW_HTTP || '') !== '1') {
      const target = new URL(url);
      target.protocol = 'https:';
      return Response.redirect(target.toString(), 308);
    }

    let res;
    try {
      if (!env.DB) return json({ error: 'missing_binding', detail: 'D1 binding "DB" is not configured' }, 500);
      if (!env.JWT_SECRET || String(env.JWT_SECRET).length < 32)
        return json({ error: 'missing_secret', detail: 'JWT_SECRET (>= 32 chars) is not configured' }, 500);
      res = await route(request, env, ctx);
    } catch (e) {
      if (e instanceof HttpError) {
        res = json({ error: e.code, detail: e.detail }, e.status);
      } else {
        // 内部错误：细节只进服务端日志（Dashboard / wrangler tail），不回给客户端，
        // 避免把 SQL、表结构、路径泄露给调用方。
        console.error('[daybar] unhandled', e && e.stack ? e.stack : String(e));
        res = json({ error: 'internal' }, 500);
      }
    }
    if (url.protocol === 'https:') {
      try { res.headers.set('strict-transport-security', 'max-age=31536000; includeSubDomains'); } catch { /* 不可变头，忽略 */ }
    }
    return res;
  },

  // 可选：配置 Cron 触发器后按计划压缩（不配也会在 push 之后顺带压缩）。
  async scheduled(event, env, ctx) {
    ctx.waitUntil(compactChangeLog(env).then(logCompact, logCompactError));
  },
};

async function route(request, env, ctx) {
  const url = new URL(request.url);
  const path = (url.pathname || '/').replace(/\/+$/, '') || '/';
  const method = request.method.toUpperCase();

  if (path === '/health' && method === 'GET') return health(env);
  if (path === '/auth/register' && method === 'POST') return register(request, env);
  if (path === '/auth/login' && method === 'POST') return login(request, env);
  if (path === '/auth/me' && method === 'GET') return me(request, env);
  if (path === '/sync/pull' && method === 'GET') return pull(request, env, url);
  if (path === '/sync/push' && method === 'POST') return push(request, env, ctx);
  return json({ error: 'not_found' }, 404);
}

/* ---------------- 通用工具 ---------------- */

function json(obj, status = 200) {
  return new Response(JSON.stringify(obj), {
    status,
    headers: { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' },
  });
}

function nowIso() { return new Date().toISOString(); }

function randomHex(nBytes) {
  const b = crypto.getRandomValues(new Uint8Array(nBytes));
  return Array.from(b, x => x.toString(16).padStart(2, '0')).join('');
}

function hexToBytes(hex) {
  const out = new Uint8Array(hex.length / 2);
  for (let i = 0; i < out.length; i++) out[i] = parseInt(hex.substr(i * 2, 2), 16);
  return out;
}

function timingSafeEq(a, b) {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a[i] ^ b[i];
  return diff === 0;
}

async function readBody(request) {
  const len = Number(request.headers.get('content-length') || 0);
  if (len > MAX_BODY) throw new HttpError(413, 'too_large');
  const text = await request.text();
  if (text.length > MAX_BODY) throw new HttpError(413, 'too_large');
  if (!text) return {};
  try { return JSON.parse(text); } catch { throw new HttpError(400, 'bad_json'); }
}

/* ---------------- JWT (HS256, WebCrypto) ---------------- */

function b64urlFromBytes(bytes) {
  let s = btoa(String.fromCharCode(...bytes));
  return s.replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

function bytesFromB64url(s) {
  s = s.replace(/-/g, '+').replace(/_/g, '/');
  while (s.length % 4) s += '=';
  const bin = atob(s);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}

async function hmacSign(secret, data) {
  const key = await crypto.subtle.importKey('raw', te.encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  return new Uint8Array(await crypto.subtle.sign('HMAC', key, te.encode(data)));
}

async function jwtSign(payload, secret) {
  const h = b64urlFromBytes(te.encode(JSON.stringify({ alg: 'HS256', typ: 'JWT' })));
  const p = b64urlFromBytes(te.encode(JSON.stringify(payload)));
  const sig = b64urlFromBytes(await hmacSign(secret, `${h}.${p}`));
  return `${h}.${p}.${sig}`;
}

async function jwtVerify(token, secret) {
  const parts = String(token).split('.');
  if (parts.length !== 3) return null;
  const expected = b64urlFromBytes(await hmacSign(secret, `${parts[0]}.${parts[1]}`));
  if (!timingSafeEq(te.encode(expected), te.encode(parts[2]))) return null;
  try {
    const payload = JSON.parse(td.decode(bytesFromB64url(parts[1])));
    if (typeof payload.exp !== 'number' || payload.exp * 1000 < Date.now()) return null;
    if (typeof payload.sub !== 'string' || !payload.sub) return null;
    return payload;
  } catch { return null; }
}

async function requireAuth(request, env) {
  const h = request.headers.get('authorization') || '';
  const m = /^Bearer\s+(.+)$/i.exec(h);
  if (!m) return null;
  return jwtVerify(m[1].trim(), env.JWT_SECRET);
}

/* ---------------- 密码 (PBKDF2-SHA256, WebCrypto) ---------------- */

async function hashPassword(password, saltHex, iterations) {
  const key = await crypto.subtle.importKey('raw', te.encode(password), 'PBKDF2', false, ['deriveBits']);
  const bits = await crypto.subtle.deriveBits(
    { name: 'PBKDF2', hash: 'SHA-256', salt: hexToBytes(saltHex), iterations },
    key, 256);
  return Array.from(new Uint8Array(bits), x => x.toString(16).padStart(2, '0')).join('');
}

function verifyStoredPassword(password, stored) {
  // 格式：pbkdf2$sha256$<iterations>$<salt hex>$<hash hex>
  const parts = String(stored).split('$');
  if (parts.length !== 5 || parts[0] !== 'pbkdf2' || parts[1] !== 'sha256') return null;
  const iterations = parseInt(parts[2], 10);
  if (!Number.isInteger(iterations) || iterations < 1000 || iterations > 1000000) return null;
  return { salt: parts[3], iterations, expected: parts[4] };
}

/* ---------------- 登录限流（isolate 内存，尽力而为） ---------------- */

const loginFails = new Map(); // email -> { count, lockUntil }
const LOGIN_FAILS_MAX_KEYS = 10000; // 防止攻击者用随机邮箱把内存撑爆

function pruneLoginFails() {
  if (loginFails.size <= LOGIN_FAILS_MAX_KEYS) return;
  const now = Date.now();
  for (const [k, v] of loginFails) if (v.lockUntil <= now) loginFails.delete(k);
  if (loginFails.size > LOGIN_FAILS_MAX_KEYS) loginFails.clear(); // 仍超限：限流器整体放行（尽力而为）
}

function loginThrottled(email) {
  const rec = loginFails.get(email);
  return !!rec && rec.lockUntil > Date.now();
}

function recordLoginFail(email) {
  const rec = loginFails.get(email) || { count: 0, lockUntil: 0 };
  rec.count += 1;
  if (rec.count >= 10) { rec.lockUntil = Date.now() + 60_000; rec.count = 0; }
  loginFails.set(email, rec);
  pruneLoginFails();
}

/* ---------------- 注册限流（按来源 IP，isolate 内存，尽力而为） ---------------- */
// 目的：邀请码爆破、批量枚举注册邮箱。阈值放得宽，正常用户不会被误伤。

const registerHits = new Map(); // ip -> { count, windowStart }
const REGISTER_WINDOW_MS = 10 * 60_000;
const REGISTER_MAX = 20;
const REGISTER_MAX_KEYS = 5000;

function clientIp(request) {
  return request.headers.get('CF-Connecting-IP') || 'unknown';
}

function registerThrottled(request) {
  const ip = clientIp(request);
  const now = Date.now();
  const rec = registerHits.get(ip);
  if (!rec || now - rec.windowStart > REGISTER_WINDOW_MS) {
    registerHits.set(ip, { count: 1, windowStart: now });
  } else if (++rec.count > REGISTER_MAX) {
    return true;
  }
  if (registerHits.size > REGISTER_MAX_KEYS) {
    for (const [k, v] of registerHits) if (now - v.windowStart > REGISTER_WINDOW_MS) registerHits.delete(k);
  }
  return false;
}

/* ---------------- DTO 规范化（剥掉未知字段，钳住长度） ---------------- */

function strOf(v, max, fallback = null) {
  if (typeof v !== 'string') return fallback;
  return v.length > max ? null : v; // 超长视为非法，交给上层报 invalid
}

function dateOrNull(v) {
  if (v === null || v === undefined) return null; // 未填写是合法值
  if (typeof v !== 'string' || v.length > 64) return undefined; // 非法
  return v || null;
}

function taskDtoOf(data) {
  const d = data || {};
  const title = strOf(d.title, 1000);
  if (title === null) return { error: 'title' };
  const notes = strOf(d.notes, 20000, '');
  const category = strOf(d.category, 100, '');
  const project = strOf(d.project, 200);
  const repeatRule = strOf(d.repeat_rule, 200);
  const dates = {};
  for (const k of ['start_at', 'due_at', 'soft_due', 'done_at', 'reminded_at', 'created_at']) {
    const v = dateOrNull(d[k]);
    if (v === undefined) return { error: k };
    dates[k] = v;
  }
  let subtasks;
  if (d.subtasks === undefined || d.subtasks === null) subtasks = [];
  else if (!Array.isArray(d.subtasks) || d.subtasks.length > 500) return { error: 'subtasks' };
  else {
    subtasks = [];
    for (const s of d.subtasks) {
      const t = strOf(s?.title, 1000, '');
      if (t === null) return { error: 'subtask.title' };
      const uid = strOf(s?.uid, 64, '');
      if (uid === null) return { error: 'subtask.uid' };
      const doneAt = dateOrNull(s?.done_at);
      if (doneAt === undefined) return { error: 'subtask.done_at' };
      subtasks.push({ uid: uid || crypto.randomUUID().replace(/-/g, ''), title: t, is_done: !!s?.is_done, done_at: doneAt });
    }
  }
  return {
    value: {
      title,
      notes: notes ?? '',
      category: category ?? '',
      priority: Number.isInteger(d.priority) ? Math.max(0, Math.min(9, d.priority)) : 1,
      project: project === null || project === undefined ? null : project,
      has_deadline: !!d.has_deadline,
      start_at: dates.start_at,
      due_at: dates.due_at,
      soft_due: dates.soft_due,
      repeat_rule: repeatRule === null || repeatRule === undefined ? null : repeatRule,
      is_done: !!d.is_done,
      done_at: dates.done_at,
      reminded_at: dates.reminded_at,
      created_at: dates.created_at || nowIso(),
      subtasks,
    },
  };
}

function settingValueOf(data) {
  if (typeof data !== 'string' && data !== null && data !== undefined) return { error: 'value' };
  const v = String(data ?? '');
  if (v.length > 8192) return { error: 'value' };
  return { value: v };
}

function serializeEntity(entity, data) {
  if (entity === 'task') return taskDtoOf(data);
  return settingValueOf(data);
}

/* ---------------- 路由处理器 ---------------- */

async function health(env) {
  let db = false;
  try {
    const r = await env.DB.prepare('SELECT 1 AS ok').first();
    db = !!r;
  } catch { db = false; }
  return json({ ok: true, db, ts: nowIso() }, db ? 200 : 500);
}

async function authResponse(userId, email, displayName, env) {
  const iat = Math.floor(Date.now() / 1000);
  const exp = iat + TOKEN_TTL;
  const token = await jwtSign({ sub: userId, email, iat, exp }, env.JWT_SECRET);
  return { user_id: userId, email, display_name: displayName, token, expires_at: exp };
}

async function register(request, env) {
  if (registerThrottled(request)) return json({ error: 'too_many_attempts' }, 429);
  const body = await readBody(request);
  const email = String(body?.email ?? '').trim().toLowerCase();
  const password = typeof body?.password === 'string' ? body.password : '';
  const displayName = typeof body?.display_name === 'string' ? body.display_name.trim().slice(0, 100) : null;
  const invite = String(body?.invite_code ?? '').trim();

  if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) return json({ error: 'bad_email' }, 400);
  if (password.length < 8 || password.length > 256) return json({ error: 'bad_password', detail: 'length 8-256' }, 400);
  if (env.INVITE_CODE && invite !== String(env.INVITE_CODE).trim())
    return json({ error: 'invalid_invite' }, 403);

  const existing = await env.DB.prepare('SELECT id FROM users WHERE email = ?1').bind(email).first();
  if (existing) return json({ error: 'email_taken' }, 409);

  const id = crypto.randomUUID();
  const salt = randomHex(16);
  const iterations = passwordIterations(env);
  const hash = await hashPassword(password, salt, iterations);
  const stored = `pbkdf2$sha256$${iterations}$${salt}$${hash}`;
  const now = nowIso();
  try {
    await env.DB.prepare(
      'INSERT INTO users(id, email, display_name, password_hash, created_at, updated_at) VALUES(?1,?2,?3,?4,?5,?6)'
    ).bind(id, email, displayName, stored, now, now).run();
  } catch (e) {
    if (String(e && e.message || e).includes('UNIQUE')) return json({ error: 'email_taken' }, 409);
    throw e;
  }
  return json(await authResponse(id, email, displayName, env));
}

async function login(request, env) {
  const body = await readBody(request);
  const email = String(body?.email ?? '').trim().toLowerCase();
  const password = typeof body?.password === 'string' ? body.password : '';

  if (loginThrottled(email)) return json({ error: 'too_many_attempts' }, 429);

  const row = await env.DB.prepare(
    'SELECT id, email, display_name, password_hash FROM users WHERE email = ?1'
  ).bind(email).first();

  let ok = false;
  if (row) {
    const parsed = verifyStoredPassword(password, row.password_hash);
    if (parsed) {
      const actual = await hashPassword(password, parsed.salt, parsed.iterations);
      ok = timingSafeEq(te.encode(actual), te.encode(parsed.expected));
    }
  } else {
    // 即使账号不存在也做一次哈希，避免通过响应时间枚举注册邮箱
    await hashPassword(password, randomHex(16), passwordIterations(env));
  }

  if (!ok) {
    recordLoginFail(email);
    return json({ error: 'invalid_credentials' }, 401);
  }
  loginFails.delete(email);
  return json(await authResponse(row.id, row.email, row.display_name, env));
}

async function me(request, env) {
  const user = await requireAuth(request, env);
  if (!user) return json({ error: 'unauthorized' }, 401);
  const row = await env.DB.prepare('SELECT id, email, display_name, created_at FROM users WHERE id = ?1')
    .bind(user.sub).first();
  if (!row) return json({ error: 'unauthorized' }, 401);
  return json({ user_id: row.id, email: row.email, display_name: row.display_name, created_at: row.created_at });
}

async function pull(request, env, url) {
  const user = await requireAuth(request, env);
  if (!user) return json({ error: 'unauthorized' }, 401);

  let cursor = Number(url.searchParams.get('cursor') ?? '0');
  if (!Number.isInteger(cursor) || cursor < 0) cursor = 0;
  cursor = Math.min(cursor, Number.MAX_SAFE_INTEGER);

  const rows = await env.DB.prepare(
    'SELECT seq, entity, entity_id, op, payload, origin FROM change_log WHERE user_id = ?1 AND seq > ?2 ORDER BY seq ASC LIMIT ?3'
  ).bind(user.sub, cursor, PULL_LIMIT + 1).all();

  const list = rows.results || [];
  const final = list.length <= PULL_LIMIT;
  const trimmed = final ? list : list.slice(0, PULL_LIMIT);
  const changes = trimmed.map(r => {
    let payload = null;
    if (r.payload) { try { payload = JSON.parse(r.payload); } catch { payload = null; } }
    // origin = 产生该变更的客户端 op_id；客户端用它识别自己未确认的推送回声（ack）
    return { seq: r.seq, entity: r.entity, entity_id: r.entity_id, op: r.op, origin: r.origin, payload };
  });
  const nextCursor = trimmed.length ? trimmed[trimmed.length - 1].seq : cursor;
  return json({ cursor: nextCursor, final, changes });
}

async function push(request, env, ctx) {
  const user = await requireAuth(request, env);
  if (!user) return json({ error: 'unauthorized' }, 401);

  const body = await readBody(request);
  const ops = body?.ops;
  if (!Array.isArray(ops) || ops.length === 0) return json({ error: 'bad_request', detail: 'ops must be a non-empty array' }, 400);
  if (ops.length > MAX_OPS) return json({ error: 'too_many_ops', max: MAX_OPS }, 400);

  // 查询预算：重放 1~2 次 + 版本快照 1~2 次 + 每组 1 次取号 + 每组 1 次 batch。
  // 50 个 op 约 13 次查询（旧实现 3N+1 = 151 次），能落进 Cloudflare D1 免费额度。
  const validated = ops.map(validateOp);
  const replay = await loadReplay(env, user.sub, validated);

  const results = new Array(ops.length);
  const todo = [];
  for (let i = 0; i < validated.length; i++) {
    const v = validated[i];
    if (v.error) { results[i] = v.error; continue; }
    const hit = replay.get(v.opId);
    if (hit) { results[i] = hit; continue; }
    todo.push({ i, v });
  }
  if (!todo.length) return json({ results });

  const versions = await loadVersions(env, user.sub, todo);

  // 同一实体出现多次的 op 必须按原顺序逐个应用（后一个的 base 依赖前一个的结果）；
  // 其余 op 实体互不相同，可合并成一次 batch 原子写入。
  const counts = new Map();
  for (const it of todo) counts.set(opKey(it.v), (counts.get(opKey(it.v)) ?? 0) + 1);
  const solo = [];
  const groups = [];
  let bucket = [];
  for (const it of todo) {
    if (counts.get(opKey(it.v)) > 1) { solo.push(it); continue; }
    bucket.push(it);
    if (bucket.length >= GROUP_OPS) { groups.push(bucket); bucket = []; }
  }
  if (bucket.length) groups.push(bucket);

  for (const group of groups) {
    const items = group.map(it => ({ i: it.i, v: it.v, current: versions.get(opKey(it.v)) ?? { exists: false } }));
    let out = null;
    try {
      out = await applyGroup(env, user.sub, items, (await maxSeq(env)).n);
    } catch {
      out = null; // 整批回滚（取号撞车 / UNIQUE 等）→ 退回逐 op 路径，语义不变
    }
    if (out) { for (const [i, r] of out) results[i] = r; continue; }
    for (const it of items) results[it.i] = await applyOne(env, user.sub, it.v, undefined);
  }
  for (const it of solo) results[it.i] = await applyOne(env, user.sub, it.v, undefined);
  maybeCompact(env, ctx); // 响应返回之后在后台跑（ctx.waitUntil），不影响本次请求耗时
  return json({ results });
}

/* ---------------- push 核心：单 op 应用 ---------------- */

function badOp(opId, field) { return { op_id: opId, status: 'invalid', detail: field }; }

const GROUP_OPS = 10;   // 每批合并的 op 数（每个 op 2 条语句）
const BIND_CHUNK = 90;  // D1 单条查询最多 100 个绑定参数，留 1 个给 user_id

function chunk(arr, n) {
  const out = [];
  for (let i = 0; i < arr.length; i += n) out.push(arr.slice(i, i + n));
  return out;
}

function opKey(v) { return keyOf(v.entity, v.entityId); }
function keyOf(entity, entityId) { return entity + '\u0000' + entityId; }

// 纯校验 + payload 规范化，不碰数据库；非法 op 直接给出结果。
function validateOp(op) {
  const opId = typeof op?.op_id === 'string' ? op.op_id.trim() : '';
  if (!opId || opId.length > 64) return { error: badOp('', 'op_id') };
  const entity = op.entity;
  if (entity !== 'task' && entity !== 'setting') return { error: badOp(opId, 'entity') };
  const entityId = typeof op.entity_id === 'string' ? op.entity_id.trim() : '';
  if (!entityId || entityId.length > 128) return { error: badOp(opId, 'entity_id') };
  const kind = op.kind;
  if (kind !== 'upsert' && kind !== 'delete') return { error: badOp(opId, 'kind') };
  let base = Number(op.base_version ?? 0);
  if (!Number.isInteger(base) || base < 0) base = 0;
  if (kind === 'delete') return { opId, entity, entityId, kind, base };

  const raw = (op.payload && typeof op.payload === 'object' && 'data' in op.payload) ? op.payload.data : op.payload;
  const norm = serializeEntity(entity, raw);
  if (norm.error) return { error: { op_id: opId, status: 'invalid', detail: norm.error } };
  return { opId, entity, entityId, kind, base, data: norm.value };
}

// 幂等重放：op_id 命中 change_log.origin 就返回首次结果。
// 必须按 user_id 限定——否则别人的 op_id 会把别人的结果 replay 给你（跨用户信息泄露）。
async function loadReplay(env, userId, validated) {
  const ids = [...new Set(validated.filter(v => !v.error).map(v => v.opId))];
  const map = new Map();
  for (const part of chunk(ids, BIND_CHUNK)) {
    const ph = part.map((_, i) => `?${i + 2}`).join(',');
    const rows = await env.DB.prepare(
      `SELECT origin, result FROM change_log WHERE user_id = ?1 AND origin IN (${ph})`
    ).bind(userId, ...part).all();
    for (const r of rows.results || []) {
      let parsed;
      try { parsed = JSON.parse(r.result); } catch { parsed = { op_id: r.origin, status: 'ok', replay: true }; }
      map.set(r.origin, parsed);
    }
  }
  return map;
}

// 一次性取回本批所有实体的当前版本（任务 1 条 + 设置 1 条，id 超过 90 个时分片）。
async function loadVersions(env, userId, todo) {
  const map = new Map();
  const taskIds = [...new Set(todo.filter(it => it.v.entity === 'task').map(it => it.v.entityId))];
  const settingIds = [...new Set(todo.filter(it => it.v.entity === 'setting').map(it => it.v.entityId))];
  for (const part of chunk(taskIds, BIND_CHUNK)) {
    const ph = part.map((_, i) => `?${i + 2}`).join(',');
    const rows = await env.DB.prepare(
      `SELECT id, version FROM tasks WHERE user_id = ?1 AND id IN (${ph})`
    ).bind(userId, ...part).all();
    for (const r of rows.results || []) map.set(keyOf('task', r.id), { exists: true, version: r.version });
  }
  for (const part of chunk(settingIds, BIND_CHUNK)) {
    const ph = part.map((_, i) => `?${i + 2}`).join(',');
    const rows = await env.DB.prepare(
      `SELECT k, version FROM settings_kv WHERE user_id = ?1 AND k IN (${ph})`
    ).bind(userId, ...part).all();
    for (const r of rows.results || []) map.set(keyOf('setting', r.k), { exists: true, version: r.version });
  }
  return map;
}

// 决策：给定服务器当前版本与客户端 base，这个 op 该怎么写。
function decide(v, current) {
  if (v.kind === 'delete') {
    if (!v.base) return { result: { op_id: v.opId, status: 'ok', deleted: true, already: true } };
    if (!current.exists) return { result: { op_id: v.opId, status: 'ok', deleted: true, already: true } };
    if (current.version !== v.base) return { conflict: true };
    return { action: 'delete' };
  }
  if (current.exists) {
    if (!v.base || v.base !== current.version) return { conflict: true };
    return { action: 'update' };
  }
  if (v.base) return { result: { op_id: v.opId, status: 'conflict', server: null } }; // 客户端以为存在，服务器已删/从未有
  return { action: 'insert' };
}

function okResult(v, action, seq) {
  return action === 'delete'
    ? { op_id: v.opId, status: 'ok', deleted: true, version: seq }
    : { op_id: v.opId, status: 'ok', version: seq };
}

// op_id 撞上别人的 origin（change_log.origin 的全局 UNIQUE 兜底）：
// 只认自己的行，绝不把别人的结果返回给当前用户。
async function originCollision(env, userId, opId, msg) {
  if (!msg.includes('UNIQUE') || !msg.includes('origin')) return null;
  const row = await env.DB.prepare('SELECT result FROM change_log WHERE user_id = ?1 AND origin = ?2')
    .bind(userId, opId).first();
  if (!row) return { op_id: opId, status: 'conflict', server: null, detail: 'op_id_collision' };
  try { return JSON.parse(row.result); } catch { return { op_id: opId, status: 'ok', replay: true }; }
}

async function currentVersion(env, userId, entity, entityId) {
  if (entity === 'task') {
    const row = await env.DB.prepare('SELECT version FROM tasks WHERE id = ?1 AND user_id = ?2')
      .bind(entityId, userId).first();
    return row ? { exists: true, version: row.version } : { exists: false };
  }
  const row = await env.DB.prepare('SELECT version FROM settings_kv WHERE user_id = ?1 AND k = ?2')
    .bind(userId, entityId).first();
  return row ? { exists: true, version: row.version } : { exists: false };
}

// change_log.seq 全局单调（跨用户共用），实体版本 = 写入它的 seq。
async function maxSeq(env) {
  return env.DB.prepare('SELECT COALESCE(MAX(seq), 0) + 1 AS n FROM change_log').first();
}

async function nextSeq(env) {
  return (await maxSeq(env)).n;
}

function taskInsertBind(entityId, userId, data, version, now) {
  return [
    entityId, userId, data.title, data.notes, data.category, data.priority, data.project,
    data.has_deadline ? 1 : 0, data.start_at, data.due_at, data.soft_due,
    data.repeat_rule, data.is_done ? 1 : 0, data.done_at, data.reminded_at, data.created_at,
    JSON.stringify(data.subtasks), version, now,
  ];
}

const TASK_INSERT_SQL = `INSERT INTO tasks(id,user_id,title,notes,category,priority,project,has_deadline,
  start_at,due_at,soft_due,repeat_rule,is_done,done_at,reminded_at,created_at,subtasks,version,updated_at)
  VALUES(?1,?2,?3,?4,?5,?6,?7,?8,?9,?10,?11,?12,?13,?14,?15,?16,?17,?18,?19)`;

const TASK_UPDATE_SQL = `UPDATE tasks SET title=?3,notes=?4,category=?5,priority=?6,project=?7,
  has_deadline=?8,start_at=?9,due_at=?10,soft_due=?11,repeat_rule=?12,is_done=?13,done_at=?14,
  reminded_at=?15,created_at=?16,subtasks=?17,version=?18,updated_at=?19
  WHERE id=?1 AND user_id=?2 AND version=?20`;

function changeLogInsertSql() {
  // 关键：WHERE (SELECT changes()) = 1 —— 只有前一条语句真正改动 1 行时才写日志，
  // 版本守卫失败（0 行）时不会留下与实体不一致的日志。
  return `INSERT INTO change_log(seq,user_id,entity,entity_id,op,payload,origin,result,created_at)
    SELECT ?1,?2,?3,?4,?5,?6,?7,?8,?9 WHERE (SELECT changes()) = 1`;
}

// 一个 op 的两条语句：实体写入 + 受 changes() 守卫的 change_log 追加。
// 守卫保证版本不匹配（0 行）时不会留下与实体不一致的日志。
function opStatements(env, userId, v, action, seq, now) {
  const log = env.DB.prepare(changeLogInsertSql()).bind(
    seq, userId, v.entity, v.entityId,
    action === 'delete' ? 'delete' : 'upsert',
    action === 'delete' ? null : JSON.stringify({ version: seq, data: v.data }),
    v.opId, JSON.stringify(okResult(v, action, seq)), now,
  );
  let main;
  if (v.entity === 'task') {
    if (action === 'insert') {
      main = env.DB.prepare(TASK_INSERT_SQL).bind(...taskInsertBind(v.entityId, userId, v.data, seq, now));
    } else if (action === 'update') {
      main = env.DB.prepare(TASK_UPDATE_SQL).bind(...taskInsertBind(v.entityId, userId, v.data, seq, now), v.base);
    } else {
      main = env.DB.prepare('DELETE FROM tasks WHERE id = ?1 AND user_id = ?2 AND version = ?3').bind(v.entityId, userId, v.base);
    }
  } else if (action === 'insert') {
    main = env.DB.prepare('INSERT INTO settings_kv(user_id,k,v,version,updated_at) VALUES(?1,?2,?3,?4,?5)')
      .bind(userId, v.entityId, v.data, seq, now);
  } else if (action === 'update') {
    main = env.DB.prepare('UPDATE settings_kv SET v=?3, version=?4, updated_at=?5 WHERE user_id=?1 AND k=?2 AND version=?6')
      .bind(userId, v.entityId, v.data, seq, now, v.base);
  } else {
    main = env.DB.prepare('DELETE FROM settings_kv WHERE user_id=?1 AND k=?2 AND version=?3').bind(userId, v.entityId, v.base);
  }
  return [main, log];
}

// 逐 op 应用：同实体多 op 的顺序路径，也是组批失败后的兜底。current 省略时现查。
async function applyOne(env, userId, v, current) {
  const cur = current ?? await currentVersion(env, userId, v.entity, v.entityId);
  const d = decide(v, cur);
  if (d.result) return d.result;
  if (d.conflict) return conflictResult(env, userId, v.entity, v.entityId, v.opId);
  const action = d.action;
  for (let attempt = 0; attempt < 2; attempt++) {
    const seq = await nextSeq(env);
    try {
      const batch = await env.DB.batch(opStatements(env, userId, v, action, seq, nowIso()));
      if ((batch[0]?.meta?.changes ?? 0) === 1) return okResult(v, action, seq);
      if (action === 'delete') {
        const fresh = await currentVersion(env, userId, v.entity, v.entityId);
        if (fresh.exists) return conflictResult(env, userId, v.entity, v.entityId, v.opId);
        return { op_id: v.opId, status: 'ok', deleted: true, already: true };
      }
      return conflictResult(env, userId, v.entity, v.entityId, v.opId); // 版本竞态 / 防御性冲突
    } catch (e) {
      const msg = String(e && e.message || e);
      if (msg.includes('change_log.seq')) continue; // 并发取到同一 seq，重取一次
      const dup = await originCollision(env, userId, v.opId, msg);
      if (dup) return dup;
      if (action === 'insert' && msg.includes('UNIQUE')) return conflictResult(env, userId, v.entity, v.entityId, v.opId); // 同 id 已被并发创建
      throw e;
    }
  }
  return { op_id: v.opId, status: 'retry', detail: 'seq collision' };
}

// 组批应用：实体互不相同的若干 op 合成一次 D1 batch（同事务顺序执行，changes() 守卫照常生效）。
// 返回 Map(下标 → 结果)。任何语句抛错都会让整批回滚并向上抛，由调用方退回逐 op 路径。
async function applyGroup(env, userId, items, seqBase) {
  const out = new Map();
  const stmts = [];
  const waits = [];
  const now = nowIso();
  let seq = seqBase;
  for (const it of items) {
    const d = decide(it.v, it.current);
    if (d.result) { out.set(it.i, d.result); continue; }
    if (d.conflict) { waits.push({ it, conflict: true }); continue; }
    const s = seq++;
    const pair = opStatements(env, userId, it.v, d.action, s, now);
    stmts.push(pair[0], pair[1]);
    waits.push({ it, action: d.action, seq: s, at: stmts.length - 2 });
  }
  const meta = stmts.length ? await env.DB.batch(stmts) : [];
  for (const w of waits) {
    const v = w.it.v;
    if (w.conflict) { out.set(w.it.i, await conflictResult(env, userId, v.entity, v.entityId, v.opId)); continue; }
    if ((meta[w.at]?.meta?.changes ?? 0) === 1) { out.set(w.it.i, okResult(v, w.action, w.seq)); continue; }
    if (w.action === 'delete') {
      const cur = await currentVersion(env, userId, v.entity, v.entityId);
      out.set(w.it.i, cur.exists
        ? await conflictResult(env, userId, v.entity, v.entityId, v.opId)
        : { op_id: v.opId, status: 'ok', deleted: true, already: true });
      continue;
    }
    out.set(w.it.i, await conflictResult(env, userId, v.entity, v.entityId, v.opId));
  }
  return out;
}

async function conflictResult(env, userId, entity, entityId, opId) {
  let server = null;
  if (entity === 'task') {
    const row = await env.DB.prepare(
      `SELECT title,notes,category,priority,project,has_deadline,start_at,due_at,soft_due,repeat_rule,
       is_done,done_at,reminded_at,created_at,subtasks,version FROM tasks WHERE id=?1 AND user_id=?2`
    ).bind(entityId, userId).first();
    if (row) {
      let subtasks = [];
      try { subtasks = JSON.parse(row.subtasks || '[]') || []; } catch { subtasks = []; }
      server = {
        version: row.version,
        data: {
          title: row.title, notes: row.notes, category: row.category, priority: row.priority, project: row.project,
          has_deadline: !!row.has_deadline, start_at: row.start_at, due_at: row.due_at, soft_due: row.soft_due,
          repeat_rule: row.repeat_rule, is_done: !!row.is_done, done_at: row.done_at, reminded_at: row.reminded_at,
          created_at: row.created_at, subtasks,
        },
      };
    }
  } else {
    const row = await env.DB.prepare('SELECT v, version FROM settings_kv WHERE user_id=?1 AND k=?2')
      .bind(userId, entityId).first();
    if (row) server = { version: row.version, data: row.v };
  }
  return { op_id: opId, status: 'conflict', server };
}

/* ---------------- change_log 压缩（保留期） ---------------- */

// 只删「已被同一实体的更新行取代、且超过保留期」的历史行。
// 每个实体的最新一行（upsert 或墓碑）永久保留，所以：
//   - 任意游标的增量拉取拿到的都是最终状态（多行按 seq 升序应用，末行即最新）；
//   - 墓碑不丢，长期离线的客户端仍能学到删除；
//   - 唯一失去的是「很久以前某次 op 的首次结果」的重放：那种 op 重放时按版本守卫走 conflict。
const COMPACT_SELECT_SQL = `SELECT o.seq FROM change_log AS o
  WHERE o.created_at < ?1
    AND EXISTS (SELECT 1 FROM change_log AS n
                 WHERE n.user_id = o.user_id AND n.entity = o.entity AND n.entity_id = o.entity_id AND n.seq > o.seq)`;

function logCompact(r) { console.log('[daybar] compact', JSON.stringify(r)); }
function logCompactError(e) { console.error('[daybar] compact failed', e && e.stack ? e.stack : String(e)); }

async function compactChangeLog(env) {
  const cutoff = new Date(Date.now() - COMPACT_KEEP_DAYS * 86400_000).toISOString();

  // 便宜的预检：没有超过保留期的行就直接返回（走 ix_change_created，代价 O(1)）。
  const old = await env.DB.prepare('SELECT seq FROM change_log WHERE created_at < ?1 LIMIT 1').bind(cutoff).first();
  if (!old) return { skipped: true };

  const rows = await env.DB.prepare(COMPACT_SELECT_SQL).bind(cutoff).all();
  const seqs = (rows.results || []).map(r => r.seq);
  let deleted = 0;
  for (let i = 0; i < seqs.length; i += BIND_CHUNK) {
    const part = seqs.slice(i, i + BIND_CHUNK);
    const marks = part.map((_, k) => '?' + (k + 1)).join(',');
    const res = await env.DB.prepare(`DELETE FROM change_log WHERE seq IN (${marks})`).bind(...part).run();
    deleted += Number(res?.meta?.changes ?? part.length);
  }
  return { cutoff, candidates: seqs.length, deleted };
}

// push 之后顺带检查（每个 isolate 最多 6 小时一次）；没有 ctx（如本地测试）时直接跳过。
let lastCompactCheck = 0;
function maybeCompact(env, ctx) {
  if (!ctx || typeof ctx.waitUntil !== 'function') return;
  const now = Date.now();
  if (now - lastCompactCheck < COMPACT_CHECK_INTERVAL_MS) return;
  lastCompactCheck = now;
  ctx.waitUntil(compactChangeLog(env).then(logCompact, logCompactError));
}
