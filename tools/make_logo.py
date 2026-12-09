from PIL import Image, ImageDraw
import os

S = 1024
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

# 圆角矩形渐变底
top = (76, 111, 255)
bot = (122, 90, 248)
grad = Image.new("RGBA", (S, S))
gd = ImageDraw.Draw(grad)
for y in range(S):
    t = y / (S - 1)
    c = tuple(int(top[i] + (bot[i] - top[i]) * t) for i in range(3)) + (255,)
    gd.line([(0, y), (S, y)], fill=c)

mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([0, 0, S - 1, S - 1], radius=228, fill=255)
img.paste(grad, (0, 0), mask)
d = ImageDraw.Draw(img)

# 装订环
d.rounded_rectangle([318, 214, 402, 344], radius=30, fill=(255, 255, 255, 255))
d.rounded_rectangle([622, 214, 706, 344], radius=30, fill=(255, 255, 255, 255))

# 日历页
d.rounded_rectangle([214, 296, 810, 812], radius=88, fill=(255, 255, 255, 255))

# 页头色带
d.rounded_rectangle([214, 296, 810, 430], radius=88, fill=(233, 237, 254, 255))
d.rectangle([214, 386, 810, 430], fill=(233, 237, 254, 255))
d.rectangle([214, 430, 810, 434], fill=(214, 221, 250, 255))

# 日期点
for i, x in enumerate((330, 462, 594, 726)):
    d.ellipse([x - 26, 476, x + 26, 528], fill=(201, 211, 255, 255))

# 勾选
d.line([(374, 632), (484, 742), (676, 536)], fill=(67, 101, 240, 255), width=66, joint="curve")
for p in ((374, 632), (484, 742), (676, 536)):
    d.ellipse([p[0] - 33, p[1] - 33, p[0] + 33, p[1] + 33], fill=(67, 101, 240, 255))

os.makedirs(r"F:\GitProject\note\src\DayBar\Assets", exist_ok=True)
img.save(r"F:\GitProject\note\src\DayBar\Assets\logo.png")
img.resize((256, 256), Image.LANCZOS).save(r"F:\GitProject\note\src\DayBar\Assets\logo_256.png")
ico = img.resize((256, 256), Image.LANCZOS)
ico.save(r"F:\GitProject\note\src\DayBar\Assets\logo.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
# 预览拼图
prev = Image.new("RGBA", (600, 300), (246, 247, 250, 255))
prev.alpha_composite(img.resize((256, 256), Image.LANCZOS), (24, 24))
for i, s in enumerate((64, 40, 24, 16)):
    prev.alpha_composite(img.resize((s, s), Image.LANCZOS), (320 + i * 66, 40))
prev.save(r"F:\GitProject\note\docs\mockups\logo_preview.png")
print("ok")