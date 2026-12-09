# -*- coding: utf-8 -*-
"""图6：回顾与总结"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))
W, H = 1440, 940


def build():
    img, d = new_canvas(W, H)
    d.rounded_rectangle((8, 8, W - 8, H - 8), radius=14, fill=CARD)
    window_bar(d, (8, 8, W - 8, H - 8), "DayBar", "工作台 · 回顾与总结")

    # 左侧导航（同前）
    NAV_W = 208
    d.rectangle((8, 48, 8 + NAV_W, H - 8), fill=(248, 249, 252))
    d.line((8 + NAV_W, 48, 8 + NAV_W, H - 8), fill=LINE)
    y = 72
    txt(d, (30, y), "DayBar", F("b", 15), ACCENT)
    y += 34
    rrect(d, (24, y, 24 + NAV_W - 32, y + 34), 8, fill=CARD, outline=LINE)
    txt(d, (38, y + 17), "＋  新建任务…", F("r", 11.5), TXT3, anchor="lm")
    y += 52
    for ic, lb, on in (("📅", "日历", False), ("📊", "甘特图", False), ("☑", "全部任务", False),
                       ("✅", "已完成", False), ("📈", "回顾与总结", True)):
        if on:
            rrect(d, (20, y - 4, 24 + NAV_W - 28, y + 26), 8, fill=ACCENT_L)
        txt(d, (36, y + 11), ic, F("r", 12), ACCENT if on else TXT2, anchor="lm")
        txt(d, (62, y + 11), lb, F("b" if on else "r", 12), ACCENT if on else TXT, anchor="lm")
        y += 36

    TX0 = 8 + NAV_W + 1
    # 工具栏：周期切换
    d.rectangle((TX0, 48, W - 8, 112), fill=CARD)
    d.line((TX0, 112, W - 8, 112), fill=LINE)
    txt(d, (TX0 + 20, 64), "回顾与总结", F("b", 16))
    txt(d, (TX0 + 130, 68), "自动生成 · 可编辑 · 可导出", F("l", 10.5), TXT3)
    vx = W - 460
    rrect(d, (vx, 62, vx + 180, 92), 8, fill=GRAY_L)
    for i, s in enumerate(("本周", "本月", "本季")):
        on = i == 0
        rrect(d, (vx + i * 60 + 2, 64, vx + i * 60 + 58, 90), 7, fill=CARD if on else None)
        txt(d, (vx + i * 60 + 30, 77), s, F("b" if on else "r", 11), TXT if on else TXT2, anchor="mm")
    rrect(d, (W - 268, 62, W - 176, 92), 8, fill=CARD, outline=LINE)
    txt(d, (W - 222, 77), "复制文本", F("r", 11), TXT2, anchor="mm")
    rrect(d, (W - 164, 60, W - 28, 92), 8, fill=ACCENT)
    txt(d, (W - 96, 76), "导出 Markdown", F("b", 11), (255, 255, 255), anchor="mm")

    # ---------- 顶部 4 个指标卡 ----------
    CX0 = TX0 + 20
    CY = 130
    cw = (W - 40 - CX0 - 3 * 16) / 4
    kpis = [
        ("本周完成", "12", "18", ACCENT, "完成率 67%", 0.67),
        ("逾期未完成", "2", "件", RED, "较上周 ↓1", 0.15),
        ("计划命中率", "83", "%", GREEN, "较上周 ↑6%", 0.83),
        ("本周投入", "14.5", "h", PURPLE, "日均 2.9h", 0.58),
    ]
    for i, (lb, val, unit, col, hint, ratio) in enumerate(kpis):
        x = CX0 + i * (cw + 16)
        rrect(d, (x, CY, x + cw, CY + 96), 12, fill=CARD, outline=LINE)
        txt(d, (x + 18, CY + 16), lb, F("l", 10.5), TXT3)
        txt(d, (x + 18, CY + 34), val, F("b", 26), col)
        txt(d, (x + 22 + tw(d, val, F("b", 26)), CY + 46), unit, F("r", 10), TXT3)
        txt(d, (x + cw - 18, CY + 18), hint, F("l", 9.5), TXT3, anchor="ra")
        rrect(d, (x + 18, CY + 74, x + cw - 18, CY + 80), 3, fill=GRAY_M)
        rrect(d, (x + 18, CY + 74, x + 18 + (cw - 36) * ratio, CY + 80), 3, fill=col)

    # ---------- 左：每日完成柱状图 ----------
    GY = CY + 116
    GW = (W - 40 - CX0) * 0.56
    rrect(d, (CX0, GY, CX0 + GW, GY + 300), 12, fill=CARD, outline=LINE)
    txt(d, (CX0 + 18, GY + 16), "每日完成情况", F("b", 12.5))
    txt(d, (CX0 + GW - 18, GY + 18), "12/2 – 12/8", F("l", 10), TXT3, anchor="ra")
    # 图例
    lx = CX0 + 18
    for s, col in (("按计划完成", ACCENT), ("延期完成", ORANGE), ("未完成", (222, 226, 234))):
        rrect(d, (lx, GY + 40, lx + 10, GY + 50), 2, fill=col)
        txt(d, (lx + 15, GY + 45), s, F("l", 9), TXT3, anchor="lm")
        lx += 96

    base = GY + 256
    days = [("12/2", 3, 1, 1), ("12/3", 2, 2, 2), ("12/4", 4, 0, 1),
            ("12/5", 3, 2, 1), ("12/6", 1, 1, 2), ("12/7", 5, 0, 0), ("12/8", 3, 1, 2)]
    bw = 26
    gap = (GW - 60) / 7
    for i, (lb, a, b_, c) in enumerate(days):
        x = CX0 + 34 + gap * i + gap / 2 - bw / 2
        y = base
        for n, col in ((a, ACCENT), (b_, ORANGE), (c, (222, 226, 234))):
            for k in range(n):
                rrect(d, (x, y - 16, x + bw, y - 2), 3, fill=col)
                y -= 18
        txt(d, (x + bw / 2, base + 10), lb, F("l", 9), TXT3, anchor="ma")
    d.line((CX0 + 20, base + 2, CX0 + GW - 20, base + 2), fill=LINE)
    # 目标线
    d.line((CX0 + 20, base - 3 * 18, CX0 + GW - 20, base - 3 * 18), fill=RED, width=1)
    txt(d, (CX0 + GW - 24, base - 3 * 18 - 12), "目标 3 项", F("l", 8.5), RED, anchor="ra")

    # ---------- 右：分类分布 ----------
    RW = W - 40 - CX0 - GW - 16
    RX = CX0 + GW + 16
    rrect(d, (RX, GY, RX + RW, GY + 300), 12, fill=CARD, outline=LINE)
    txt(d, (RX + 18, GY + 16), "时间与产出分布", F("b", 12.5))
    # 环形图
    cx, cy, r = RX + 92, GY + 168, 62
    vals = [("工作", 0.58, ACCENT), ("学习", 0.18, PURPLE), ("生活", 0.16, GREEN), ("个人", 0.08, ORANGE)]
    start = -90
    for name, v, col in vals:
        end = start + 360 * v
        d.arc((cx - r, cy - r, cx + r, cy + r), start, end, fill=col, width=18)
        start = end
    txt(d, (cx, cy - 8), "14.5", F("b", 18), TXT, anchor="mm")
    txt(d, (cx, cy + 14), "小时", F("l", 9), TXT3, anchor="mm")
    # 图例
    ly = GY + 72
    for name, v, col in vals:
        d.ellipse((RX + 190, ly + 4, RX + 200, ly + 14), fill=col)
        txt(d, (RX + 208, ly + 9), name, F("r", 10.5), TXT, anchor="lm")
        txt(d, (RX + RW - 20, ly + 9), f"{v:.0%}", F("b", 10.5), TXT2, anchor="rm")
        ly += 30
    ly += 8
    rrect(d, (RX + 190, ly, RX + RW - 20, ly + 1), 0, fill=LINE)
    ly += 10
    txt(d, (RX + 190, ly), "最耗时：客户方案演示（3.5h）", F("l", 9), TXT3)

    # ---------- 自动生成的文字总结 ----------
    SY = GY + 316
    rrect(d, (CX0, SY, W - 40, H - 24), 12, fill=CARD, outline=LINE)
    txt(d, (CX0 + 18, SY + 16), "本期小结", F("b", 12.5))
    rrect(d, (CX0 + 82, SY + 13, CX0 + 168, SY + 35), 6, fill=ACCENT_L)
    txt(d, (CX0 + 125, SY + 24), "✦ 自动生成", F("r", 9.5), ACCENT, anchor="mm")
    txt(d, (W - 58, SY + 22), "编辑", F("r", 10), TXT3, anchor="ra")

    lines = [
        ("本周完成 12 项，完成率 67%，比上周（10 项）提升 20%。", TXT),
        ("亮点：投标方案终稿按期交付；客户方案演示准备了 3.5 小时，是本周投入最大的任务。", TXT),
        ("风险：2 项逾期（提交投标方案终稿、回复客户邮件），都与上周的临时会议冲突有关。", RED),
        ("建议：下周把“季度复盘 PPT”拆成 3 次 1 小时的任务块，避免周五集中堆积。", ACCENT),
    ]
    ly = SY + 50
    for s, col in lines:
        d.ellipse((CX0 + 22, ly + 6, CX0 + 28, ly + 12), fill=col)
        txt(d, (CX0 + 38, ly), s, F("r", 11), TXT2)
        ly += 26

    ly += 10
    txt(d, (CX0 + 18, ly), "任务明细", F("b", 11), TXT2)
    ly += 24
    # 明细表
    cols = [("任务", CX0 + 18, 300), ("分类", CX0 + 330, 70), ("计划", CX0 + 410, 90),
            ("实际完成", CX0 + 510, 100), ("状态", CX0 + 620, 80), ("备注", CX0 + 710, 300)]
    for name, x, w in cols:
        txt(d, (x, ly), name, F("b", 9.5), TXT3)
    ly += 20
    d.line((CX0 + 18, ly, W - 58, ly), fill=LINE)
    ly += 6
    rows = [
        ("投标方案终稿", "工作", "12/5", "12/7", "延期", ORANGE, "逾期 2 天"),
        ("项目评审会", "工作", "12/2", "12/2", "完成", GREEN, ""),
        ("汇报材料准备", "工作", "12/3", "12/3", "完成", GREEN, ""),
        ("客户方案演示", "工作", "12/4", "12/6", "延期", ORANGE, "准备 3.5h"),
        ("回复客户邮件", "工作", "12/6", "—", "未完成", RED, "顺延至下周"),
        ("健身", "生活", "12/4", "12/4", "完成", GREEN, ""),
    ]
    for title, tag, p, a, st, col, note in rows:
        d.ellipse((CX0 + 18, ly + 8, CX0 + 24, ly + 14), fill=TAG_COLORS[tag][0])
        txt(d, (CX0 + 32, ly + 3), title, F("r", 10.5), TXT)
        txt(d, (CX0 + 330, ly + 3), tag, F("l", 10), TXT3)
        txt(d, (CX0 + 410, ly + 3), p, F("l", 10), TXT3)
        txt(d, (CX0 + 510, ly + 3), a, F("l", 10), TXT3)
        pill(d, (CX0 + 620, ly), st, F("l", 9), col,
             (229, 247, 238) if col == GREEN else (255, 240, 226) if col == ORANGE else RED_L, h=17)
        txt(d, (CX0 + 710, ly + 3), note, F("l", 9.5), TXT3)
        ly += 26

    save(img, os.path.join(OUT, "06_主界面_回顾与总结.png"))


if __name__ == "__main__":
    build()
