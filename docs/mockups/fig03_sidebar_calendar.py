# -*- coding: utf-8 -*-
"""图3：贴边竖条 —— 迷你月历模式"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))


def build():
    W, H = 1280, 840
    img = Image.new("RGB", (W, H), (34, 39, 54))
    bd = ImageDraw.Draw(img)
    bd.rectangle((0, 0, W, H), fill=(33, 38, 53))
    bd.ellipse((-260, -300, 700, 520), fill=(44, 52, 76))
    bd.ellipse((640, 460, 1560, 1080), fill=(41, 48, 70))
    img = img.convert("RGBA")
    bd = ImageDraw.Draw(img)
    bd.rectangle((0, H - 48, W, H), fill=(30, 34, 48))
    bd.ellipse((-260, -300, 700, 520), fill=(44, 52, 76))
    bd.rounded_rectangle((120, 90, 760, 700), radius=12, fill=(48, 55, 74))
    txt(bd, (145, 112), "（示意）其它应用窗口", F("r", 13), (124, 134, 156))

    SW = 300
    X0, Y0, X1, Y1 = W - SW - 12, 40, W - 12, H - 48 - 16
    d = card(img, (X0, Y0, X1, Y1), r=14)

    # 月份导航
    rrect(d, (X0 + 12, Y0 + 12, X1 - 12, Y0 + 46), 8, fill=GRAY_L)
    txt(d, (X0 + 30, Y0 + 29), "‹", F("b", 15), TXT2, anchor="mm")
    txt(d, ((X0 + X1) / 2 - 10, Y0 + 29), "2026年 12月", F("b", 13), TXT, anchor="mm")
    txt(d, (X1 - 26, Y0 + 29), "›", F("b", 15), TXT2, anchor="mm")
    rrect(d, (X1 - 58, Y0 + 20, X1 - 36, Y0 + 38), 6, fill=ACCENT_L)
    txt(d, (X1 - 47, Y0 + 29), "今", F("r", 9.5), ACCENT, anchor="mm")

    # 星期头
    wd = ["一", "二", "三", "四", "五", "六", "日"]
    cell_w = (X1 - X0 - 24) / 7
    gy = Y0 + 58
    for i, s in enumerate(wd):
        cx = X0 + 12 + cell_w * i + cell_w / 2
        txt(d, (cx, gy + 8), s, F("r", 9.5), TXT3, anchor="mm")

    # 2026-12：12/1 周二
    start_offset = 1  # 周一为空，周二为 1 号
    # 任务分布：日 -> [(颜色, 文字)]
    events = {
        2: [(ACCENT, "评审")],
        3: [(ACCENT, "汇报"), (GREEN, "")],
        5: [(ACCENT, "投标")],
        8: [(RED, ""), (ACCENT, ""), (PURPLE, "")],
        10: [(ACCENT, "复盘")],
        12: [(GREEN, "体检")],
        15: [(ORANGE, "")],
        18: [(ACCENT, "")],
        22: [(PURPLE, "")],
        24: [(ACCENT, "总结")],
        29: [(ACCENT, "")],
    }
    rows = 6
    cell_h = 52
    day = 1
    today = 8
    for r in range(rows):
        for c in range(7):
            idx = r * 7 + c
            if idx < start_offset:
                continue
            if day > 31:
                break
            x = X0 + 12 + cell_w * c
            y = gy + 22 + r * cell_h
            is_today = day == today
            if is_today:
                rrect(d, (x + 2, y, x + cell_w - 2, y + cell_h - 4), 8, fill=ACCENT_L)
                d.line((x + 4, y, x + cell_w - 4, y), fill=ACCENT, width=2)
            cx = x + cell_w / 2
            num_col = ACCENT if is_today else (TXT if c < 5 else TXT2)
            txt(d, (cx, y + 13), str(day), F("b" if is_today else "r", 12.5), num_col, anchor="mm")
            if day in events:
                evs = events[day]
                # 用色点表示任务
                n = len(evs)
                dot_y = y + 30
                span = (n - 1) * 8
                for k, (col, label) in enumerate(evs):
                    dx = cx - span / 2 + k * 8
                    d.ellipse((dx - 4, dot_y - 4, dx + 4, dot_y + 4),
                              fill=(255, 255, 255), outline=col, width=2)
                # 有文字的（首个）显示一次
                lab = next((l for col, l in evs if l), None)
                if lab:
                    txt(d, (cx, y + 30), "", F("r", 9), col)
            # 超出部分用小色点
            day += 1

    # 日期下方文字替代：单独渲染每个有 label 的格子文字太大，改为图例
    my = gy + 22 + rows * cell_h + 12
    d.line((X0 + 12, my - 10, X1 - 12, my - 10), fill=LINE)

    # 选中日 8 号的任务列表
    txt(d, (X0 + 16, my), "12月8日 · 周一", F("b", 12), TXT)
    txt(d, (X1 - 16, my + 1), "3 项", F("l", 10), TXT3, anchor="ra")
    ly = my + 22
    for title, tag, done in (("项目评审会 10:00", "工作", False),
                             ("汇报材料准备", "工作", False),
                             ("健身 19:30", "生活", False)):
        rrect(d, (X0 + 12, ly, X1 - 12, ly + 40), 7, fill=GRAY_L)
        chk(d, (X0 + 22, ly + 12), 15, done=done)
        txt(d, (X0 + 44, ly + 11), title, F("r", 11.5))
        if tag == "工作":
            tag_pill(d, (X1 - 52, ly + 10), tag, F("l", 9.5))
        ly += 45

    # 底部图例
    by = Y1 - 40
    d.line((X0 + 12, by - 10, X1 - 12, by - 10), fill=LINE)
    for i, (s, col) in enumerate((("工作", ACCENT), ("学习", PURPLE), ("生活", GREEN), ("个人", ORANGE))):
        cx = X0 + 24 + i * 62
        d.ellipse((cx - 5, by + 2, cx + 3, by + 10), outline=col, width=2)
        txt(d, (cx + 9, by + 2), s, F("l", 9.5), TXT2)

    # 标注
    bx1 = X0 - 24

    def ann(box_y, box_h, lines, target_y):
        nb = (bx1 - 250, box_y, bx1, box_y + box_h)
        note_box(d, nb, lines, F("r", 10.5))
        connector(d, (bx1, box_y + box_h / 2), (X0 + 2, target_y))

    ann(Y0 + 4, 44, ["① 左右箭头切月，点“今”回到今天",
                      "    在月历上滚轮滚动也切月"], Y0 + 29)
    ann(Y0 + 128, 58, ["② 每个任务一个空心色点，",
                        "    颜色=分类；今天高亮加蓝顶边",
                        "    点任意日期，下方列出当天任务"], Y0 + 170)
    ann(Y0 + 320, 74, ["③ 有截止日期的任务才会出现在",
                        "    月历上；无截止期的近期待办",
                        "    只在“待办模式”里，避免日历噪点",
                        "    过多"], Y0 + 350)
    ann(Y1 - 120, 40, ["④ 下方图例可点击筛选分类"], Y1 - 100)
    ann(Y1 - 60, 44, ["⑤ 同一套数据，随时切换待办 / 月历"], Y1 - 40)

    save(img, os.path.join(OUT, "03_贴边竖条_月历模式.png"))


if __name__ == "__main__":
    build()
