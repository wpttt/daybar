# -*- coding: utf-8 -*-
"""图8：设置 —— 常驻形态 / 停靠位置 / 同步开关"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))
W, H = 1320, 1010


def build():
    img, d = new_canvas(W, H)
    d.rounded_rectangle((8, 8, W - 8, H - 8), radius=14, fill=CARD)
    window_bar(d, (8, 8, W - 8, H - 8), "设置", "DayBar")

    # 左侧设置分类
    NAV_W = 216
    d.rectangle((8, 48, 8 + NAV_W, H - 8), fill=(248, 249, 252))
    d.line((8 + NAV_W, 48, 8 + NAV_W, H - 8), fill=LINE)
    y = 76
    for lb, on in (("常驻形态", True), ("外观与主题", False), ("提醒", False),
                   ("日历与同步", False), ("数据与备份", False), ("快捷键", False), ("关于", False)):
        if on:
            rrect(d, (20, y - 6, 24 + NAV_W - 28, y + 26), 8, fill=ACCENT_L)
        txt(d, (36, y + 10), lb, F("b" if on else "r", 11.5), ACCENT if on else TXT2, anchor="lm")
        y += 40

    TX0 = 8 + NAV_W + 1
    PX = TX0 + 36
    RX = W - 40
    y = 84

    txt(d, (PX, y), "常驻形态", F("b", 17))
    txt(d, (PX, y + 30), "选择贴边竖条显示什么内容。随时可用快捷键切换，不影响主界面。", F("l", 10.5), TXT3)
    y += 62

    # ---- 两个形态卡片 ----
    cards = [
        ("待办模式", "以清单形式展示近期任务，可勾选完成", True, "todo"),
        ("月历模式", "单月日历网格，左右切月，任务以彩色圆点标注", False, "cal"),
    ]
    cw = (RX - PX - 24) / 2
    for i, (name, desc, on, kind) in enumerate(cards):
        x = PX + i * (cw + 24)
        rrect(d, (x, y, x + cw, y + 210), 12, fill=CARD,
              outline=ACCENT if on else LINE, width=2 if on else 1)
        if on:
            d.ellipse((x + cw - 34, y + 16, x + cw - 16, y + 34), fill=ACCENT)
            txt(d, (x + cw - 25, y + 25), "v", F("b", 9), (255, 255, 255), anchor="mm")
        txt(d, (x + 18, y + 16), name, F("b", 13), TXT)
        txt(d, (x + 18, y + 40), desc, F("l", 10), TXT3)
        rrect(d, (x + 1, y + 62, x + cw - 1, y + 210), 0, fill=None)

        # 缩略示意
        tx, ty = x + 18, y + 66
        if kind == "todo":
            mw, mh = 96, 128
            rrect(d, (tx, ty, tx + mw, ty + mh), 8, fill=(250, 251, 253), outline=LINE)
            for k in range(6):
                rrect(d, (tx + 8, ty + 10 + k * 18, tx + 18, ty + 20 + k * 18), 3,
                      fill=ACCENT if k == 0 else None, outline=None if k == 0 else (196, 202, 214))
                rrect(d, (tx + 24, ty + 13 + k * 18, tx + mw - 10, ty + 19 + k * 18), 3,
                      fill=(226, 230, 238) if k else ACCENT_L)
        else:
            mw, mh = 128, 128
            rrect(d, (tx, ty, tx + mw, ty + mh), 8, fill=(250, 251, 253), outline=LINE)
            txt(d, (tx + mw / 2, ty + 12), "12月", F("r", 7.5), TXT3, anchor="mm")
            for r in range(5):
                for c in range(7):
                    cxp = tx + 10 + c * 15.5
                    cyp = ty + 28 + r * 18
                    d.rounded_rectangle((cxp, cyp, cxp + 12, cyp + 13), radius=3,
                                        fill=ACCENT_L if (r == 1 and c == 1) else (237, 240, 246))
                    if (r * 7 + c) % 5 == 3:
                        d.ellipse((cxp + 4, cyp + 9, cxp + 8, cyp + 13), fill=ACCENT)

        # 右侧说明
        bx = tx + 150
        lines = (["· 顶部到期提醒", "· 逾期 / 今天 / 本周", "· 打勾即完成", "· 一键折叠 40px"] if kind == "todo"
                 else ["· 单月网格", "· 左右或滚轮切月", "· 任务彩色圆点", "· 点日期看详情"])
        ly = ty + 4
        for s in lines:
            txt(d, (bx, ly), s, F("r", 10), TXT2)
            ly += 22

        txt(d, (x + 18, y + 182), "当前使用中" if on else "点击切换", F("r", 10),
            ACCENT if on else TXT3)
        y_add = 0

    y += 232

    # ---- 位置与行为 ----
    d.line((PX, y, RX, y), fill=LINE)
    y += 18
    txt(d, (PX, y), "停靠位置", F("b", 12.5))
    for i, (lb, on) in enumerate((("屏幕右侧", True), ("屏幕左侧", False), ("跟随主窗口", False))):
        bx = PX + i * 116
        rrect(d, (bx, y + 24, bx + 104, y + 56), 8, fill=ACCENT_L if on else CARD,
              outline=None if on else LINE)
        txt(d, (bx + 52, y + 40), lb, F("b" if on else "r", 10.5), ACCENT if on else TXT2, anchor="mm")
    txt(d, (PX + 372, y + 40), "多显示器：可选“主屏”或指定显示器", F("l", 9.5), TXT3, anchor="lm")

    y += 82
    rows = [
        ("宽度", "292px", "可拖动边缘调整，范围 240–420"),
        ("总在最前", "开启", "覆盖其它窗口，但可设置“全屏应用时自动隐藏”"),
        ("自动隐藏", "开启", "鼠标移开 3 秒后折叠为细条"),
        ("开机自启", "开启", "登录 Windows 后自动运行，无启动动画"),
        ("最大常驻任务数", "8项", "超出后显示“还有 N 项”"),
    ]
    for lb, val, hint in rows:
        rrect(d, (PX, y, RX, y + 52), 8, fill=(250, 251, 253))
        txt(d, (PX + 16, y + 26), lb, F("r", 11.5), TXT, anchor="lm")
        txt(d, (PX + 160, y + 26), hint, F("l", 9.5), TXT3, anchor="lm")
        rrect(d, (RX - 150, y + 12, RX - 16, y + 40), 7, fill=CARD, outline=LINE)
        txt(d, (RX - 83, y + 26), val + " ▾", F("r", 10.5), TXT2, anchor="mm")
        y += 58

    # ---- 同步 ----
    y += 10
    d.line((PX, y, RX, y), fill=LINE)
    y += 18
    txt(d, (PX, y), "数据同步（可选）", F("b", 12.5))
    rrect(d, (RX - 64, y - 4, RX, y + 20), 12, fill=GREEN_L)
    txt(d, (RX - 32, y + 8), "已开启", F("r", 9), GREEN, anchor="mm")
    y += 30
    rrect(d, (PX, y, RX, y + 150), 10, fill=(250, 251, 253), outline=LINE)
    txt(d, (PX + 18, y + 18), "本地优先：所有数据先写入本地 SQLite，即使断网、不登录也能完整使用。",
        F("r", 11), TXT2)
    txt(d, (PX + 18, y + 44), "开启同步后，任务会双向映射到 Outlook 日历的一个独立日历（DayBar），",
        F("r", 11), TXT2)
    txt(d, (PX + 18, y + 66), "不污染你的主日历；关闭同步不影响本地数据。", F("r", 11), TXT2)
    # 账号行
    rrect(d, (PX + 18, y + 92, RX - 18, y + 132), 8, fill=CARD, outline=LINE)
    d.ellipse((PX + 32, y + 102, PX + 52, y + 122), fill=ACCENT_L)
    txt(d, (PX + 42, y + 112), "M", F("b", 10), ACCENT, anchor="mm")
    txt(d, (PX + 62, y + 112), "wpttt@outlook.com", F("r", 10.5), TXT, anchor="lm")
    txt(d, (PX + 240, y + 112), "上次同步 16:42 · 自动每 15 分钟", F("l", 9.5), TXT3, anchor="lm")
    rrect(d, (RX - 130, y + 100, RX - 30, y + 126), 7, fill=GRAY_L)
    txt(d, (RX - 80, y + 113), "重新授权", F("r", 9.5), TXT2, anchor="mm")

    save(img, os.path.join(OUT, "08_设置_常驻形态与同步.png"))


if __name__ == "__main__":
    build()

