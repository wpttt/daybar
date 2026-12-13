#!/usr/bin/env python3
"""daybar-agent 的 IPC 冒烟测试：真连 socket，跑一遍命令面。"""
import json, os, socket, subprocess, sys, time

DATA = os.environ.get("AGENT_DATA", "/tmp/daybar-smoke")
# 小组件通道必须隔离：命令文件是「先改名再读」的模式，多个 agent 实例会互相抢，
# 谁先轮询到谁执行——本机若跑着 LaunchAgent 托管的 agent，命令会被它吃掉。
WIDGET = os.environ.get("AGENT_WIDGET_DIR", os.path.join(DATA, "widget"))
SOCK = os.path.join(DATA, "agent.sock")

if os.path.exists(SOCK):
    os.remove(SOCK)
os.makedirs(WIDGET, exist_ok=True)

proc = subprocess.Popen(
    [sys.argv[1], "--data-dir", DATA, "--widget-dir", WIDGET],
    stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
)

# 等 socket 出现
for _ in range(100):
    if os.path.exists(SOCK):
        break
    time.sleep(0.1)
else:
    print("❌ agent 没起来（socket 未出现）")
    proc.terminate()
    try:
        out, _ = proc.communicate(timeout=5)
    except Exception:
        proc.kill()
        out = b""
    print(out.decode() if out else "")
    sys.exit(1)

s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
s.connect(SOCK)
s.settimeout(10)

_id = 0
def call(cmd, args=None):
    """发一条命令，等 id 匹配的响应。

    注意：agent 在执行命令时会先广播事件（tasks.changed 等），事件行不带 id，
    会插在响应之前——所以这里要跳过事件行，按 id 匹配响应。
    """
    global _id
    _id += 1
    req = {"id": _id, "cmd": cmd}
    if args:
        req["args"] = args
    s.sendall((json.dumps(req) + "\n").encode())
    while True:
        buf = b""
        while not buf.endswith(b"\n"):
            chunk = s.recv(65536)
            if not chunk:
                raise RuntimeError("agent 关闭了连接")
            buf += chunk
        resp = json.loads(buf.decode())
        if resp.get("id") == _id:
            return resp

def ok(label, cond, extra=""):
    print(("  ✓ " if cond else "  ✗ ") + label + ((" — " + str(extra)) if extra and not cond else ""))
    return cond

fails = 0
print("── 基础命令 ──")
r = call("ping");            fails += not ok("ping", r.get("data") == "pong", r)
r = call("tasks.list");      tasks = r.get("data") or []
fails += not ok(f"tasks.list 返回 {len(tasks)} 条（首次运行会播种示例数据）", r.get("ok") and isinstance(tasks, list), r)
r = call("settings.get");    fails += not ok("settings.get", r.get("ok") and "fontScale" in (r.get("data") or {}), r)
r = call("sync.status");     fails += not ok("sync.status", r.get("ok") and "state" in (r.get("data") or {}), r)
r = call("dataDir");         fails += not ok("dataDir", r.get("ok"), r)

print("── 增删改查 ──")
new_task = {"id": 0, "uid": "", "title": "冒烟测试任务", "notes": "", "category": "工作",
            "priority": 0, "project": "冒烟", "hasDeadline": True,
            "startAt": None, "dueAt": None, "softDue": None,
            "isDone": False, "doneAt": None, "createdAt": None, "subtasks": []}
r = call("tasks.add", {"task": new_task});  new_id = r.get("data")
fails += not ok(f"tasks.add 返回 id={new_id}", r.get("ok") and new_id, r)

r = call("tasks.list");  t = next((x for x in r["data"] if x["id"] == new_id), None)
fails += not ok("新任务已入库", t is not None and t["title"] == "冒烟测试任务", t)

t["title"] = "冒烟测试任务（改）"
r = call("tasks.update", {"task": t});  fails += not ok("tasks.update", r.get("ok"), r)
r = call("tasks.list");  t2 = next((x for x in r["data"] if x["id"] == new_id), None)
fails += not ok("标题已更新", t2 and t2["title"].endswith("（改）"), t2)

r = call("tasks.toggleDone", {"id": new_id});  fails += not ok("tasks.toggleDone", r.get("ok"), r)
r = call("tasks.list");  t3 = next((x for x in r["data"] if x["id"] == new_id), None)
fails += not ok("已完成状态已落库", t3 and t3["isDone"] is True, t3)

r = call("tasks.remove", {"id": new_id});  fails += not ok("tasks.remove", r.get("ok"), r)
r = call("tasks.list");  gone = all(x["id"] != new_id for x in r["data"])
fails += not ok("任务已删除", gone, r)

print("── 自然语言解析 ──")
r = call("quickParse", {"text": "明天下午3点评审会 90分钟 工作 高 #预算"})
d = r.get("data") or {}
fails += not ok(f"解析标题={d.get('title')!r}", d.get("title") == "评审会", d)
fails += not ok(f"解析分类={d.get('category')!r}", d.get("category") == "工作", d)
fails += not ok(f"解析优先级={d.get('priority')!r}", d.get("priority") == 0, d)
fails += not ok(f"解析项目={d.get('project')!r}", d.get("project") == "预算", d)
fails += not ok("有结束时间", d.get("hasDeadline") is True, d)

print("── 小组件快照 ──")
r = call("tasks.list")
snap_path = os.path.join(WIDGET, "widget-snapshot.json")
exists = os.path.exists(snap_path)
fails += not ok(f"快照已写到小组件共享目录", exists, snap_path)
if exists:
    snap = json.load(open(snap_path))
    keys = [g["key"] for g in snap.get("groups", [])]
    fails += not ok(f"快照分组={keys}", set(keys) >= {"today", "week", "recent", "done"}, keys)

print("── 小组件命令回写 ──")
cmd_dir = os.path.dirname(snap_path)
cmd_path = os.path.join(cmd_dir, "widget-commands.json")
# 找一个真实任务 id 来勾选
r = call("tasks.list")
target = next((x for x in r["data"] if not x["isDone"]), None)
if target:
    json.dump([{"op": "toggleDone", "id": target["id"], "uid": target["uid"]}], open(cmd_path, "w"))
    time.sleep(2.0)
    r = call("tasks.list")
    now_done = next((x for x in r["data"] if x["id"] == target["id"]), None)
    fails += not ok("小组件命令已被 agent 执行（勾选生效）", now_done and now_done["isDone"], now_done)
else:
    print("  · 没有未完成任务可测命令通道")

print("── 导出与备份 ──")
r = call("export.ics");  ics = r.get("data")
fails += not ok(f"导出 .ics -> {ics}", r.get("ok") and ics and os.path.exists(ics), r)
r = call("backup");      bak = r.get("data")
fails += not ok(f"备份 -> {bak}", r.get("ok") and bak and os.path.exists(bak), r)

s.close()
proc.terminate()
try:
    proc.wait(timeout=5)
    if proc.poll() is None:
        proc.kill()
except Exception:
    proc.kill()

print()
print("失败项：", fails)
sys.exit(1 if fails else 0)
