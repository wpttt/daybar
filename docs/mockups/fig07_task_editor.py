# -*- coding: utf-8 -*-
"""图7：新建/编辑任务面板 —— 核心是"截止时间可选" """
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))


def radio(d, x, y, on, color=ACCENT):
    d.ellipse((x, y, x + 17, y + 17), fill=(255, 255, 255), outline=color if on else (190, 196, 208), width=2)
    if on:
        d.ellipse((x + 4.5, y + 4.5, x + 12.5, y + 12.5), fill=color)


def build():
    W, H = 1240, 880
    img = Image.new("RGB", (W, H), (33, 38, 53))
    bd = ImageDraw.Draw(img)
    bd.ellipse((-260, -300, 700, 520), fill=(45, 53, 77))
    img = img.convert("RGBA")
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((50, 50, 700, 830), radius=12, fill=(42, 48, 66))
    txt(d, (75, 72), "（示意）主界面 · 变暗", F("r", 13), (108, 118, 140))

    PX0, PY0, PX1, PY1 = 470, 40, 1160, 840
    d = card(img, (PX0, PY0, PX1, PY1), r=16)
    L = PX0 + 28          # 左内边距
    R = PX1 - 28          # 右内边距
    txt(d, (L, PY0 + 24), "新建任务", F("b", 17))
    txt(d, (R, PY0 + 30), "✕", F("r", 14), TXT3, anchor="ra")

    y = PY0 + 64
    txt(d, (L, y), "任务标题", F("l", 10), TXT3)
    rrect(d, (L, y + 20, R, y + 60), 9, fill=(250, 251, 253), outline=ACCENT)
    txt(d, (L + 14, y + 40), "跟进供应商报价", F("r", 13.5), TXT, anchor="lm")
    txt(d, (R - 14, y + 39), "│", F("r", 13), ACCENT, anchor="lm")

    # ================= 时间模式（核心）=================
    y += 84
    rrect(d, (L, y, R, y + 250), 12, fill=(250, 251, 253), outline=LINE)
    il = L + 18

    # --- 模式 A ---
    radio(d, il, y + 20, False)
    txt(d, (il + 28, y + 19), "设定结束时间", F("b", 11.5), TXT2)
    txt(d, (il + 134, y + 21), "适合有明确截止点的任务", F("l", 9.5), TXT3)
    gy = y + 48
    for i, (lb, val) in enumerate((("开始", "2026/12/09  09:00"), ("结束", "2026/12/11  18:00"))):
        rrect(d, (il + 28, gy + i * 36, il + 356, gy + 32 + i * 36), 8, fill=CARD, outline=LINE)
        txt(d, (il + 42, gy + 16 + i * 36), lb, F("l", 9.5), TXT3, anchor="lm")
        txt(d, (il + 80, gy + 16 + i * 36), val, F("r", 11), TXT2, anchor="lm")
        txt(d, (il + 340, gy + 16 + i * 36), "▾", F("r", 9), TXT3, anchor="rm")
    txt(d, (il + 386, y + 21), "提醒", F("l", 9.5), TXT3)
    rrect(d, (il + 386, y + 38, il + 496, y + 70), 8, fill=CARD, outline=LINE)
    txt(d, (il + 398, y + 54), "提前 15 分钟", F("r", 10.5), TXT2, anchor="lm")
    txt(d, (il + 386, y + 82), "到期会自动置顶到", F("l", 9), TXT3)
    txt(d, (il + 386, y + 96), "侧边栏提醒条", F("l", 9), TXT3)

    # 分隔线
    d.line((il, y + 124, R - 18, y + 124), fill=LINE)

    # --- 模式 B（默认选中）---
    radio(d, il, y + 140, True)
    txt(d, (il + 28, y + 139), "最近完成即可", F("b", 11.5), TXT)
    rrect(d, (il + 132, y + 136, il + 208, y + 158), 11, fill=GREEN_L)
    txt(d, (il + 170, y + 147), "默认", F("r", 9), GREEN, anchor="mm")
    txt(d, (il + 218, y + 140), "无截止时间的近期任务", F("l", 9.5), TXT3)
    txt(d, (il + 28, y + 165), "不设截止日期，不催促、不标红、不占用日历时间格；",
        F("r", 10.5), TXT2)
    txt(d, (il + 28, y + 183), "只常驻在侧边栏「近期任务」区，直到你手动打勾完成。", F("r", 10.5), TXT2)

    # 软期限
    chk(d, (il + 28, y + 208), 15, done=True)
    txt(d, (il + 52, y + 208), "加个“软期限”", F("b", 10.5), TXT2)
    rrect(d, (il + 158, y + 204, il + 232, y + 228), 7, fill=CARD, outline=LINE)
    txt(d, (il + 195, y + 216), "本周内 ▾", F("r", 10), TXT2, anchor="mm")
    txt(d, (il + 246, y + 216), "到点只轻提示一次，不会变成红色逾期", F("l", 9.5), TXT3, anchor="lm")

    # ================= 分类 =================
    y += 276
    txt(d, (L, y), "分类", F("l", 10), TXT3)
    cxx = L
    for name in ("工作", "学习", "生活", "个人"):
        col, bg = TAG_COLORS[name]
        w = tw(d, name, F("r", 10.5)) + 38
        on = name == "工作"
        rrect(d, (cxx, y + 20, cxx + w, y + 52), 9, fill=bg if on else CARD,
              outline=None if on else LINE)
        d.ellipse((cxx + 13, y + 32, cxx + 21, y + 40), fill=col)
        txt(d, (cxx + 28, y + 36), name, F("b" if on else "r", 10.5),
            col if on else TXT2, anchor="lm")
        cxx += w + 9

    # 优先级（右）
    prx = L + 400
    txt(d, (prx, y), "优先级", F("l", 10), TXT3)
    for i, (name, col) in enumerate((("低", TXT2), ("中", ORANGE), ("高", RED))):
        bx = prx + i * 68
        on = name == "中"
        rrect(d, (bx, y + 20, bx + 58, y + 52), 9, fill=ACCENT_L if on else CARD,
              outline=None if on else LINE)
        txt(d, (bx + 29, y + 36), name, F("b" if on else "r", 10.5),
            ACCENT if on else col, anchor="mm")

    # ================= 子任务 =================
    y += 80
    d.line((L, y, R, y), fill=LINE)
    y += 16
    txt(d, (L, y), "子任务", F("l", 10), TXT3)
    txt(d, (R, y + 1), "＋ 添加", F("r", 10), ACCENT, anchor="ra")
    sub = [("对比三家供应商报价", True), ("整理成对比表格", False), ("发给领导确认", False)]
    sy = y + 22
    for s, done in sub:
        chk(d, (L + 2, sy + 3), 15, done=done)
        txt(d, (L + 26, sy + 2), s, F("r", 11), TXT3 if done else TXT)
        if done:
            d.line((L + 26, sy + 11, L + 26 + tw(d, s, F("r", 11)), sy + 11), fill=TXT3)
        sy += 27

    # ================= 备注 =================
    y = sy + 4
    txt(d, (L, y), "备注", F("l", 10), TXT3)
    rrect(d, (L, y + 20, R, y + 84), 9, fill=(250, 251, 253), outline=LINE)
    txt(d, (L + 14, y + 32), "无固定截止，但想在本周内推进完；先拿到 A 供应商的正式报价。",
        F("r", 10.5), TXT2)

    # ================= 底部 =================
    by = PY1 - 60
    d.line((L, by - 16, R, by - 16), fill=LINE)
    txt(d, (L, by + 14), "保存后进入「近期任务」，并在侧边栏显示", F("l", 9.5), TXT3, anchor="lm")
    rrect(d, (R - 200, by, R - 118, by + 38), 9, fill=GRAY_L)
    txt(d, (R - 159, by + 19), "取消", F("r", 11.5), TXT2, anchor="mm")
    rrect(d, (R - 106, by, R, by + 38), 9, fill=ACCENT)
    txt(d, (R - 53, by + 19), "保存", F("b", 11.5), (255, 255, 255), anchor="mm")

    # ================= 标注 =================
    def note(box, lines, target):
        note_box(d, box, lines, F("r", 10.5))
        connector(d, (box[2], (box[1] + box[3]) / 2), target)

    note((70, 150, 320, 210), ["① 两种模式二选一：",
                                "    “近期完成即可”为默认，",
                                "    不催、不标红、不进日历"], (PX0 + 28, PY0 + 64 + 84 + 148))
    note((70, 268, 320, 326), ["② 软期限：到“本周内”时",
                                "    只轻提示一次，不会变红"], (PX0 + 28, PY0 + 64 + 84 + 216))
    note((70, 386, 320, 428), ["③ 不折叠也看得见优先级"], (PX0 + 400, PY0 + 64 + 84 + 276 + 30))
    note((70, 500, 320, 558), ["④ 子任务勾选后父任务进度",
                                "    自动按子项计算"], (PX0 + 28, PY0 + 64 + 84 + 276 + 100))
    note((70, 620, 320, 678), ["⑤ 标题栏无系统边框，",
                                "    双击空白处自动贴边"], (PX0, PY0 + 300))

    save(img, os.path.join(OUT, "07_新建任务_时间可选.png"))


if __name__ == "__main__":
    build()
