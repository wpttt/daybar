# -*- coding: utf-8 -*-
"""图2：贴边竖条 —— 待办模式（默认形态）"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))


def build():
    W, H = 1280, 840
    # ---------- 桌面背景 ----------
    img = Image.new("RGB", (W, H), (34, 39, 54))
    bd = ImageDraw.Draw(img)
    bd.rectangle((0, 0, W, H), fill=(33, 38, 53))
    bd.ellipse((-260, -300, 700, 520), fill=(44, 52, 76))
    bd.ellipse((640, 460, 1560, 1080), fill=(41, 48, 70))
    img = img.convert("RGBA")
    bd = ImageDraw.Draw(img)
    bd.rectangle((0, H - 48, W, H), fill=(30, 34, 48))          # 任务栏
    bd.rounded_rectangle((W / 2 - 120, H - 40, W / 2 + 120, H - 8), radius=6, fill=(46, 53, 70))
    for i in range(4):
        bd.rounded_rectangle((W / 2 - 96 + i * 52, H - 34, W / 2 - 72 + i * 52, H - 14),
                             radius=3, fill=(62, 72, 96))
    # 示意窗口
    bd.rounded_rectangle((120, 90, 720, 700), radius=12, fill=(48, 55, 74))
    txt(bd, (145, 112), "（示意）其它应用窗口：浏览器 / Office", F("r", 13), (124, 134, 156))
    bd.rounded_rectangle((780, 200, 1010, 620), radius=12, fill=(46, 53, 72))

    # ---------- 贴边竖条 ----------
    SW = 292
    X0, Y0, X1, Y1 = W - SW - 12, 56, W - 12, H - 64
    d = card(img, (X0, Y0, X1, Y1), r=14)

    # 顶部
    d.ellipse((X0 + 16, Y0 + 14, X0 + 23, Y0 + 21), fill=GREEN)
    txt(d, (X0 + 16, Y0 + 24), "12月8日", F("b", 21))
    txt(d, (X0 + 16, Y0 + 54), "周一 · 今天 · 晴 12°", F("l", 10.5), TXT2)
    rrect(d, (X1 - 40, Y0 + 16, X1 - 12, Y0 + 46), 8, fill=ACCENT_L)
    txt(d, ((X1 - 26), Y0 + 31), "＋", F("b", 16), ACCENT, anchor="mm")
    rrect(d, (X1 - 72, Y0 + 16, X1 - 46, Y0 + 46), 8, fill=GRAY_L)
    txt(d, ((X1 - 59), Y0 + 31), "⚙", F("r", 13), TXT2, anchor="mm")

    # 提醒条
    rrect(d, (X0 + 12, Y0 + 78, X1 - 12, Y0 + 104), 8, fill=RED_L)
    d.ellipse((X0 + 20, Y0 + 87, X0 + 27, Y0 + 94), fill=RED)
    txt(d, (X0 + 33, Y0 + 91), "10:00  项目评审会 · 还有 25 分钟", F("r", 10.5), RED, anchor="lm")

    y = Y0 + 114

    def group(title, cnt, color=TXT2):
        nonlocal y
        txt(d, (X0 + 16, y), title, F("b", 11.5), color)
        txt(d, (X0 + 16 + tw(d, title, F("b", 11.5)) + 6, y), cnt, F("r", 10.5), TXT3)
        y += 21

    # 逾期
    group("逾期", "2", RED)
    for title, sub in (("提交投标方案终稿", "原定 12/5 · 逾期 3 天"),
                       ("回复客户邮件", "原定 12/6 · 逾期 2 天")):
        rrect(d, (X0 + 12, y, X1 - 12, y + 50), 8, fill=RED_L)
        chk(d, (X0 + 22, y + 12), 16, color=RED)
        txt(d, (X0 + 46, y + 8), title, F("r", 12))
        txt(d, (X0 + 46, y + 28), sub, F("l", 10), RED)
        y += 56
    y += 4

    # 今天
    group("今天", "3")
    for title, sub, tag in (("汇报材料准备", "11:00–12:00", "工作"),
                            ("跟进供应商报价", "无期限 · 近期任务", "工作"),
                            ("健身", "19:30", "生活")):
        rrect(d, (X0 + 12, y, X1 - 12, y + 50), 8, fill=GRAY_L)
        chk(d, (X0 + 22, y + 12), 16)
        txt(d, (X0 + 46, y + 8), title, F("r", 12))
        sub_color = TXT2 if sub.startswith(("无期限",)) else TXT3
        txt(d, (X0 + 46, y + 28), sub, F("l", 10), sub_color)
        if tag == "工作":
            tag_pill(d, (X1 - 54, y + 7), tag)
        y += 56
    y += 4

    # 本周
    group("本周", "2")
    for title, sub in (("整理季度复盘 PPT", "12/10 周三"),
                       ("预约体检", "12/12 周五")):
        rrect(d, (X0 + 12, y, X1 - 12, y + 44), 8, fill=GRAY_L)
        chk(d, (X0 + 22, y + 9), 16)
        txt(d, (X0 + 46, y + 6), title, F("r", 12))
        txt(d, (X0 + 46, y + 25), sub, F("l", 10), TXT3)
        y += 50

    # 已完成
    y += 2
    rrect(d, (X0 + 12, y, X1 - 12, y + 28), 8, fill=(249, 250, 252))
    txt(d, (X0 + 22, y + 14), "✓ 今天已完成 4 项", F("r", 10.5), TXT3, anchor="lm")
    txt(d, (X1 - 26, y + 14), "▾", F("r", 10.5), TXT3, anchor="mm")

    # 底部
    by = Y1 - 66
    d.line((X0 + 12, by - 8, X1 - 12, by - 8), fill=LINE)
    for i, (lb, cx) in enumerate((("今天", X0 + 52), ("本周", X0 + 120), ("本月", X0 + 188))):
        on = i == 0
        rrect(d, (cx - 26, by, cx + 26, by + 24), 7, fill=ACCENT_L if on else None)
        txt(d, (cx, by + 12), lb, F("b" if on else "r", 11), ACCENT if on else TXT2, anchor="mm")
    txt(d, (X0 + 16, Y1 - 30), "本周完成 12 / 18 · 逾期 2", F("l", 9.5), TXT3)
    txt(d, (X1 - 16, Y1 - 30), "打开主界面 →", F("r", 9.5), ACCENT, anchor="ra")

    # ---------- 标注 ----------
    def note(x_anchor, y_anchor, lines, side="left"):
        """x_anchor 为卡片左边缘; 标注框落在左侧"""
        box_w = 236
        box_h = 12 + len(lines) * 15
        bx1 = x_anchor - 26
        bx0 = bx1 - box_w
        by0 = y_anchor
        note_box(d, (bx0, by0, bx1, by0 + box_h), lines, F("r", 10.5))
        connector(d, (bx1, by0 + box_h / 2), (x_anchor, y_anchor + box_h / 2 - (y_anchor - y_anchor)))
        return

    # ① 提醒条
    bx1 = X0 - 24
    nb = (bx1 - 244, Y0 + 74, bx1, Y0 + 112)
    note_box(d, nb, ["① 到期提醒直接置顶", "    无需点开任何窗口"], F("r", 10.5))
    connector(d, (bx1, nb[1] + 19), (X0 + 2, Y0 + 91))

    # ② 逾期分组
    nb = (bx1 - 244, Y0 + 140, bx1, Y0 + 194)
    note_box(d, nb, ["② 逾期 / 今天 / 本周", "    自动分组，逾期标红"], F("r", 10.5))
    connector(d, (bx1, nb[1] + 27), (X0 + 2, Y0 + 175))

    # ③ 无截止期
    nb = (bx1 - 244, Y0 + 390, bx1, Y0 + 470)
    note_box(d, nb, ["③ 无截止时间的任务", "    归“近期运行中”，", "    不催不标红，只轻度提示"], F("r", 10.5))
    connector(d, (bx1, nb[1] + 40), (X0 + 2, Y0 + 430))

    # ④ 打勾
    nb = (bx1 - 244, Y1 - 168, bx1, Y1 - 128)
    note_box(d, nb, ["④ 打勾即完成，不必进主界面"], F("r", 10.5))
    connector(d, (bx1, nb[1] + 20), (X0 + 2, Y1 - 148))

    # ⑤ 折叠
    nb = (bx1 - 244, Y1 - 96, bx1, Y1 - 48)
    note_box(d, nb, ["⑤ 可一键折叠为 40px 细条，", "    鼠标悬停自动展开"], F("r", 10.5))
    connector(d, (bx1, nb[1] + 24), (X0 + 2, Y1 - 72))

    save(img, os.path.join(OUT, "02_贴边竖条_待办模式.png"))


if __name__ == "__main__":
    build()
