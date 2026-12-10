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
 *
 * 同步协议要点：
 *   - 实体只有两种：task（含内嵌 subtasks 快照）、setting（按 key）。
 *   - change_log.seq 是全局单调游标；客户端按 user 过滤增量拉取。
 *   - push 的每个 op 携带 base_version（客户端已知的服务端版本；0/null = 新建）。
 *     服务端版本不匹配 → 返回 status=conflict + 服务器当前快照，绝不静默覆盖。
 *   - 幂等：op_id 在 change_log.origin 上有唯一索引；同一 op_id 重放直接返回首次结果。
 *   - 删除为墓碑：change_log 记 op=delete、payload=null；实体行物理删除。
 */

const PASSWORD_ITERATIONS = 20000; // PBKDF2-SHA256 迭代次数（免费层 CPU 限额内的稳妥值；付费层可提高到 100000）
const TOKEN_TTL = 90 * 24 * 3600;  // 登录 token 有效期（秒）
const MAX_OPS = 100;               // 单次 push 的最大 op 数
const PULL_LIMIT = 500;            // 单次 pull 返回的最大变更数
const MAX_BODY = 512 * 1024;       // 请求体上限（字节）

const te = new TextEncoder();
const td = new TextDecoder();

class HttpError extends Error {
  constructor(status, code, detail) { super(detail || code); this.status = status; this.code = code; this.detail = detail; }
}

export default {
  async fetch(request, env) {
    try {
      if (!env.DB) return json({ error: 'missing_binding', detail: 'D1 binding "DB" is not configured' }, 500);
      if (!env.JWT_SECRET || String(env.JWT_SECRET).length < 32)
        return json({ error: 'missing_secret', detail: 'JWT_SECRET (>= 32 chars) is not configured' }, 500);
      return await route(request, env);
    } catch (e) {
      if (e instanceof HttpError) return json({ error: e.code, detail: e.detail }, e.status);
      return json({ error: 'internal', detail: String(e && e.message || e) }, 500);
    }
  },
};

async function route(request, env) {
  const url = new URL(request.url);
  const path = (url.pathname || '/').replace(/\/+$/, '') || '/';
  const method = request.method.toUpperCase();

  if (path === '/health' && method === 'GET') return health(env);
  if (path === '/auth/register' && method === 'POST') return register(request, env);
  if (path === '/auth/login' && method === 'POST') return login(request, env);
  if (path === '/auth/me' && method === 'GET') return me(request, env);
  if (path === '/sync/pull' && method === 'GET') return pull(request, env, url);
  if (path === '/sync/push' && method === 'POST') return push(request, env);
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

function loginThrottled(email) {
  const rec = loginFails.get(email);
  return !!rec && rec.lockUntil > Date.now();
}

function recordLoginFail(email) {
  const rec = loginFails.get(email) || { count: 0, lockUntil: 0 };
  rec.count += 1;
  if (rec.count >= 10) { rec.lockUntil = Date.now() + 60_000; rec.count = 0; }
  loginFails.set(email, rec);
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
  const hash = await hashPassword(password, salt, PASSWORD_ITERATIONS);
  const stored = `pbkdf2$sha256$${PASSWORD_ITERATIONS}$${salt}$${hash}`;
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
    await hashPassword(password, randomHex(16), PASSWORD_ITERATIONS);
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

async function push(request, env) {
  const user = await requireAuth(request, env);
  if (!user) return json({ error: 'unauthorized' }, 401);

  const body = await readBody(request);
  const ops = body?.ops;
  if (!Array.isArray(ops) || ops.length === 0) return json({ error: 'bad_request', detail: 'ops must be a non-empty array' }, 400);
  if (ops.length > MAX_OPS) return json({ error: 'too_many_ops', max: MAX_OPS }, 400);

  // Phase 0：幂等重放（op_id 命中 change_log.origin 直接返回首次结果）
  const replay = new Map();
  const opIds = [];
  for (const op of ops) {
    if (typeof op?.op_id === 'string' && op.op_id.length <= 64 && opIds.length < MAX_OPS) opIds.push(op.op_id);
  }
  if (opIds.length) {
    const placeholders = opIds.map((_, i) => `?${i + 1}`).join(',');
    const rows = await env.DB.prepare(`SELECT origin, result FROM change_log WHERE origin IN (${placeholders})`)
      .bind(...opIds).all();
    for (const r of rows.results || []) replay.set(r.origin, r.result);
  }

  const results = [];
  for (const op of ops) {
    const opId = typeof op?.op_id === 'string' ? op.op_id : '';
    if (opId && replay.has(opId)) {
      let r;
      try { r = JSON.parse(replay.get(opId)); } catch { r = { op_id: opId, status: 'ok', replay: true }; }
      results.push(r);
      continue;
    }
    results.push(await applyOp(env, user.sub, op));
  }
  return json({ results });
}

/* ---------------- push 核心：单 op 应用 ---------------- */

function badOp(opId, field) { return { op_id: opId, status: 'invalid', detail: field }; }

async function applyOp(env, userId, op) {
  const opId = typeof op?.op_id === 'string' ? op.op_id.trim() : '';
  if (!opId || opId.length > 64) return badOp('', 'op_id');
  const entity = op.entity;
  if (entity !== 'task' && entity !== 'setting') return badOp(opId, 'entity');
  const entityId = typeof op.entity_id === 'string' ? op.entity_id.trim() : '';
  if (!entityId || entityId.length > 128) return badOp(opId, 'entity_id');
  const kind = op.kind;
  if (kind !== 'upsert' && kind !== 'delete') return badOp(opId, 'kind');
  let base = Number(op.base_version ?? 0);
  if (!Number.isInteger(base) || base < 0) base = 0;

  if (kind === 'delete') return applyDelete(env, userId, entity, entityId, base, opId);

  // upsert：规范化 payload
  const raw = (op.payload && typeof op.payload === 'object' && 'data' in op.payload) ? op.payload.data : op.payload;
  const norm = serializeEntity(entity, raw);
  if (norm.error) return { op_id: opId, status: 'invalid', detail: norm.error };
  const data = 'value' in norm ? norm.value : norm.value; // task 或 setting 的规范化结果

  const current = await currentVersion(env, userId, entity, entityId);
  if (current.exists) {
    if (!base || base !== current.version) return conflictResult(env, userId, entity, entityId, opId);
    return applyUpdate(env, userId, entity, entityId, base, data, opId);
  }
  if (base) return { op_id: opId, status: 'conflict', server: null }; // 客户端以为存在，服务器已删/从未有
  return applyInsert(env, userId, entity, entityId, data, opId);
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

async function nextSeq(env) {
  const r = await env.DB.prepare('SELECT COALESCE(MAX(seq), 0) + 1 AS n FROM change_log').first();
  return r.n;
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

async function applyInsert(env, userId, entity, entityId, data, opId) {
  for (let attempt = 0; attempt < 2; attempt++) {
    const next = await nextSeq(env);
    const now = nowIso();
    const payload = JSON.stringify({ version: next, data });
    const result = JSON.stringify({ op_id: opId, status: 'ok', version: next });
    try {
      let batch;
      if (entity === 'task') {
        batch = await env.DB.batch([
          env.DB.prepare(TASK_INSERT_SQL).bind(...taskInsertBind(entityId, userId, data, next, now)),
          env.DB.prepare(changeLogInsertSql()).bind(next, userId, entity, entityId, 'upsert', payload, opId, result, now),
        ]);
      } else {
        batch = await env.DB.batch([
          env.DB.prepare('INSERT INTO settings_kv(user_id,k,v,version,updated_at) VALUES(?1,?2,?3,?4,?5)')
            .bind(userId, entityId, data, next, now),
          env.DB.prepare(changeLogInsertSql()).bind(next, userId, entity, entityId, 'upsert', payload, opId, result, now),
        ]);
      }
      const changed = batch[0]?.meta?.changes ?? 0;
      if (changed === 1) return { op_id: opId, status: 'ok', version: next };
      // 理论上 VALUES 插入 changes 不可能为 0；防御性返回冲突
      return conflictResult(env, userId, entity, entityId, opId);
    } catch (e) {
      const msg = String(e && e.message || e);
      if (msg.includes('change_log.seq')) continue; // 并发取到同一 next，重算一次
      if (msg.includes('UNIQUE')) {
        // 同 id 已被并发创建 → 按冲突处理，返回服务器现状
        return conflictResult(env, userId, entity, entityId, opId);
      }
      throw e;
    }
  }
  return { op_id: opId, status: 'retry', detail: 'seq collision' };
}

async function applyUpdate(env, userId, entity, entityId, base, data, opId) {
  for (let attempt = 0; attempt < 2; attempt++) {
    const next = await nextSeq(env);
    const now = nowIso();
    const payload = JSON.stringify({ version: next, data });
    const result = JSON.stringify({ op_id: opId, status: 'ok', version: next });
    try {
      let batch;
      if (entity === 'task') {
        const bind = taskInsertBind(entityId, userId, data, next, now);
        bind.push(base); // ?20 = base version
        batch = await env.DB.batch([
          env.DB.prepare(TASK_UPDATE_SQL).bind(...bind),
          env.DB.prepare(changeLogInsertSql()).bind(next, userId, entity, entityId, 'upsert', payload, opId, result, now),
        ]);
      } else {
        batch = await env.DB.batch([
          env.DB.prepare('UPDATE settings_kv SET v=?3, version=?4, updated_at=?5 WHERE user_id=?1 AND k=?2 AND version=?6')
            .bind(userId, entityId, data, next, now, base),
          env.DB.prepare(changeLogInsertSql()).bind(next, userId, entity, entityId, 'upsert', payload, opId, result, now),
        ]);
      }
      const changed = batch[0]?.meta?.changes ?? 0;
      if (changed === 1) return { op_id: opId, status: 'ok', version: next };
      return conflictResult(env, userId, entity, entityId, opId); // 版本竞态
    } catch (e) {
      const msg = String(e && e.message || e);
      if (msg.includes('change_log.seq')) continue;
      throw e;
    }
  }
  return { op_id: opId, status: 'retry', detail: 'seq collision' };
}

async function applyDelete(env, userId, entity, entityId, base, opId) {
  if (!base) return { op_id: opId, status: 'ok', deleted: true, already: true }; // 从未同步过的实体，服务器无需操作
  for (let attempt = 0; attempt < 2; attempt++) {
    const next = await nextSeq(env);
    const now = nowIso();
    const result = JSON.stringify({ op_id: opId, status: 'ok', deleted: true, version: next });
    try {
      let batch;
      if (entity === 'task') {
        batch = await env.DB.batch([
          env.DB.prepare('DELETE FROM tasks WHERE id=?1 AND user_id=?2 AND version=?3').bind(entityId, userId, base),
          env.DB.prepare(changeLogInsertSql()).bind(next, userId, entity, entityId, 'delete', null, opId, result, now),
        ]);
      } else {
        batch = await env.DB.batch([
          env.DB.prepare('DELETE FROM settings_kv WHERE user_id=?1 AND k=?2 AND version=?3').bind(userId, entityId, base),
          env.DB.prepare(changeLogInsertSql()).bind(next, userId, entity, entityId, 'delete', null, opId, result, now),
        ]);
      }
      const changed = batch[0]?.meta?.changes ?? 0;
      if (changed === 1) return { op_id: opId, status: 'ok', deleted: true, version: next };
      // 0 行：版本不匹配（冲突）或早已删除（幂等成功）
      const cur = await currentVersion(env, userId, entity, entityId);
      if (cur.exists) return conflictResult(env, userId, entity, entityId, opId);
      return { op_id: opId, status: 'ok', deleted: true, already: true };
    } catch (e) {
      const msg = String(e && e.message || e);
      if (msg.includes('change_log.seq')) continue;
      throw e;
    }
  }
  return { op_id: opId, status: 'retry', detail: 'seq collision' };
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
