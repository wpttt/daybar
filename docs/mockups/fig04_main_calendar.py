# -*- coding: utf-8 -*-
"""图4：主界面 —— 日历视图（月 + 周，右侧日期详情）"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))

W, H = 1440, 900


def build():
    img, d = new_canvas(W, H)
    # 窗口
    d.rounded_rectangle((8, 8, W - 8, H - 8), radius=14, fill=CARD)
    window_bar(d, (8, 8, W - 8, H - 8), "DayBar", "工作台 · 日历视图")

    # ---------- 左侧导航 ----------
    NAV_W = 208
    d.rectangle((8, 48, 8 + NAV_W, H - 8), fill=(248, 249, 252))
    d.line((8 + NAV_W, 48, 8 + NAV_W, H - 8), fill=LINE)

    y = 72
    txt(d, (30, y), "DayBar", F("b", 15), ACCENT)
    y += 34
    # 快速录入框
    rrect(d, (24, y, 24 + NAV_W - 32, y + 34), 8, fill=CARD, outline=LINE)
    txt(d, (38, y + 17), "＋  新建任务…", F("r", 11.5), TXT3, anchor="lm")
    rrect(d, (24 + NAV_W - 62, y + 6, 24 + NAV_W - 32, y + 28), 6, fill=GRAY_L)
    txt(d, (24 + NAV_W - 47, y + 17), "N", F("r", 9.5), TXT3, anchor="mm")

    y += 52
    nav_items = [("📅", "日历", True), ("📊", "甘特图", False), ("☑", "全部任务", False),
                 ("✅", "已完成", False), ("📈", "回顾与总结", False)]
    for ic, lb, on in nav_items:
        if on:
            rrect(d, (20, y - 4, 24 + NAV_W - 28, y + 26), 8, fill=ACCENT_L)
        txt(d, (36, y + 11), ic, F("r", 12), ACCENT if on else TXT2, anchor="lm")
        txt(d, (62, y + 11), lb, F("b" if on else "r", 12), ACCENT if on else TXT, anchor="lm")
        y += 36

    y += 10
    txt(d, (30, y), "分类", F("b", 10.5), TXT3)
    y += 22
    for name, cnt in (("工作", 24), ("学习", 8), ("生活", 6), ("个人", 5)):
        col, bg = TAG_COLORS[name]
        d.ellipse((32, y + 4, 42, y + 14), fill=col)
        txt(d, (54, y + 9), name, F("r", 11.5), TXT, anchor="lm")
        txt(d, (24 + NAV_W - 34, y + 9), str(cnt), F("l", 10), TXT3, anchor="rm")
        y += 28

    # 底部：同步状态
    rrect(d, (20, H - 108, 24 + NAV_W - 28, H - 30), 10, fill=CARD, outline=LINE)
    d.ellipse((34, H - 96, 42, H - 88), fill=GREEN)
    txt(d, (50, H - 98), "Outlook 已同步", F("r", 10.5), TXT)
    txt(d, (34, H - 80), "上次同步 16:42 · 手动", F("l", 9.5), TXT3)
    txt(d, (34, H - 60), "本地优先 · 可选关闭同步", F("l", 9.5), TXT3)

    # ---------- 顶部工具栏 ----------
    TX0 = 8 + NAV_W + 1
    d.rectangle((TX0, 48, W - 8, 104), fill=CARD)
    d.line((TX0, 104, W - 8, 104), fill=LINE)
    rrect(d, (TX0 + 20, 60, TX0 + 60, 92), 8, fill=GRAY_L)
    txt(d, (TX0 + 40, 76), "‹", F("b", 14), TXT2, anchor="mm")
    rrect(d, (TX0 + 66, 60, TX0 + 106, 92), 8, fill=GRAY_L)
    txt(d, (TX0 + 86, 76), "›", F("b", 14), TXT2, anchor="mm")
    rrect(d, (TX0 + 114, 60, TX0 + 174, 92), 8, fill=CARD, outline=LINE)
    txt(d, (TX0 + 144, 76), "今天", F("r", 11.5), TXT, anchor="mm")
    txt(d, (TX0 + 194, 76), "2026年 12月", F("b", 17), TXT, anchor="lm")

    # 视图切换
    vx = TX0 + 350
    seg = (("月", 46), ("周", 46), ("日", 46))
    rrect(d, (vx, 62, vx + 138, 90), 8, fill=GRAY_L)
    for i, (s, w) in enumerate(seg):
        on = i == 1
        rrect(d, (vx + i * 46 + 2, 64, vx + i * 46 + 46 - 2, 88), 7,
              fill=CARD if on else None)
        txt(d, (vx + i * 46 + 23, 76), s, F("b" if on else "r", 11.5),
            TXT if on else TXT2, anchor="mm")

    # 右：搜索 + 筛选
    sx = W - 400
    rrect(d, (sx, 62, sx + 210, 90), 8, fill=GRAY_L)
    txt(d, (sx + 14, 76), "🔍  搜索任务、标签、备注", F("r", 10.5), TXT3, anchor="lm")
    rrect(d, (sx + 222, 62, sx + 292, 90), 8, fill=CARD, outline=LINE)
    txt(d, (sx + 257, 76), "筛选 ▾", F("r", 11), TXT2, anchor="mm")
    rrect(d, (W - 92, 60, W - 28, 92), 8, fill=ACCENT)
    txt(d, (W - 60, 76), "＋ 新建", F("b", 11), (255, 255, 255), anchor="mm")

    # ---------- 周视图 ----------
    CX0 = TX0 + 20
    CX1 = W - 328
    CY0 = 126
    # 周范围
    txt(d, (CX0, CY0 - 4), "2026年12月7日 – 13日  (第 50 周)", F("l", 10.5), TXT3)

    days = [("周一", 7, False), ("周二", 8, True), ("周三", 9, False), ("周四", 10, False),
            ("周五", 11, False), ("周六", 12, False), ("周日", 13, False)]
    GY = CY0 + 20
    colw = (CX1 - CX0) / 7
    # 表头
    for i, (wn, dn, today) in enumerate(days):
        cx = CX0 + colw * i + colw / 2
        if today:
            rrect(d, (cx - 26, GY, cx + 26, GY + 46), 10, fill=ACCENT)
            txt(d, (cx, GY + 13), wn, F("r", 10), (255, 255, 255), anchor="mm")
            txt(d, (cx, GY + 31), str(dn), F("b", 15), (255, 255, 255), anchor="mm")
        else:
            txt(d, (cx, GY + 13), wn, F("r", 10), TXT3, anchor="mm")
            txt(d, (cx, GY + 31), str(dn), F("b", 15), TXT, anchor="mm")
        if i > 0:
            d.line((CX0 + colw * i, GY, CX0 + colw * i, H - 150), fill=LINE2)

    # 时间刻度
    ty = GY + 60
    for hh in range(8, 21, 2):
        txt(d, (CX0 - 2, ty), f"{hh:02d}:00", F("l", 9), TXT3, anchor="ra")
        d.line((CX0 + 6, ty + 4, CX1, ty + 4), fill=LINE2)
        ty += 52

    HOUR_H = 26  # 每半小时

    def slot(day_idx, hour, minute=0):
        return (CX0 + colw * day_idx + 3,
                GY + 60 + (hour - 8) * 52 + (minute / 60) * 52,
                CX0 + colw * (day_idx + 1) - 3)

    def event(day_idx, h0, m0, h1, m1, title, tag, done=False, note=None):
        x0, y0, x1 = slot(day_idx, h0, m0)
        _, y1, _ = slot(day_idx, h1, m1)
        col, bg = TAG_COLORS[tag]
        fill = (240, 242, 246) if done else (bg[0], bg[1], bg[2])
        rrect(d, (x0, y0, x1, y1), 6, fill=fill)
        d.rectangle((x0, y0 + 4, x0 + 3, y1 - 4), fill=(190, 196, 208) if done else col)
        ty = y0 + 7
        txt(d, (x0 + 10, ty), title, F("r", 10.5), TXT3 if done else TXT)
        ty += 15
        if y1 - y0 > 34:
            txt(d, (x0 + 10, ty), f"{h0:02d}:{m0:02d}–{h1:02d}:{m1:02d}" if h1 else f"{h0:02d}:{m0:02d}",
                F("l", 9), TXT3)
            ty += 13
        if note and y1 - y0 > 56:
            txt(d, (x0 + 10, ty), note, F("l", 9), TXT3)

    # 本周任务
    event(1, 10, 0, 11, 0, "项目评审会", "工作", note="会议室 A · 3 人")
    event(1, 11, 0, 12, 30, "汇报材料准备", "工作", note="2/4 子项完成")
    event(2, 14, 0, 15, 0, "供应商电话沟通", "工作")
    event(1, 19, 30, 20, 30, "健身", "生活")
    event(3, 9, 30, 10, 30, "周报撰写", "工作")
    event(4, 15, 0, 17, 0, "客户方案演示", "工作", note="线上")
    event(5, 10, 0, 11, 0, "体检", "生活")
    event(6, 20, 0, 21, 0, "读书《原则》", "学习")

    # 全天任务条（顶部）
    rrect(d, (CX0 + colw * 4 + 3, GY + 52, CX0 + colw * 5 - 3, GY + 90), 6,
          fill=ORANGE)
    txt(d, (CX0 + colw * 4 + 10, GY + 58), "提交投标", F("b", 9.5), (255, 255, 255))
    txt(d, (CX0 + colw * 4 + 10, GY + 71), "方案终稿", F("r", 9), (255, 255, 255))
    # 无期限任务条（底部）
    rrect(d, (CX0 + colw * 2 + 3, H - 148, CX0 + colw * 3 - 3, H - 116), 6,
          fill=(228, 232, 240))
    txt(d, (CX0 + colw * 2 + 10, H - 141), "跟进报价 · 近期", F("r", 9.5), TXT2)

    txt(d, (CX0, H - 148), "", F("r", 9))
    txt(d, (CX0, H - 168), "⊕ 近期任务（无截止期，不占时间格）", F("l", 9.5), TXT3)

    # ---------- 右侧详情面板 ----------
    PX0 = W - 312
    d.line((PX0 - 16, 120, PX0 - 16, H - 24), fill=LINE)
    px = PX0
    py = 128
    txt(d, (px, py), "12月8日 周一", F("b", 16))
    txt(d, (W - 32, py + 4), "今天", F("r", 9.5), ACCENT, anchor="ra")
    py += 34

    # 进度环
    rrect(d, (px, py, W - 32, py + 82), 10, fill=GRAY_L)
    d.arc((px + 16, py + 16, px + 66, py + 66), -90, 90, fill=ACCENT, width=7)
    d.arc((px + 16, py + 16, px + 66, py + 66), 90, 270, fill=GRAY_M, width=7)
    txt(d, (px + 41, py + 41), "4/7", F("b", 14), TXT, anchor="mm")
    txt(d, (px + 80, py + 26), "今日完成度", F("l", 10), TXT3)
    txt(d, (px + 80, py + 44), "57%", F("b", 15), ACCENT)
    py += 94

    # 今日任务
    items = [
        ("项目评审会", "10:00", True, "工作"),
        ("汇报材料准备", "11:00", True, "工作"),
        ("跟进供应商报价", "近期", False, "工作"),
        ("健身", "19:30", False, "生活"),
        ("读书《原则》", "20:00", False, "学习"),
    ]
    for title, tm, done, tag in items:
        h = 52
        rrect(d, (px, py, W - 32, py + h - 4), 8, outline=LINE2)
        chk(d, (px + 12, py + 15), 17, done=done)
        txt(d, (px + 40, py + 10), title, F("r", 11.5), TXT3 if done else TXT)
        if done:
            d.line((px + 40, py + 19, px + 40 + tw(d, title, F("r", 11.5)), py + 19), fill=TXT3)
        txt(d, (px + 40, py + 29), tm + " · " + tag,
            F("l", 9.5), TXT3)
        py += h

    py += 8
    txt(d, (px, py), "备注 / 子任务", F("b", 10.5), TXT3)
    py += 20
    for s, done in (("准备评审 PPT", True), ("打印会议材料", True),
                    ("会后整理纪要", False)):
        chk(d, (px + 4, py), 14, done=done)
        txt(d, (px + 26, py - 1), s, F("r", 10.5), TXT3 if done else TXT)
        py += 24

    # 底部：快捷操作
    rrect(d, (px, H - 106, W - 32, H - 66), 8, fill=ACCENT_L)
    txt(d, ((px + W - 32) / 2, H - 86), "＋ 在此日新建任务", F("b", 11), ACCENT, anchor="mm")
    txt(d, (px, H - 50), "拖拽任务可改时间；右键可改期", F("l", 9.5), TXT3)

    save(img, os.path.join(OUT, "04_主界面_日历视图.png"))


if __name__ == "__main__":
    build()
