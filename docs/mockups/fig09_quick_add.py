# -*- coding: utf-8 -*-
"""图9：全局热键快捷录入 —— 自然语言解析"""
import os
from PIL import Image, ImageDraw
from ui_kit import *

OUT = os.path.dirname(os.path.abspath(__file__))


def build():
    W, H = 1280, 760
    img = Image.new("RGB", (W, H), (33, 38, 53))
    bd = ImageDraw.Draw(img)
    bd.ellipse((-260, -300, 700, 520), fill=(45, 53, 77))
    bd.ellipse((900, 400, 1700, 1000), fill=(42, 50, 72))
    img = img.convert("RGBA")
    d = ImageDraw.Draw(img)

    # 背景桌面窗口
    d.rounded_rectangle((30, 620, 228, 730), radius=10, fill=(44, 50, 68))
    txt(d, (44, 644), "（示意）任意应用中", F("r", 11), (108, 118, 140))
    txt(d, (44, 664), "按下 Ctrl+Alt+N", F("r", 11), (108, 118, 140))

    # ---------- 快捷录入面板 ----------
    X0, Y0, X1, Y1 = 260, 150, 1020, 400
    card(img, (X0, Y0, X1, Y1), r=16)

    # 输入区
    rrect(d, (X0 + 20, Y0 + 20, X1 - 20, Y0 + 78), 10, fill=(250, 251, 253), outline=ACCENT)
    txt(d, (X0 + 38, Y0 + 38), "明天下午3点评审会 #工作 !高  /周报", F("r", 15), TXT)
    txt(d, (X0 + 38 + tw(d, "明天下午3点评审会 #工作 !高  /周报", F("r", 15)), Y0 + 38),
        "│", F("r", 15), ACCENT)

    # 解析结果（chips）
    y = Y0 + 96
    txt(d, (X0 + 24, y - 2), "识别", F("l", 9.5), TXT3)
    chips = [
        ("时间", "12/9 15:00–16:00", ACCENT, ACCENT_L),
        ("分类", "工作", PURPLE, PURPLE_L),
        ("优先级", "高", RED, RED_L),
        ("项目", "周报", ORANGE, ORANGE_L),
    ]
    cx = X0 + 70
    for lb, val, fg, bg in chips:
        w = tw(d, f"{lb}  {val}", F("r", 10.5)) + 18
        rrect(d, (cx, y - 6, cx + w, y + 18), 12, fill=bg)
        txt(d, (cx + 9, y - 5), lb, F("l", 9), fg)
        txt(d, (cx + 9 + tw(d, lb, F("l", 9)) + 6, y - 5), val, F("r", 10), fg)
        cx += w + 8

    # 下拉候选
    y += 36
    rrect(d, (X0 + 20, y, X1 - 20, y + 52), 10, fill=(250, 251, 253))
    txt(d, (X0 + 34, y + 10), "创建新任务「明天下午3点评审会」", F("r", 11), TXT)
    txt(d, (X0 + 34, y + 28), "时间 12/9 15:00 · 分类 工作 · 优先级 高", F("l", 9.5), TXT3)
    txt(d, (X1 - 30, y + 18), "Enter", F("r", 9.5), TXT3, anchor="rm")

    # 底部提示
    by = Y1 - 34
    d.line((X0 + 20, by - 10, X1 - 20, by - 10), fill=LINE)
    tips = [("Enter 创建", TXT3), ("Tab 补全", TXT3), ("#分类", TXT3), ("!优先级", TXT3),
            ("/项目", TXT3), ("@无期限", ACCENT)]
    tx = X0 + 24
    for s, col in tips:
        txt(d, (tx, by), s, F("r", 9.5), col)
        tx += tw(d, s, F("r", 9.5)) + 20

    # ---------- 语法说明卡 ----------
    y = Y0 + 280
    card(img, (X0, y, X1, y + 190), r=12)
    txt(d, (X0 + 24, y + 18), "一句话录入语法", F("b", 12.5))
    rules = [
        ("明天 / 后天 / 周三 / 12/9 15:00", "时间（可省略，省略即“最近完成即可”）"),
        ("@无期限", "明确标为无截止时间的近期任务"),
        ("#工作 #学习 #生活 #个人", "分类"),
        ("!高 !中 !低", "优先级"),
        ("/项目名", "关联项目（可自建）"),
        ("重复：每天 / 每周一 / 每月1号", "生成重复任务（可选）"),
    ]
    ry = y + 46
    for a, b in rules:
        rrect(d, (X0 + 24, ry, X0 + 272, ry + 22), 5, fill=GRAY_L)
        txt(d, (X0 + 32, ry + 11), a, F("r", 9.5), TXT2, anchor="lm")
        txt(d, (X0 + 288, ry + 11), b, F("l", 9.5), TXT3, anchor="lm")
        ry += 24

    # ---------- 标注 ----------
    def note(box, lines, target):
        note_box(d, box, lines, F("r", 10.5))
        tx_ = box[0] if box[0] > target[0] else box[2]
        connector(d, (tx_, (box[1] + box[3]) / 2), target)

    note((1036, 150, 1256, 194), ["① 任何界面按下即唤出", "    不用切窗口"], (X1, Y0 + 60))
    note((1036, 250, 1256, 308), ["② 解析结果实时回显", "    可点 chip 改，避免猜错"], (X1 - 40, Y0 + 110))
    note((1036, 350, 1256, 408), ["③ 回车即建，焦点自动回到", "    原来的应用"], (X1 - 40, Y0 + 168))

    save(img, os.path.join(OUT, "09_快捷录入_自然语言.png"))


if __name__ == "__main__":
    build()



