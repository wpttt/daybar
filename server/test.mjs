/**
 * DayBar 4.0 服务端本地集成测试 —— 直接运行真实的 server/daybar-api.js（不是重实现）。
 *
 * 原理：Worker 代码只依赖 Web 标准 API（Request/Response/crypto/btoa 等，Node 18+ 均内置）
 * 和 D1 绑定 env.DB。这里用 node:sqlite（Node >= 22.5 内置）提供一个 D1 兼容层：
 *   prepare(sql).bind(...).first() / .all() / .run() / env.DB.batch([...])
 * batch 按真实 D1 语义在同一事务中顺序执行（语句间 changes() 连续可见、整批原子回滚）。
 *
 * 运行：node server/test.mjs   （exit 0 = 全部通过）
 * 覆盖：健康检查、注册/登录/限流、JWT、幂等重放、游标增量拉取、
 *       乐观并发冲突（含“失败更新不写 change_log”不变量）、墓碑删除、
 *       settings 同步、用户隔离、跨用户写保护、DTO 规范化拒绝、
 *       组批写入与查询预算、整批回滚兜底、取号撞车兜底、跨用户 op_id 不泄露、
 *       https 强制与 HSTS、内部错误不外泄、注册限流、
 *       change_log 压缩（保留期：只删被取代的过期历史，最新行与墓碑保留）、
 *       PASSWORD_ITERATIONS 变量（合法值生效、非法值回落默认、老账号照常登录）。
 */

import { DatabaseSync } from 'node:sqlite';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));

/* ---- 加载真实 Worker 代码（data: URL 强制按 ESM 解析，不改部署面） ---- */
const workerCode = readFileSync(join(here, 'daybar-api.js'), 'utf8');
const worker = (await import('data:text/javascript;base64,' + Buffer.from(workerCode, 'utf8').toString('base64'))).default;

/* ---- D1 兼容层（node:sqlite） ---- */
function makeDb() {
  const db = new DatabaseSync(':memory:');
  db.exec(readFileSync(join(here, 'schema.sql'), 'utf8'));

  class Stmt {
    constructor(sql) { this.sql = sql; this.args = undefined; }
    bind(...args) { this.args = args; return this; }
    #exec(fn) {
      const st = db.prepare(this.sql);
      return fn(st, ...(this.args ?? []));
    }
    async first() { return this.#exec((st, ...a) => st.get(...a) ?? null); }
    async all() { return { results: this.#exec((st, ...a) => st.all(...a)) }; }
    async run() {
      const r = this.#exec((st, ...a) => st.run(...a));
      return { success: true, meta: { changes: r.changes, last_row_id: r.lastInsertRowid } };
    }
  }

  return {
    prepare(sql) { return new Stmt(sql); },
    async batch(statements) {
      db.exec('BEGIN IMMEDIATE');
      try {
        const out = [];
        for (const st of statements) out.push(await st.run());
        db.exec('COMMIT');
        return out;
      } catch (e) {
        db.exec('ROLLBACK');
        throw e;
      }
    },
    _raw: db,
  };
}

/* ---- 断言 ---- */
let passed = 0, failed = 0;
function check(name, cond, extra = '') {
  if (cond) { passed++; console.log(`  ok  ${name}`); }
  else { failed++; console.log(`FAIL  ${name}${extra ? '  [' + extra + ']' : ''}`); }
}

/* ---- 请求助手 ---- */
const env = {
  DB: makeDb(),
  JWT_SECRET: '4f9a'.repeat(16),
  INVITE_CODE: 'invite-1',
  ALLOW_HTTP: '1', // 测试走 http://daybar.test；生产不设此变量（明文 http 会 308 跳 https）
};

async function req(method, path, { body, token } = {}) {
  const headers = {};
  if (body !== undefined) headers['content-type'] = 'application/json';
  if (token) headers['authorization'] = `Bearer ${token}`;
  const r = await worker.fetch(new Request(`http://daybar.test${path}`, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
  }), env);
  let j = null;
  try { j = await r.json(); } catch { /* 非 JSON */ }
  return { status: r.status, json: j };
}

const raw = (sql, ...args) => env.DB._raw.prepare(sql).get(...args);

/* ================= 1. 健康检查 ================= */
{
  const r = await req('GET', '/health');
  check('health 200', r.status === 200);
  check('health ok+db', r.json?.ok === true && r.json?.db === true);
}

/* ================= 2. 注册与登录 ================= */
let alice = null, aliceToken = null;
{
  const noInvite = await req('POST', '/auth/register', { body: { email: 'alice@t.local', password: 'password123' } });
  check('注册缺邀请码 → 403 invalid_invite', noInvite.status === 403 && noInvite.json?.error === 'invalid_invite');

  const badEmail = await req('POST', '/auth/register', { body: { email: 'not-an-email', password: 'password123', invite_code: 'invite-1' } });
  check('坏邮箱 → 400 bad_email', badEmail.status === 400 && badEmail.json?.error === 'bad_email');

  const badPw = await req('POST', '/auth/register', { body: { email: 'alice@t.local', password: 'short', invite_code: 'invite-1' } });
  check('短密码 → 400 bad_password', badPw.status === 400 && badPw.json?.error === 'bad_password');

  const r = await req('POST', '/auth/register', { body: { email: 'alice@t.local', password: 'password123', display_name: 'Alice', invite_code: 'invite-1' } });
  check('注册成功 → 200 带 token', r.status === 200 && typeof r.json?.token === 'string' && !!r.json?.user_id);
  alice = r.json; aliceToken = alice.token;
  check('token 有效期 > 现在', typeof alice.expires_at === 'number' && alice.expires_at > Date.now() / 1000);

  const stored = raw('SELECT password_hash FROM users WHERE email = ?1', 'alice@t.local');
  check('密码存储为 pbkdf2 格式', /^pbkdf2\$sha256\$20000\$[0-9a-f]{32}\$[0-9a-f]{64}$/.test(stored?.password_hash ?? ''), stored?.password_hash?.slice(0, 30));

  const dup = await req('POST', '/auth/register', { body: { email: 'alice@t.local', password: 'password123', invite_code: 'invite-1' } });
  check('重复注册 → 409 email_taken', dup.status === 409 && dup.json?.error === 'email_taken');

  const wrong = await req('POST', '/auth/login', { body: { email: 'alice@t.local', password: 'wrong-pass-1' } });
  check('错密码登录 → 401', wrong.status === 401 && wrong.json?.error === 'invalid_credentials');

  const login = await req('POST', '/auth/login', { body: { email: 'alice@t.local', password: 'password123' } });
  check('正确登录 → 200 token', login.status === 200 && typeof login.json?.token === 'string');
  check('登录返回同 user_id', login.json?.user_id === alice.user_id);

  const meBad = await req('GET', '/auth/me', { token: 'garbage.token.value' });
  check('伪造 token → 401', meBad.status === 401);
  const me = await req('GET', '/auth/me', { token: aliceToken });
  check('me 返回当前用户', me.status === 200 && me.json?.user_id === alice.user_id && me.json?.email === 'alice@t.local');

  // JWT payload 里 sub 必须 = user_id（跨用户越权的根防线）
  const payload = JSON.parse(Buffer.from(aliceToken.split('.')[1], 'base64url').toString('utf8'));
  check('JWT sub = user_id', payload.sub === alice.user_id);
}

/* ================= 3. 任务 push/pull 协议 ================= */
const T1 = 'a1'.repeat(16); // 客户端生成的 32 hex id
{
  const noAuth = await req('POST', '/sync/push', { body: { ops: [] } });
  check('push 未认证 → 401', noAuth.status === 401);

  const task = {
    title: '中文标题 with english', notes: '备注', category: '工作', priority: 3,
    project: 'DayBar', has_deadline: true, start_at: '2026-12-10T09:00:00Z',
    due_at: '2026-12-11T18:00:00Z', soft_due: null, repeat_rule: null,
    is_done: false, done_at: null, reminded_at: null, created_at: '2026-12-09T08:00:00Z',
    subtasks: [{ uid: 's1'.repeat(16), title: '子任务', is_done: true, done_at: '2026-12-09T10:00:00Z' }],
  };
  const push = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t1-a', entity: 'task', entity_id: T1, kind: 'upsert', base_version: 0, payload: task }] } });
  check('新建任务 → ok version 1', push.status === 200 && push.json?.results?.[0]?.status === 'ok' && push.json.results[0].version === 1);

  const pull = await req('GET', '/sync/pull?cursor=0', { token: aliceToken });
  const ch = pull.json?.changes ?? [];
  check('pull cursor=0 返回 1 条变更', pull.status === 200 && ch.length === 1);
  check('变更字段齐全', ch[0]?.seq === 1 && ch[0]?.entity === 'task' && ch[0]?.entity_id === T1
    && ch[0]?.op === 'upsert' && ch[0]?.origin === 'op-t1-a');
  check('payload 版本与数据往返', ch[0]?.payload?.version === 1 && ch[0]?.payload?.data?.title === task.title
    && ch[0]?.payload?.data?.priority === 3 && ch[0]?.payload?.data?.notes === '备注');
  check('子任务快照往返', ch[0]?.payload?.data?.subtasks?.[0]?.uid === task.subtasks[0].uid
    && ch[0]?.payload?.data?.subtasks?.[0]?.title === '子任务'
    && ch[0]?.payload?.data?.subtasks?.[0]?.is_done === true);
  check('游标与 final 标记', pull.json?.cursor === 1 && pull.json?.final === true);

  /* ---- 幂等重放 ---- */
  const logBefore = raw('SELECT COUNT(*) c FROM change_log').c;
  const replay = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t1-a', entity: 'task', entity_id: T1, kind: 'upsert', base_version: 0, payload: task }] } });
  check('同 op_id 重放 → 首次结果', replay.json?.results?.[0]?.status === 'ok' && replay.json?.results[0]?.version === 1);
  check('重放不新增 change_log', raw('SELECT COUNT(*) c FROM change_log').c === logBefore);

  /* ---- 正常更新（base 匹配） ---- */
  const upd = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t1-b', entity: 'task', entity_id: T1, kind: 'upsert', base_version: 1, payload: { ...task, title: 'v2 标题' } }] } });
  check('base 匹配更新 → ok version 2', upd.json?.results?.[0]?.status === 'ok' && upd.json.results[0].version === 2);

  const pull2 = await req('GET', '/sync/pull?cursor=1', { token: aliceToken });
  const ch2 = pull2.json?.changes ?? [];
  check('cursor=1 只返回新变更', ch2.length === 1 && ch2[0]?.seq === 2 && ch2[0]?.payload?.data?.title === 'v2 标题');

  /* ---- 乐观并发冲突（stale base） ---- */
  const stale = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t1-c', entity: 'task', entity_id: T1, kind: 'upsert', base_version: 1, payload: { ...task, title: 'stale' } }] } });
  check('过期 base → conflict + 服务器快照', stale.json?.results?.[0]?.status === 'conflict'
    && stale.json.results[0]?.server?.version === 2 && stale.json.results[0]?.server?.data?.title === 'v2 标题');
  check('失败更新不写 change_log（changes() 守卫）', raw('SELECT COUNT(*) c FROM change_log WHERE entity_id = ?1 AND op = ?2', T1, 'upsert').c === 2);
  check('失败 op 不占游标', raw('SELECT COUNT(*) c FROM change_log').c === 2);
}

/* ================= 4. 用户隔离与跨用户写保护 ================= */
const T2 = 'b2'.repeat(16);
{
  const bob = await req('POST', '/auth/register', { body: { email: 'bob@t.local', password: 'password123', invite_code: 'invite-1' } });
  const bobToken = bob.json?.token;

  const bobPull = await req('GET', '/sync/pull?cursor=0', { token: bobToken });
  check('新用户 pull 看不到他人数据', bobPull.status === 200 && bobPull.json?.changes?.length === 0);

  // Alice 先建 T2
  await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t2-a', entity: 'task', entity_id: T2, kind: 'upsert', base_version: 0, payload: { title: 'alice 私有' } }] } });

  // Bob 试图用相同 entity_id 新建（tasks.id 全局主键 → UNIQUE → 冲突路径）
  const cross = await req('POST', '/sync/push', { token: bobToken, body: { ops: [{ op_id: 'op-bob-1', entity: 'task', entity_id: T2, kind: 'upsert', base_version: 0, payload: { title: 'bob 篡改' } }] } });
  check('跨用户同 id 写入 → conflict 且无服务器快照', cross.json?.results?.[0]?.status === 'conflict' && cross.json?.results[0]?.server === null);
  const t2row = raw('SELECT user_id, title, version FROM tasks WHERE id = ?1', T2);
  check('原任务未被篡改', t2row?.user_id === alice.user_id && t2row?.title === 'alice 私有' && t2row?.version === 3);
  const bobPull2 = await req('GET', '/sync/pull?cursor=0', { token: bobToken });
  check('bob 拉不到 T2 的任何变更', (bobPull2.json?.changes ?? []).every(c => c.entity_id !== T2));
}

/* ================= 5. 墓碑删除 ================= */
{
  const del = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t1-d', entity: 'task', entity_id: T1, kind: 'delete', base_version: 2 }] } });
  check('删除 → ok + 实体行消失', del.json?.results?.[0]?.status === 'ok' && del.json?.results[0]?.deleted === true
    && raw('SELECT COUNT(*) c FROM tasks WHERE id = ?1', T1).c === 0);

  const pull = await req('GET', '/sync/pull?cursor=2', { token: aliceToken });
  const last = (pull.json?.changes ?? []).at(-1);
  check('pull 返回墓碑（payload=null）', last?.entity_id === T1 && last?.op === 'delete' && last?.payload === null);

  const again = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-t1-e', entity: 'task', entity_id: T1, kind: 'delete', base_version: 2 }] } });
  check('重复删除 → ok already=true', again.json?.results?.[0]?.status === 'ok' && again.json?.results[0]?.already === true);
}

/* ================= 6. settings 同步 ================= */
{
  // 注意：version 全局单调（= change_log.seq），T1 的删除墓碑也占号。
  // 此前 alice 名下成功 op 数 = 3（t1-a, t1-b, t1-d 删除）→ setting 新建版本应为 4。
  const up = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-set-a', entity: 'setting', entity_id: 'ui.font_scale', kind: 'upsert', base_version: 0, payload: '1.25' }] } });
  const upV = up.json?.results?.[0]?.version;
  check('setting 新建 → ok', up.json?.results?.[0]?.status === 'ok' && upV === raw('SELECT version FROM settings_kv WHERE k=?1', 'ui.font_scale').version);

  const upd = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-set-b', entity: 'setting', entity_id: 'ui.font_scale', kind: 'upsert', base_version: upV, payload: '1.5' }] } });
  const updV = upd.json?.results?.[0]?.version;
  check('setting 更新 → ok 版本+1', upd.json?.results?.[0]?.status === 'ok' && updV === upV + 1
    && raw('SELECT v FROM settings_kv WHERE k=?1', 'ui.font_scale').v === '1.5');

  const stale = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-set-c', entity: 'setting', entity_id: 'ui.font_scale', kind: 'upsert', base_version: upV, payload: '9' }] } });
  check('setting 过期 base → conflict server 快照', stale.json?.results?.[0]?.status === 'conflict' && stale.json?.results?.[0]?.server?.version === updV && stale.json?.results?.[0]?.server?.data === '1.5');
}

/* ================= 7. 输入校验 ================= */
{
  const longTitle = 'x'.repeat(1001);
  const bad = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-bad-1', entity: 'task', entity_id: 'c3'.repeat(16), kind: 'upsert', base_version: 0, payload: { title: longTitle } }] } });
  check('超长标题 → invalid title', bad.json?.results?.[0]?.status === 'invalid' && bad.json?.results[0]?.detail === 'title');

  const badEntity = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-bad-2', entity: 'calendar', entity_id: 'x', kind: 'upsert', base_version: 0, payload: { title: 't' } }] } });
  check('未知实体 → invalid entity', badEntity.json?.results?.[0]?.detail === 'entity');

  const manySubs = { title: 't', subtasks: Array.from({ length: 501 }, () => ({ title: 's' })) };
  const badSubs = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [{ op_id: 'op-bad-3', entity: 'task', entity_id: 'd4'.repeat(16), kind: 'upsert', base_version: 0, payload: manySubs }] } });
  check('子任务 >500 → invalid subtasks', badSubs.json?.results?.[0]?.detail === 'subtasks');

  const badBody = await req('POST', '/auth/register', { body: {} }); // 用非法 JSON 走不到；改测 ops 形状
  const emptyOps = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [] } });
  check('空 ops → 400', emptyOps.status === 400 && emptyOps.json?.error === 'bad_request');

  const ops101 = Array.from({ length: 101 }, (_, i) => ({ op_id: `op-x-${i}`, entity: 'setting', entity_id: `k${i}`, kind: 'upsert', base_version: 0, payload: 'v' }));
  const tooMany = await req('POST', '/sync/push', { token: aliceToken, body: { ops: ops101 } });
  check('ops > 100 → 400 too_many_ops', tooMany.status === 400 && tooMany.json?.error === 'too_many_ops');

  const notFound = await req('GET', '/no/such/route', { token: aliceToken });
  check('未知路由 → 404', notFound.status === 404);
}

/* ================= 8. 登录限流（最后跑，会锁邮箱 60s） ================= */
{
  await req('POST', '/auth/register', { body: { email: 'throttle@t.local', password: 'password123', invite_code: 'invite-1' } });
  for (let i = 0; i < 10; i++) {
    await req('POST', '/auth/login', { body: { email: 'throttle@t.local', password: 'wrong-pass-1' } });
  }
  const locked = await req('POST', '/auth/login', { body: { email: 'throttle@t.local', password: 'password123' } });
  check('连续失败后正确密码也 429（防爆破）', locked.status === 429 && locked.json?.error === 'too_many_attempts');
}

/* ================= 9. 组批写入、查询预算与 op_id 隔离 ================= */
function countQueries(db) {
  const origPrepare = db.prepare.bind(db);
  const origBatch = db.batch.bind(db);
  let n = 0, inBatch = false;
  db.prepare = (sql) => {
    const st = origPrepare(sql);
    for (const m of ['first', 'all', 'run']) {
      const f = st[m].bind(st);
      st[m] = async (...a) => { if (!inBatch) n++; return f(...a); };
    }
    return st;
  };
  db.batch = async (stmts) => { n++; inBatch = true; try { return await origBatch(stmts); } finally { inBatch = false; } };
  return () => { db.prepare = origPrepare; db.batch = origBatch; return n; };
}

async function newUser(email) {
  const r = await req('POST', '/auth/register', { body: { email, password: 'password123', invite_code: 'invite-1' } });
  return { id: r.json?.user_id, token: r.json?.token };
}

{
  /* ---- 9.1 50 个 op：全部成功、版本连续、查询数落在预算内 ---- */
  const carol = await newUser('carol@t.local');
  const ops = Array.from({ length: 50 }, (_, i) => ({
    op_id: `carol-op-${i}`,
    entity: i % 2 ? 'setting' : 'task',
    entity_id: i % 2 ? `carol.k${i}` : ('c' + String(i).padStart(2, '0')).repeat(16),
    kind: 'upsert', base_version: 0,
    payload: i % 2 ? `v${i}` : { title: `任务 ${i}` },
  }));
  const stop = countQueries(env.DB);
  const r = await req('POST', '/sync/push', { token: carol.token, body: { ops } });
  const queries = stop();
  check('50 个 op 全部 ok', r.status === 200 && r.json?.results?.length === 50 && r.json.results.every(x => x.status === 'ok'));
  const vs = r.json?.results?.map(x => x.version) ?? [];
  check('版本连续且唯一', vs.length === 50 && new Set(vs).size === 50 && vs.every((v, i) => i === 0 || v === vs[i - 1] + 1));
  check(`50 个 op 查询数 ≤ 20（实测 ${queries}）`, queries <= 20);
  check('落库行数正确', raw('SELECT COUNT(*) c FROM tasks WHERE user_id=?1', carol.id).c === 25
    && raw('SELECT COUNT(*) c FROM settings_kv WHERE user_id=?1', carol.id).c === 25);
  check('change_log 版本与 seq 一致', raw(
    `SELECT COUNT(*) c FROM change_log WHERE user_id=?1 AND payload IS NOT NULL AND json_extract(payload, '$.version') != seq`,
    carol.id).c === 0);
  check('change_log 与实体行数一致（无孤儿日志）', raw('SELECT COUNT(*) c FROM change_log WHERE user_id=?1', carol.id).c === 50);
}

{
  /* ---- 9.2 跨用户复用 op_id：不得返回他人的首次结果 ---- */
  const dave = await newUser('dave@t.local');
  const mine = await req('POST', '/sync/push', { token: aliceToken, body: { ops: [
    { op_id: 'shared-op-id', entity: 'setting', entity_id: 'alice.secret', kind: 'upsert', base_version: 0, payload: 'alice-only' },
  ] } });
  check('alice 写入成功', mine.json?.results?.[0]?.status === 'ok');

  const leak = await req('POST', '/sync/push', { token: dave.token, body: { ops: [
    { op_id: 'shared-op-id', entity: 'setting', entity_id: 'dave.key', kind: 'upsert', base_version: 0, payload: 'dave-value' },
  ] } });
  const res = leak.json?.results?.[0];
  check('跨用户复用 op_id → conflict 且无服务器快照', res?.status === 'conflict' && res?.server === null && res?.detail === 'op_id_collision');
  check('响应里没有 alice 的值', !JSON.stringify(leak.json ?? {}).includes('alice-only'));
  check('dave 的写入未落库', raw('SELECT COUNT(*) c FROM settings_kv WHERE user_id=?1 AND k=?2', dave.id, 'dave.key').c === 0);
  check('alice 的值未被改动', raw('SELECT v FROM settings_kv WHERE user_id=?1 AND k=?2', alice.user_id, 'alice.secret').v === 'alice-only');
}

{
  /* ---- 9.3 组批整批回滚 → 兜底逐 op：冲突的仍冲突，同批其他 op 仍成功 ---- */
  const erin = await newUser('erin@t.local');
  const r = await req('POST', '/sync/push', { token: erin.token, body: { ops: [
    { op_id: 'erin-a', entity: 'task', entity_id: T2, kind: 'upsert', base_version: 0, payload: { title: '越权' } }, // T2 属于 alice → tasks.id UNIQUE
    { op_id: 'erin-b', entity: 'setting', entity_id: 'erin.k', kind: 'upsert', base_version: 0, payload: 'ok' },
  ] } });
  check('回滚兜底：越权 op → conflict 且无快照', r.json?.results?.[0]?.status === 'conflict' && r.json?.results?.[0]?.server === null);
  check('回滚兜底：同批另一 op 仍成功', r.json?.results?.[1]?.status === 'ok');
  check('alice 的 T2 未被篡改', raw('SELECT title, user_id FROM tasks WHERE id=?1', T2).title === 'alice 私有');
  check('erin 的 setting 已落库', raw('SELECT v FROM settings_kv WHERE user_id=?1 AND k=?2', erin.id, 'erin.k').v === 'ok');
}

{
  /* ---- 9.4 取号撞车（注入一次 change_log.seq 冲突）→ 兜底后全部成功 ---- */
  const frank = await newUser('frank@t.local');
  const origBatch = env.DB.batch.bind(env.DB);
  let injected = false;
  env.DB.batch = async (stmts) => {
    if (!injected && stmts.length > 2) { injected = true; throw new Error('UNIQUE constraint failed: change_log.seq'); }
    return origBatch(stmts);
  };
  const r = await req('POST', '/sync/push', { token: frank.token, body: { ops: [
    { op_id: 'frank-a', entity: 'setting', entity_id: 'frank.a', kind: 'upsert', base_version: 0, payload: '1' },
    { op_id: 'frank-b', entity: 'setting', entity_id: 'frank.b', kind: 'upsert', base_version: 0, payload: '2' },
    { op_id: 'frank-c', entity: 'task', entity_id: 'f1'.repeat(16), kind: 'upsert', base_version: 0, payload: { title: 'frank' } },
  ] } });
  env.DB.batch = origBatch;
  check('撞车兜底：三个 op 全部 ok', injected && r.json?.results?.length === 3 && r.json.results.every(x => x.status === 'ok'));
  check('撞车兜底：版本仍唯一', new Set((r.json?.results ?? []).map(x => x.version)).size === 3);
}

{
  /* ---- 9.5 同一实体的多个 op：必须按原顺序逐个应用 ---- */
  const grace = await newUser('grace@t.local');
  const predicted = raw('SELECT COALESCE(MAX(seq),0)+1 n FROM change_log').n;
  const r = await req('POST', '/sync/push', { token: grace.token, body: { ops: [
    { op_id: 'grace-1', entity: 'setting', entity_id: 'grace.k', kind: 'upsert', base_version: 0, payload: 'first' },
    { op_id: 'grace-2', entity: 'setting', entity_id: 'grace.k', kind: 'upsert', base_version: predicted, payload: 'second' },
  ] } });
  check('同实体两个 op 依次成功', r.json?.results?.[0]?.status === 'ok' && r.json?.results?.[1]?.status === 'ok'
    && r.json.results[1].version === predicted + 1);
  check('最终值为后一个 op', raw('SELECT v FROM settings_kv WHERE user_id=?1 AND k=?2', grace.id, 'grace.k').v === 'second');
}

/* ================= 10. 安全加固：https 强制、内部错误不外泄、注册限流 ================= */
{
  /* ---- 10.1 明文 http → 308 跳 https；localhost 放行；https 带 HSTS ---- */
  const strict = { DB: env.DB, JWT_SECRET: env.JWT_SECRET, INVITE_CODE: env.INVITE_CODE }; // 不带 ALLOW_HTTP
  const plain = await worker.fetch(new Request('http://daybar.test/health'), strict);
  check('明文 http → 308 跳 https', plain.status === 308 && plain.headers.get('location') === 'https://daybar.test/health');

  const post = await worker.fetch(new Request('http://daybar.test/auth/login', {
    method: 'POST', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ email: 'x@t.local', password: 'password123' }),
  }), strict);
  check('POST 也 308 跳转（保留方法与请求体）', post.status === 308);

  const dev = await worker.fetch(new Request('http://localhost/health'), strict);
  check('本机 http 放行（wrangler dev）', dev.status === 200);

  const secure = await worker.fetch(new Request('https://daybar.test/health'), strict);
  check('https 正常 200', secure.status === 200);
  check('https 响应带 HSTS', (secure.headers.get('strict-transport-security') || '').includes('max-age=31536000'));
}

{
  /* ---- 10.2 内部错误：响应只有 internal，细节只进服务端日志 ---- */
  const broken = {
    DB: { prepare() { throw new Error('SQLITE_ERROR: no such table: users at /srv/secret/daybar.db'); } },
    JWT_SECRET: env.JWT_SECRET,
    INVITE_CODE: 'invite-1',
  };
  const origError = console.error;
  let logged = '';
  console.error = (...a) => { logged += a.map(String).join(' ') + '\n'; };
  let r;
  try {
    r = await worker.fetch(new Request('https://daybar.test/auth/login', {
      method: 'POST', headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ email: 'alice@t.local', password: 'password123' }),
    }), broken);
  } finally {
    console.error = origError;
  }
  const j = await r.json().catch(() => null);
  check('内部错误 → 500 internal', r.status === 500 && j?.error === 'internal');
  check('响应不含 SQL / 路径细节', !JSON.stringify(j ?? {}).includes('no such table') && !JSON.stringify(j ?? {}).includes('secret'));
  check('细节写进服务端日志', logged.includes('no such table'));
}

{
  /* ---- 10.3 注册限流：同一来源 IP 10 分钟内超过 20 次 → 429 ---- */
  const flood = async (ip, email) => worker.fetch(new Request('https://daybar.test/auth/register', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'CF-Connecting-IP': ip },
    body: JSON.stringify({ email, password: 'password123', invite_code: 'invite-1' }),
  }), env);

  let firstThrottled = 0;
  let last = null;
  for (let i = 1; i <= 22; i++) {
    last = await flood('10.9.9.9', `flood${i}@t.local`);
    if (last.status === 429 && !firstThrottled) firstThrottled = i;
  }
  check('注册限流：前 20 次放行，第 21 次起拦截', firstThrottled === 21, `首次 429 在第 ${firstThrottled} 次`);
  check('注册限流：超限返回 too_many_attempts', last.status === 429 && (await last.json())?.error === 'too_many_attempts');

  const other = await flood('10.9.9.10', 'other-ip@t.local');
  check('其他 IP 不受影响', other.status === 200);
}

/* ================= 11. change_log 压缩（保留期）与 PBKDF2 迭代数 ================= */
{
  /* ---- 11.1 只删「已被取代且超过保留期」的历史行；最新行与墓碑保留 ---- */
  const reg = await worker.fetch(new Request('http://daybar.test/auth/register', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'CF-Connecting-IP': '10.11.11.11' },
    body: JSON.stringify({ email: 'ivan@t.local', password: 'password123', invite_code: 'invite-1' }),
  }), env);
  const regJson = await reg.json();
  const ivan = { id: regJson.user_id, token: regJson.token };

  const pushOps = async (ops) => (await req('POST', '/sync/push', { token: ivan.token, body: { ops } })).json?.results ?? [];
  const r1 = await pushOps([
    { op_id: 'ivan-k1', entity: 'setting', entity_id: 'ivan.k', kind: 'upsert', base_version: 0, payload: 'v1' },
    { op_id: 'ivan-old1', entity: 'setting', entity_id: 'ivan.old', kind: 'upsert', base_version: 0, payload: 'x1' },
    { op_id: 'ivan-t1', entity: 'task', entity_id: 'i1'.repeat(16), kind: 'upsert', base_version: 0, payload: { title: '压缩测试' } },
  ]);
  const vK1 = r1[0].version, vOld1 = r1[1].version, vT1 = r1[2].version;
  const vK2 = (await pushOps([
    { op_id: 'ivan-k2', entity: 'setting', entity_id: 'ivan.k', kind: 'upsert', base_version: vK1, payload: 'v2' },
  ]))[0].version;
  const vOld2 = (await pushOps([
    { op_id: 'ivan-old2', entity: 'setting', entity_id: 'ivan.old', kind: 'delete', base_version: vOld1 },
  ]))[0].version;

  // 把三行改老：k1（已被 k2 取代）、old1（已被墓碑取代）、t1（没有被取代）
  const oldIso = new Date(Date.now() - 40 * 86400_000).toISOString();
  env.DB._raw.prepare('UPDATE change_log SET created_at = ?1 WHERE seq IN (?2, ?3, ?4)').run(oldIso, vK1, vOld1, vT1);
  const before = raw('SELECT COUNT(*) c FROM change_log WHERE user_id = ?1', ivan.id).c;
  const aliceBefore = raw('SELECT COUNT(*) c FROM change_log WHERE user_id = ?1', alice.user_id).c;

  // 带 ctx 的 push：响应之后在后台跑一次压缩
  const pending = [];
  const trig = await worker.fetch(new Request('http://daybar.test/sync/push', {
    method: 'POST',
    headers: { 'content-type': 'application/json', authorization: `Bearer ${ivan.token}` },
    body: JSON.stringify({ ops: [{ op_id: 'ivan-k3', entity: 'setting', entity_id: 'ivan.k3', kind: 'upsert', base_version: 0, payload: 'trigger' }] }),
  }), env, { waitUntil: (p) => pending.push(p) });
  check('触发 push 成功', trig.status === 200);
  check('push 之后登记了后台压缩任务', pending.length === 1);
  await Promise.all(pending);

  const after = raw('SELECT COUNT(*) c FROM change_log WHERE user_id = ?1', ivan.id).c;
  const has = (seq) => raw('SELECT COUNT(*) c FROM change_log WHERE seq = ?1', seq).c === 1;
  check('只删掉 2 行被取代的过期历史（k1、old1）', before + 1 - after === 2, `before=${before} after=${after}`);
  check('被取代的过期行已删（k1、old1）', !has(vK1) && !has(vOld1));
  check('最新行保留（ivan.k = v2）', has(vK2));
  check('墓碑保留（ivan.old 的 delete）', raw('SELECT op FROM change_log WHERE seq = ?1', vOld2).op === 'delete');
  check('未被取代的旧行保留（task 首行）', has(vT1));
  check('其他用户不受影响', raw('SELECT COUNT(*) c FROM change_log WHERE user_id = ?1', alice.user_id).c === aliceBefore);

  const p = await req('GET', `/sync/pull?cursor=${vK1 - 1}`, { token: ivan.token });
  const k = (p.json?.changes ?? []).find(c => c.entity_id === 'ivan.k');
  const tomb = (p.json?.changes ?? []).find(c => c.entity_id === 'ivan.old');
  check('旧游标拉取拿到最终状态（v2）', k?.seq === vK2 && k?.payload?.data === 'v2');
  check('旧游标拉取仍能看到墓碑', tomb?.op === 'delete' && tomb?.seq === vOld2);

  /* ---- 11.2 Cron（scheduled）入口 + 6 小时内不重复压缩 ---- */
  const vK4 = (await pushOps([
    { op_id: 'ivan-k4', entity: 'setting', entity_id: 'ivan.k', kind: 'upsert', base_version: vK2, payload: 'v4' },
  ]))[0].version;
  env.DB._raw.prepare('UPDATE change_log SET created_at = ?1 WHERE seq = ?2').run(oldIso, vK2);
  const done = [];
  await worker.scheduled({}, env, { waitUntil: (p) => done.push(p) });
  check('scheduled 登记了压缩任务', done.length === 1);
  await Promise.all(done);
  check('scheduled 删掉过期的 v2、保留最新 v4', !has(vK2) && has(vK4));

  const pending2 = [];
  await worker.fetch(new Request('http://daybar.test/sync/push', {
    method: 'POST',
    headers: { 'content-type': 'application/json', authorization: `Bearer ${ivan.token}` },
    body: JSON.stringify({ ops: [{ op_id: 'ivan-k5', entity: 'setting', entity_id: 'ivan.k5', kind: 'upsert', base_version: 0, payload: 'x' }] }),
  }), env, { waitUntil: (p) => pending2.push(p) });
  check('6 小时内不重复压缩', pending2.length === 0);

  /* ---- 11.3 PASSWORD_ITERATIONS：合法值生效、非法值回落默认、老账号照常登录 ---- */
  const reg2 = await worker.fetch(new Request('http://daybar.test/auth/register', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'CF-Connecting-IP': '10.11.11.12' },
    body: JSON.stringify({ email: 'jane@t.local', password: 'password123', invite_code: 'invite-1' }),
  }), { ...env, PASSWORD_ITERATIONS: '100000' });
  const janeHash = raw('SELECT password_hash FROM users WHERE email = ?1', 'jane@t.local').password_hash;
  check('PASSWORD_ITERATIONS=100000 → 注册成功并按 100000 存储',
    reg2.status === 200 && /^pbkdf2\$sha256\$100000\$[0-9a-f]{32}\$[0-9a-f]{64}$/.test(janeHash ?? ''), janeHash?.slice(0, 30));
  const janeLogin = await req('POST', '/auth/login', { body: { email: 'jane@t.local', password: 'password123' } });
  check('100000 次迭代的账号能登录', janeLogin.status === 200 && typeof janeLogin.json?.token === 'string');

  const reg3 = await worker.fetch(new Request('http://daybar.test/auth/register', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'CF-Connecting-IP': '10.11.11.13' },
    body: JSON.stringify({ email: 'jack@t.local', password: 'password123', invite_code: 'invite-1' }),
  }), { ...env, PASSWORD_ITERATIONS: 'abc' });
  const jackHash = raw('SELECT password_hash FROM users WHERE email = ?1', 'jack@t.local').password_hash;
  check('非法 PASSWORD_ITERATIONS 回落 20000', reg3.status === 200 && /^pbkdf2\$sha256\$20000\$/.test(jackHash ?? ''));

  const ivanLogin = await req('POST', '/auth/login', { body: { email: 'ivan@t.local', password: 'password123' } });
  check('老账号（20000 次迭代）不受影响', ivanLogin.status === 200 && typeof ivanLogin.json?.token === 'string');
}

/* ================= 汇总 ================= */
console.log(`\n${passed} passed, ${failed} failed`);
process.exit(failed ? 1 : 0);
