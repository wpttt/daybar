p = r"src\DayBar\Views\SidebarWindow.cs"
lines = open(p, encoding="utf-8").read().split("\n")
want = [18, 19, 64, 152, 160, 189, 190, 240, 291, 317, 341, 344, 350, 353, 368, 397, 427, 438, 465, 485, 486, 489, 533, 536, 539, 546, 547, 548, 550, 551, 573, 586, 597, 598, 607, 637, 641, 681]
out = []
for n in want:
    out.append(f"{n}| {lines[n-1]}")
open(r"tools\damaged_lines.txt", "w", encoding="utf-8").write("\n".join(out))
