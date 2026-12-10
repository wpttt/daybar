/**
 * DayBar 4.0 线上验收脚本 —— 对已部署的 https://api.wpthere.top 跑完整冒烟。
 * 用法：node server/accept.mjs [invite_code]
 *   invite_code：DEPLOY.md 里设置的 INVITE_CODE（若未设置可省略）
 * 全部通过 exit 0；任何失败 exit 1 并打印原因。
 */

const BASE = 'https://api.wpthere.top';
const INVITE = process.argv[2] || '';
const rnd = Math.random().toString(36).slice(2, 10);

let passed = 0, failed = 0;
const check = (name, cond, extra = '') => {
  if (cond) { passed++; console.log(`  ok  ${name}`); }
  else { failed++; console.log(`FAIL  ${name}${extra ? '  [' + extra + ']' : ''}`); }
};

async function api(method, path, { body, token } = {}) {
  const headers = {};
  if (body !== undefined) headers['content-type'] = 'application/json';
  if (token) headers['authorization'] = `Bearer ${token}`;
  const r = await fetch(`${BASE}${path}`, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
  });
  let j = null; try { j = await r.json(); } catch { /* non-json */ }
  return { status: r.status, json: j };
}

/* 1. health */
{
  const r = await api('GET', '/health');
  check('GET /health → 200 {"ok":true,"db":true}', r.status === 200 && r.json?.ok === true && r.json?.db === true,
    `status=${r.status} body=${JSON.stringify(r.json)}`);
}

/* 2. register（随机邮箱，避免污染真实账号） */
let token = null, userId = null;
{
  const email = `accept-${rnd}@daybar-test.local`;
  const body = { email, password: 'accept-pass-123' };
  if (INVITE) body.invite_code = INVITE;
  const r = await api('POST', '/auth/register', { body });
  check('注册测试账号 → 200 + token', r.status === 200 && typeof r.json?.token === 'string' && !!r.json?.user_id,
    `status=${r.status} body=${JSON.stringify(r.json)?.slice(0, 200)}`);
  token = r.json?.token; userId = r.json?.user_id;

  if (!token) { console.log('\n注册失败，后续步骤跳过'); summary(); process.exit(1); }
}

/* 3. push 一条任务（含 null 日期——正是 dateOrNull 修复要保护的场景） */
const taskId = crypto.randomUUID().replace(/-/g, '');
{
  const task = {
    title: `验收 ${rnd} 中文标题`,
    notes: '', category: '', priority: 2, project: null,
    has_deadline: true, start_at: null, due_at: '2026-12-20T18:00:00Z', soft_due: null,
    repeat_rule: null, is_done: false, done_at: null, reminded_at: null,
    created_at: new Date().toISOString(),
    subtasks: [{ uid: crypto.randomUUID().replace(/-/g, ''), title: '子任务', is_done: false, done_at: null }],
  };
  const push = await api('POST', '/sync/push', { token, body: { ops: [{ op_id: `acc-${rnd}-1`, entity: 'task', entity_id: taskId, kind: 'upsert', base_version: 0, payload: task }] } });
  check('push 任务（含 null 日期）→ ok', push.json?.results?.[0]?.status === 'ok' && push.json.results[0].version === 1,
    `status=${push.status} body=${JSON.stringify(push.json)?.slice(0, 200)}`);

  /* 4. pull 校验往返 */
  const pull = await api('GET', '/sync/pull?cursor=0', { token });
  const ch = (pull.json?.changes ?? []).find(c => c.entity_id === taskId);
  check('pull 往返：标题/子任务/null 日期保留',
    !!ch && ch.payload?.data?.title === task.title
    && ch.payload?.data?.subtasks?.[0]?.title === '子任务'
    && ch.payload?.data?.start_at === null && ch.payload?.data?.due_at === task.due_at,
    JSON.stringify(ch?.payload?.data)?.slice(0, 200));

  /* 5. 更新 + 幂等重放 */
  const upd = await api('POST', '/sync/push', { token, body: { ops: [{ op_id: `acc-${rnd}-2`, entity: 'task', entity_id: taskId, kind: 'upsert', base_version: 1, payload: { ...task, title: `验收 ${rnd} v2` } }] } });
  check('更新（base 匹配）→ ok v2', upd.json?.results?.[0]?.status === 'ok' && upd.json.results[0].version === 2,
    JSON.stringify(upd.json)?.slice(0, 200));

  const replay = await api('POST', '/sync/push', { token, body: { ops: [{ op_id: `acc-${rnd}-2`, entity: 'task', entity_id: taskId, kind: 'upsert', base_version: 1, payload: { ...task, title: `验收 ${rnd} v2` } }] } });
  check('幂等重放 → 首次结果', replay.json?.results?.[0]?.status === 'ok' && replay.json.results[0].version === 2,
    JSON.stringify(replay.json)?.slice(0, 200));

  /* 6. 墓碑删除（清掉测试数据） */
  const del = await api('POST', '/sync/push', { token, body: { ops: [{ op_id: `acc-${rnd}-3`, entity: 'task', entity_id: taskId, kind: 'delete', base_version: 2 }] } });
  check('删除测试任务（清理）→ ok', del.json?.results?.[0]?.status === 'ok' && del.json.results[0]?.deleted === true,
    JSON.stringify(del.json)?.slice(0, 200));
}

/* 7. token 校验 */
{
  const me = await api('GET', '/auth/me', { token });
  check('GET /auth/me → 当前账号', me.status === 200 && me.json?.user_id === userId,
    `status=${me.status}`);
}

function summary() {
  console.log(`\n${passed} passed, ${failed} failed  @ ${BASE}`);
  process.exit(failed ? 1 : 0);
}
summary();
