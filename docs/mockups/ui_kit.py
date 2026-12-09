# -*- coding: utf-8 -*-
"""DayBar 交互草图 —— 公共绘制库"""
import os
from PIL import Image, ImageDraw, ImageFont

FONT_DIR = r"C:\Windows\Fonts"
_FONT_CACHE = {}


def F(weight, size):
    key = (weight, size)
    if key in _FONT_CACHE:
        return _FONT_CACHE[key]
    name = {"r": "msyh.ttc", "b": "msyhbd.ttc", "l": "msyhl.ttc"}[weight]
    f = ImageFont.truetype(os.path.join(FONT_DIR, name), int(round(size)))
    _FONT_CACHE[key] = f
    return f


BG = (243, 245, 249)
CARD = (255, 255, 255)
LINE = (226, 229, 236)
LINE2 = (238, 240, 245)
TXT = (30, 33, 40)
TXT2 = (104, 111, 126)
TXT3 = (156, 163, 176)
ACCENT = (67, 101, 240)
ACCENT_L = (233, 238, 255)
ACCENT_D = (48, 78, 210)
RED = (226, 74, 74)
RED_L = (255, 235, 235)
ORANGE = (240, 140, 46)
ORANGE_L = (255, 240, 226)
GREEN = (38, 160, 100)
GREEN_L = (229, 247, 238)
PURPLE = (135, 90, 240)
PURPLE_L = (240, 235, 255)
GRAY_L = (244, 246, 249)
GRAY_M = (232, 235, 240)
DARK = (26, 30, 38)

TAG_COLORS = {
    "工作": (ACCENT, ACCENT_L),
    "学习": (PURPLE, PURPLE_L),
    "生活": (GREEN, GREEN_L),
    "个人": (ORANGE, ORANGE_L),
}


def rrect(d, box, r, fill=None, outline=None, width=1):
    d.rounded_rectangle(box, radius=r, fill=fill, outline=outline, width=width)


def txt(d, xy, s, font, fill=TXT, anchor="la"):
    d.text(xy, s, font=font, fill=fill, anchor=anchor)


def tw(d, s, font):
    return d.textlength(s, font=font)


def card(img, box, r=12, fill=CARD, shadow=1):
    if shadow:
        sh = Image.new("RGBA", img.size, (0, 0, 0, 0))
        ds = ImageDraw.Draw(sh)
        x0, y0, x1, y1 = box
        for i in range(shadow * 2):
            ds.rounded_rectangle((x0, y0 + 2 + i, x1, y1 + 2 + i), radius=r,
                                 fill=(24, 36, 70, max(4, 10 - i * 3)))
        img.alpha_composite(sh)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle(box, radius=r, fill=fill, outline=LINE)
    return d


def new_canvas(w, h, bg=BG):
    img = Image.new("RGBA", (w, h), bg + (255,))
    return img, ImageDraw.Draw(img)


def pill(d, xy, s, font=None, fg=None, bg=None, padx=8, h=20):
    font = font or F("r", 10)
    fg = fg or TXT2
    bg = bg or GRAY_M
    x, y = xy
    w = tw(d, s, font)
    rrect(d, (x, y, x + w + padx * 2, y + h), h / 2, fill=bg)
    txt(d, (x + padx, y + h / 2), s, font, fg, anchor="lm")
    return x + w + padx * 2


def tag_pill(d, xy, tag, font=None):
    fg, bg = TAG_COLORS.get(tag, (TXT2, GRAY_M))
    return pill(d, xy, tag, font or F("l", 10), fg, bg, padx=7, h=19)


def chk(d, xy, size, done=False, color=ACCENT, ring=(186, 192, 204)):
    x, y = xy
    if done:
        rrect(d, (x, y, x + size, y + size), 4.5, fill=color)
        d.line((x + size * 0.25, y + size * 0.52, x + size * 0.43, y + size * 0.71),
               fill=(255, 255, 255), width=max(2, int(size * 0.12)))
        d.line((x + size * 0.43, y + size * 0.71, x + size * 0.77, y + size * 0.3),
               fill=(255, 255, 255), width=max(2, int(size * 0.12)))
    else:
        d.rounded_rectangle((x + 1, y + 1, x + size - 1, y + size - 1), radius=4.5,
                            fill=(255, 255, 255), outline=ring, width=1)


def toggle(d, xy, on, w=34, h=19):
    x, y = xy
    rrect(d, (x, y, x + w, y + h), h / 2, fill=ACCENT if on else (206, 211, 220))
    cx = x + w - h / 2 if on else x + h / 2
    d.ellipse((cx - h / 2 + 2, y + 2, cx + h / 2 - 2, y + h - 2), fill=(255, 255, 255))


def window_bar(d, box, title, subtitle=None, buttons=True, h=40):
    x0, y0, x1, y1 = box
    d.line((x0, y0 + h, x1, y0 + h), fill=LINE)
    txt(d, (x0 + 16, y0 + h / 2), title, F("b", 12.5), TXT2, anchor="lm")
    if subtitle:
        txt(d, (x0 + 16 + tw(d, title, F("b", 12.5)) + 10, y0 + h / 2), subtitle,
            F("l", 10.5), TXT3, anchor="lm")
    if buttons:
        for i, cx in enumerate((x1 - 22, x1 - 44, x1 - 66)):
            d.ellipse((cx - 4, y0 + h / 2 - 4, cx + 4, y0 + h / 2 + 4),
                      fill=(RED if i == 0 else (208, 213, 222)))
    return d


def note_box(d, box, lines, font=None, fill=(255, 255, 255), fg=(58, 64, 78), r=8):
    font = font or F("r", 11)
    x0, y0, x1, y1 = box
    rrect(d, box, r, fill=fill + ((238,) if len(fill) == 3 else ()), outline=(214, 219, 230))
    yy = y0 + 9
    for ln in lines:
        txt(d, (x0 + 11, yy), ln, font, fg)
        yy += font.size + 5
    return d


def connector(d, p0, p1, color=(150, 158, 175)):
    d.line((p0[0], p0[1], p1[0], p1[1]), fill=color, width=1)
    d.ellipse((p1[0] - 2, p1[1] - 2, p1[0] + 2, p1[1] + 2), fill=color)


def save(img, path):
    img.convert("RGB").save(path, quality=96)
    print("saved", path)
