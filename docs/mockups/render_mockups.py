# -*- coding: utf-8 -*-
"""
桌面工作台 (暂名 DayBar) —— 交互草图渲染脚本
纯 Pillow 手绘 UI 线框/高保真草图，输出到 docs/mockups/*.png
运行: python render_mockups.py
"""
import os
from PIL import Image, ImageDraw, ImageFont

OUT = os.path.dirname(os.path.abspath(__file__))
FONT_DIR = r"C:\Windows\Fonts"


def F(name, size):
    m = {
        "r": os.path.join(FONT_DIR, "msyh.ttc"),
        "b": os.path.join(FONT_DIR, "msyhbd.ttc"),
        "l": os.path.join(FONT_DIR, "msyhl.ttc"),
    }
    return ImageFont.truetype(m[name], size)


# ---------- 配色 ----------
BG = (246, 247, 250)
CARD = (255, 255, 255)
LINE = (224, 227, 234)
TXT = (32, 35, 42)
TXT2 = (110, 117, 130)
TXT3 = (158, 165, 178)
ACCENT = (79, 110, 247)
ACCENT_L = (232, 236, 255)
RED = (232, 82, 82)
RED_L = (255, 236, 236)
ORANGE = (243, 146, 55)
ORANGE_L = (255, 241, 228)
GREEN = (46, 168, 106)
GREEN_L = (231, 247, 239)
GRAY_L = (240, 242, 246)
PURPLE = (139, 92, 246)

TAGS = {
    "工作": ACCENT,
    "学习": PURPLE,
    "生活": GREEN,
    "个人": ORANGE,
}


def rrect(d, box, r, fill=None, outline=None, width=1):
    d.rounded_rectangle(box, radius=r, fill=fill, outline=outline, width=width)


def text(d, xy, s, font, fill=TXT, anchor="lt"):
    d.text(xy, s, font=font, fill=fill, anchor=anchor)


def shadow_card(img, box, r=10, fill=CARD):
    sh = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ds = ImageDraw.Draw(sh)
    x0, y0, x1, y1 = box
    ds.rounded_rectangle((x0 + 1, y0 + 3, x1 + 1, y1 + 3), radius=r, fill=(30, 40, 70, 26))
    img.alpha_composite(sh)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle(box, radius=r, fill=fill)
    return d


def window_frame(d, box, title, r=12):
    x0, y0, x1, y1 = box
    rrect(d, box, r, fill=CARD, outline=LINE)
    d.line((x0, y0 + 34, x1, y0 + 34), fill=LINE)
    # 窗口按钮（自绘，无系统标题栏）
    for i, cx in enumerate((x1 - 22, x1 - 44, x1 - 66)):
        col = RED if i == 0 else TXT3
        d.ellipse((cx - 4, y0 + 15 - 4, cx + 4, y0 + 15 + 4), fill=col)
    text(d, (x0 + 14, y0 + 9), title, F("b", 12), TXT2)
    # 拖动条
    d.line((x0 + 6, y0 + 17, x0 + 6, y0 + 17), fill=TXT3)


def canvas(w, h, bg=BG):
    img = Image.new("RGBA", (w, h), bg + (255,))
    return img, ImageDraw.Draw(img)


def sticker(d, xy, s, font, fg, bg):
    x, y = xy
    w = d.textlength(s, font=font)
    rrect(d, (x, y, x + w + 16, y + 22), 11, fill=bg)
    text(d, (x + 8, y + 3), s, font, fg)


def checkbox(d, xy, size, done=True, color=ACCENT):
    x, y = xy
    rrect(d, (x, y, x + size, y + size), 4, fill=color if done else None,
          outline=None if done else (190, 196, 208), width=1)
    if done:
        d.line((x + size * 0.26, y + size * 0.52, x + size * 0.44, y + size * 0.7),
               fill=(255, 255, 255), width=2)
        d.line((x + size * 0.44, y + size * 0.7, x + size * 0.76, y + size * 0.32),
               fill=(255, 255, 255), width=2)


def header(d, w, title, sub=None, h=48, buttons=("快捷录入 ⌃⌥N",)):
    d.rectangle((0, 0, w, h), fill=CARD)
    d.line((0, h, w, h), fill=LINE)
    text(d, (18, 13), title, F("b", 16))
    if sub:
        text(d, (18 + d.textlength(title, font=F("b", 16)) + 12, 18), sub, F("l", 11), TXT3)
    x = w - 18
    for b in reversed(buttons):
        bw = d.textlength(b, font=F("r", 11)) + 22
        rrect(d, (x - bw, 11, x, 37), 8, fill=ACCENT if "⌃" in b else GRAY_L)
        text(d, (x - bw / 2, 17), b, F("r", 11), (255, 255, 255) if "⌃" in b else TXT2, anchor="mt")
        x -= bw + 8


def save(img, name):
    path = os.path.join(OUT, name)
    img.convert("RGB").save(path, quality=95)
    print("saved", path)


# =====================================================================
# 图 2：贴边竖条 —— 待办模式（默认形态）
# =====================================================================
def mock_sidebar_todo():
    W, H = 1160, 780
    # 背景：模拟桌面
    img = Image.new("RGB", (W, H), (28, 32, 44))
    bd = ImageDraw.Draw(img)
    bd.rectangle((0, 0, W, H), fill=(36, 41, 56))
    bd.ellipse((-160, -200, 620, 420), fill=(48, 58, 84))
    bd.ellipse((720, 380, 1400, 980), fill=(44, 54, 78))
    img = img.convert("RGBA")
    bd = ImageDraw.Draw(img)
    bd.rounded_rectangle((150, 110, 700, 700), radius=14, fill=(52, 58, 74))
    bd.rounded_rectangle((760, 180, 1120, 640), radius=14, fill=(52, 58, 74))
    text(bd, (170, 130), "（示意）其它应用窗口", F("r", 13), (130, 140, 160))

    # ---- 侧边竖条 ----
    SW = 300
    X0, Y0, X1, Y1 = W - SW - 10, 40, W - 10, H - 40
    shadow_card(img, (X0, Y0, X1, Y1), r=14)
    d = ImageDraw.Draw(img)
    rrect(d, (X0, Y0, X1, Y1), 14, outline=LINE)

    # 顶部：日期 + 操作
    d.ellipse((X0 + 14, Y0 + 14, X0 + 22, Y0 + 22), fill=GREEN)  # 贴边指示
    text(d, (X0 + 16, Y0 + 30), "12月8日", F("b", 20))
    text(d, (X0 + 16, Y0 + 58), "周一  今天", F("l", 11), TXT2)
    for i, (label, cx) in enumerate((("＋", X1 - 26), ("⚙", X1 - 58))):
        rrect(d, (cx - 15, Y0 + 16, cx + 15, Y0 + 44), 8,
              fill=ACCENT_L if i == 0 else GRAY_L)
        text(d, (cx, Y0 + 21), label, F("b", 15), ACCENT if i == 0 else TXT2, anchor="mt")

    # 提醒条
    rrect(d, (X0 + 12, Y0 + 86, X1 - 12, Y0 + 112), 8, fill=RED_L)
    d.ellipse((X0 + 20, Y0 + 95, X0 + 28, Y0 + 103), fill=RED)
    text(d, (X0 + 34, Y0 + 90), "10:00 项目评审会（还有 25 分钟）", F("r", 11), RED)

    y = Y0 + 124

    def group(title, cnt, items, expired=False):
        nonlocal y
        c = RED if expired else TXT2
        text(d, (X0 + 16, y), title, F("b", 12), c)
        text(d, (X0 + 16 + d.textlength(title, font=F("b", 12)) + 6, y), str(cnt), F("r", 11), TXT3)
        y += 22

    # 逾期
    group("逾期", "2", None, expired=True)
    for title, sub, tag in (("提交投标方案终稿", "原定 12/5", "工作"),
                            ("回复客户邮件", "原定 12/6", "工作")):
        rrect(d, (X0 + 12, y, X1 - 12, y + 52), 8, fill=RED_L)
        checkbox(d, (X0 + 22, y + 12), 16, done=False, color=(214, 120, 120))
        text(d, (X0 + 46, y + 9), title, F("r", 12.5), TXT)
        text(d, (X0 + 46, y + 30), "⏰ " + sub, F("l", 10), RED)
        tg = TAGS[tag]
        sticker(d, (X1 - 56, y + 8), tag, F("l", 9.5), tg, ACCENT_L if tg == ACCENT else GRAY_L)
        y += 58
    y += 6

    group("今天", "3", None)
    for title, sub, tag in (("汇报材料准备", "11:00-12:00", "工作"),
                            ("跟进供应商报价", "无期限 · 近期", "工作"),
                            ("健身", "19:30", "生活")):
        rrect(d, (X0 + 12, y, X1 - 12, y + 52), 8, fill=GRAY_L)
        checkbox(d, (X0 + 22, y + 12), 16, done=False)
        text(d, (X0 + 46, y + 9), title, F("r", 12.5), TXT)
        text(d, (X0 + 46, y + 30), sub, F("l", 10), TXT3)
        if tag == "工作":
            sticker(d, (X1 - 56, y + 8), tag, F("l", 9.5), ACCENT, ACCENT_L)
        y += 58
    y += 6

    group("本周", "2", None)
    for title, sub in (("整理季度复盘PPT", "12/10 周三"), ("预约体检", "12/12 周五")):
        rrect(d, (X0 + 12, y, X1 - 12, y + 44), 8, fill=GRAY_L)
        checkbox(d, (X0 + 22, y + 9), 16, done=False)
        text(d, (X0 + 46, y + 6), title, F("r", 12.5), TXT)
        text(d, (X0 + 46, y + 25), sub, F("l", 10), TXT3)
        y += 50

    # 已完成折叠
    y += 4
    rrect(d, (X0 + 12, y, X1 - 12, y + 30), 8, fill=(247, 248, 250))
    text(d, (X0 + 22, y + 8), "✓ 今天已完成 4 项", F("r", 11), TXT3)
    text(d, (X1 - 34, y + 8), "▾", F("r", 11), TXT3)

    # 底部：周期切换 + 统计
    by = Y1 - 62
    d.line((X0 + 12, by - 6, X1 - 12, by - 6), fill=LINE)
    for i, (lb, cx) in enumerate((("今天", X0 + 46), ("本周", X0 + 120), ("本月", X0 + 194))):
        w = 52
        rrect(d, (cx - w / 2, by, cx + w / 2, by + 24), 7,
              fill=ACCENT_L if i == 0 else None)
        text(d, (cx, by + 5), lb, F("b" if i == 0 else "r", 11), ACCENT if i == 0 else TXT2, anchor="mt")
    text(d, (X0 + 16, Y1 - 30), "本周完成 12 / 18   逾期 2", F("l", 10), TXT3)
    text(d, (X1 - 60, Y1 - 30), "展开主界面 →", F("r", 10), ACCENT)

    # 注释
    ann = ImageDraw.Draw(img)
    def note(x, yy, s):
        rrect(ann, (x - 250, yy, x - 8, yy + 26), 6, fill=(255, 255, 255, 235))
        ann.text((x - 244, yy + 7), s, font=F("r", 11), fill=(60, 66, 80))
        ann.line((x - 8, yy + 13, x, yy + 13), fill=(255, 255, 255), width=1)
    note(X0 - 6, Y0 + 86, "① 到期提醒直接置顶，无需点开")
    note(X0 - 6, Y0 + 124, "② 逾期 / 今天 / 本周自动分组")
    note(X0 - 6, Y0 + 330, "③ 无截止时间的任务归“近期”，")
    ann.text((X0 - 244, Y0 + 350), "   不催不标红，只在空闲时提示", font=F("l", 10), fill=(120, 126, 140))
    note(X0 - 6, Y1 - 92, "④ 打勾即完成，不用进主界面")
    note(X0 - 6, Y1 - 60, "⑤ 贴边竖条可一键折叠成 40px 细条")

    save(img, "mock_sidebar_todo.png")


if __name__ == "__main__":
    mock_sidebar_todo()
