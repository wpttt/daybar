# -*- coding: utf-8 -*-
"""图5：主界面 —— 甘特图视图（时间轴 + 分组 + 今日线 + 进度）"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))
W, H = 1440, 940

# 甘特时间范围：2026-11-23 (周一) 起共 42 天
START = (11, 23)
DAYS = 42


def day_index(m, d):
    """把 11/23 记为 0；12 月按 31 天计（示意）"""
    if m == 11:
        return d - 23
    return (30 - 23 + 1) + (d - 1)


def build():
    img, d = new_canvas(W, H)
    d.rounded_rectangle((8, 8, W - 8, H - 8), radius=14, fill=CARD)
    window_bar(d, (8, 8, W - 8, H - 8), "DayBar", "工作台 · 甘特图视图")

    NAV_W = 208
    d.rectangle((8, 48, 8 + NAV_W, H - 8), fill=(248, 249, 252))
    d.line((8 + NAV_W, 48, 8 + NAV_W, H - 8), fill=LINE)
    y = 72
    txt(d, (30, y), "DayBar", F("b", 15), ACCENT)
    y += 34
    rrect(d, (24, y, 24 + NAV_W - 32, y + 34), 8, fill=CARD, outline=LINE)
    txt(d, (38, y + 17), "＋  新建任务…", F("r", 11.5), TXT3, anchor="lm")
    y += 52
    for ic, lb, on in (("📅", "日历", False), ("📊", "甘特图", True), ("☑", "全部任务", False),
                       ("✅", "已完成", False), ("📈", "回顾与总结", False)):
        if on:
            rrect(d, (20, y - 4, 24 + NAV_W - 28, y + 26), 8, fill=ACCENT_L)
        txt(d, (36, y + 11), ic, F("r", 12), ACCENT if on else TXT2, anchor="lm")
        txt(d, (62, y + 11), lb, F("b" if on else "r", 12), ACCENT if on else TXT, anchor="lm")
        y += 36
    y += 14
    txt(d, (30, y), "按分类着色", F("b", 10.5), TXT3)
    y += 22
    for name in ("工作", "学习", "生活", "个人"):
        col, bg = TAG_COLORS[name]
        d.ellipse((32, y + 4, 42, y + 14), fill=col)
        txt(d, (54, y + 9), name, F("r", 11.5), TXT, anchor="lm")
        y += 28

    # ---------- 工具栏 ----------
    TX0 = 8 + NAV_W + 1
    d.rectangle((TX0, 48, W - 8, 112), fill=CARD)
    d.line((TX0, 112, W - 8, 112), fill=LINE)
    txt(d, (TX0 + 20, 64), "计划时间轴", F("b", 16))
    txt(d, (TX0 + 118, 68), "2026年11月23日 – 2027年1月3日（6 周）", F("l", 10.5), TXT3)

    vx = TX0 + 480
    rrect(d, (vx, 62, vx + 138, 92), 8, fill=GRAY_L)
    for i, s in enumerate(("周", "双周", "月")):
        on = i == 2
        rrect(d, (vx + i * 46 + 2, 64, vx + i * 46 + 44, 90), 7, fill=CARD if on else None)
        txt(d, (vx + i * 46 + 23, 77), s, F("b" if on else "r", 11), TXT if on else TXT2, anchor="mm")

    # 分组
    gx = vx + 160
    rrect(d, (gx, 62, gx + 128, 92), 8, fill=CARD, outline=LINE)
    txt(d, (gx + 64, 77), "分组：分类 ▾", F("r", 11), TXT2, anchor="mm")

    # 缩放/筛选
    sx = W - 300
    rrect(d, (sx, 62, sx + 90, 92), 8, fill=CARD, outline=LINE)
    txt(d, (sx + 45, 77), "仅未完成", F("r", 11), TXT2, anchor="mm")
    toggle(d, (sx + 98, 68), True)
    rrect(d, (W - 130, 62, W - 28, 92), 8, fill=ACCENT)
    txt(d, (W - 79, 77), "导出图片", F("b", 11), (255, 255, 255), anchor="mm")

    # ---------- 甘特主体 ----------
    LEFT = 300   # 左侧任务信息列宽
    GX0 = 8 + NAV_W + 1 + LEFT
    GX1 = W - 24
    TOP = 112
    ROW_H = 34
    HEAD_H = 56
    colw = (GX1 - GX0) / DAYS

    # 表头（月 + 日）
    d.rectangle((GX0, TOP, GX1, TOP + HEAD_H), fill=(250, 251, 253))
    d.line((GX0, TOP + HEAD_H, GX1, TOP + HEAD_H), fill=LINE)

    # 两个月块
    nov0 = day_index(11, 23)
    dec0 = day_index(12, 1)
    jan0 = day_index(1, 1)
    blocks = [("2026年 11月", nov0, dec0 - nov0), ("2026年 12月", dec0, jan0 - dec0)]
    for i, (lb, s, n) in enumerate(blocks):
        x0 = GX0 + colw * s
        x1 = GX0 + colw * (s + n)
        if i > 0:
            d.line((x0, TOP, x0, TOP + HEAD_H), fill=LINE)
        txt(d, (x0 + 8, TOP + 8), lb, F("b", 10.5), TXT2)

    # 日刻度
    for k in range(DAYS):
        x = GX0 + colw * k
        wd = (k + 0) % 7  # 11/23 是周一
        if wd >= 5:
            d.rectangle((x, TOP + HEAD_H, x + colw, H - 40), fill=(250, 250, 252))
        if k % 7 == 0:
            txt(d, (x + colw * 0.5, TOP + 30), "周" + "一二三四五六日"[wd],
                F("l", 8.5), TXT3, anchor="mm")
        num = 23 + k if k < 8 else (k - 8 + 1 if k < 38 else k - 38)
        txt(d, (x + colw * 0.5, TOP + 43), str(num), F("r", 8.5),
            ACCENT if (num == 8 and 8 <= k < 38) else TXT3, anchor="mm")
        d.line((x, TOP + HEAD_H, x, H - 40), fill=LINE2)
    d.line((GX1, TOP, GX1, H - 40), fill=LINE)

    # 今日线
    today_k = day_index(12, 8)
    tx = GX0 + colw * (today_k + 0.5)
    d.line((tx, TOP + 12, tx, H - 40), fill=RED, width=2)
    rrect(d, (tx - 22, TOP + 2, tx + 22, TOP + 20), 6, fill=RED)
    txt(d, (tx, TOP + 11), "今天 12/8", F("b", 9), (255, 255, 255), anchor="mm")

    # 左表头
    d.rectangle((TX0, TOP + HEAD_H, GX0, H - 40), fill=CARD)
    d.rectangle((TX0, TOP, GX0, TOP + HEAD_H), fill=(250, 251, 253))
    txt(d, (TX0 + 20, TOP + 22), "任务", F("b", 11), TXT2)
    txt(d, (TX0 + 20 + 200, TOP + 22), "进度", F("b", 11), TXT2)
    d.line((GX0 - 1, TOP, GX0 - 1, H - 40), fill=LINE)

    # ---- 分组数据 ----
    groups = [
        ("工作", ACCENT, [
            ("投标方案终稿", 5, 12, 1.0, "12/5 完成"),
            ("项目评审会", 15, 1, 1.0, "12/8"),
            ("汇报材料准备", 13, 3, 0.6, "2/4 子项"),
            ("客户方案演示", 18, 2, 0.0, ""),
            ("季度复盘 PPT", 20, 5, 0.3, "进行中"),
            ("跟进供应商报价", None, None, 0.0, "无截止期"),
        ]),
        ("学习", PURPLE, [
            ("读书《原则》", 8, 14, 0.5, "50%"),
            ("在线课程 · 架构", 16, 10, 0.2, ""),
        ]),
        ("生活", GREEN, [
            ("预约体检", 20, 1, 1.0, "12/12"),
            ("健身（每周三次）", 0, 21, 0.7, "长期"),
        ]),
    ]

    ry = TOP + HEAD_H
    for gi, (gname, gcol, tasks) in enumerate(groups):
        # 组标题行
        if gi > 0:
            d.rectangle((TX0 + 1, ry, GX0, ry + ROW_H), fill=(247, 248, 251))
        txt(d, (TX0 + 20, ry + ROW_H / 2), "▾", F("r", 10), TXT3, anchor="lm")
        d.ellipse((TX0 + 40, ry + 12, TX0 + 50, ry + 22), fill=gcol)
        txt(d, (TX0 + 58, ry + ROW_H / 2), f"{gname}（{len(tasks)}）", F("b", 11), TXT, anchor="lm")
        done_n = sum(1 for t in tasks if t[3] >= 1)
        # 组完成度放在进度列右端，避免压到甘特区
        txt(d, (TX0 + 278, ry + ROW_H / 2), f"{done_n}/{len(tasks)}", F("l", 9.5), TXT3, anchor="rm")
        d.line((TX0, ry + ROW_H, GX1, ry + ROW_H), fill=LINE)
        ry += ROW_H

        for (title, s, dur, prog, note) in tasks:
            if prog >= 1:
                d.rectangle((TX0 + 1, ry, GX0, ry + ROW_H), fill=(252, 253, 254))
            # 无截止期：整行虚线
            if s is None:
                for k in range(0, int(DAYS), 2):
                    d.line((GX0 + colw * k, ry + ROW_H / 2, GX0 + colw * (k + 1), ry + ROW_H / 2),
                           fill=(210, 215, 224), width=1)
            chk(d, (TX0 + 22, ry + 9), 14, done=prog >= 1)
            txt(d, (TX0 + 46, ry + 16), title, F("r", 11), TXT3 if prog >= 1 else TXT, anchor="lm")
            if note:
                txt(d, (TX0 + 46 + 176, ry + 16), note, F("l", 9), TXT3, anchor="rm")
            # 微进度
            px = TX0 + 232
            rrect(d, (px, ry + 13, px + 46, ry + 19), 3, fill=GRAY_M)
            if prog > 0:
                rrect(d, (px, ry + 13, px + max(5, 46 * prog), ry + 19), 3,
                      fill=(176, 182, 195) if prog >= 1 else gcol)

            # 甘特条
            if s is not None:
                bx0 = GX0 + colw * s + 1
                bx1 = GX0 + colw * (s + dur) - 1
                by0 = ry + 8
                by1 = ry + 26
                if prog >= 1:
                    rrect(d, (bx0, by0, bx1, by1), 4, fill=(224, 228, 236))
                    # 完成条：内部细线表示已完成
                    d.line((bx0 + 4, ry + 17, bx1 - 4, ry + 17), fill=(170, 177, 190), width=2)
                else:
                    rrect(d, (bx0, by0, bx1, by1), 4, fill=(gcol[0], gcol[1], gcol[2], 46))
                    if prog > 0:
                        rrect(d, (bx0, by0, bx0 + max(7, (bx1 - bx0) * prog), by1), 4,
                              fill=gcol)
                    else:
                        d.rounded_rectangle((bx0 + 1, by0 + 1, bx1 - 1, by1 - 1), radius=3,
                                            outline=gcol, width=1)
            d.line((TX0, ry + ROW_H, GX1, ry + ROW_H), fill=LINE2)
            ry += ROW_H

    # 底部统计
    by = H - 40
    d.line((TX0, by, W - 24, by), fill=LINE)
    d.rectangle((TX0, by, W - 24, H - 8), fill=(250, 251, 253))
    txt(d, (TX0 + 20, by + 16), "合计 10 项 · 已完成 3 · 进行中 4 · 未开始 2 · 无截止期 1",
        F("l", 10), TXT2, anchor="lm")
    # 图例
    lx = W - 360
    for i, (s, col) in enumerate((("已完成", (224, 228, 236)), ("进行中", ACCENT), ("未开始", (233, 238, 255)))):
        rrect(d, (lx, by + 11, lx + 18, by + 21), 3, fill=col)
        txt(d, (lx + 24, by + 16), s, F("l", 9.5), TXT3, anchor="lm")
        lx += 78

    save(img, os.path.join(OUT, "05_主界面_甘特图视图.png"))


if __name__ == "__main__":
    build()

