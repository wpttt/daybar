import os, re

p = r"src\DayBar\Views\SidebarWindow.cs"
raw = open(p, "rb").read()
txt = raw.decode("utf-8", errors="surrogateescape")
lines = txt.split("\n")

MOJI = set("妗甯鎴锛銆閿缂鏂璁鍔鐐鍙宸鏈璺妫绫鏃棿鍦浜鍐鎵缃鍗鍏閫忔槑鍑")
report = []
out = []
for i, l in enumerate(lines):
    new = l
    if any(ch in MOJI for ch in l):
        try:
            new = l.encode("gbk", errors="strict").decode("utf-8", errors="strict")
            report.append(f"OK   {i+1}")
        except Exception as ex:
            try:
                new = l.encode("gbk", errors="replace").decode("utf-8", errors="replace")
                report.append(f"PART {i+1}: {new!r}")
            except Exception as ex2:
                report.append(f"FAIL {i+1}: {ex2!r}")
    if any("\ud800" <= ch <= "\udfff" for ch in new):
        new = "".join("?" if "\ud800" <= ch <= "\udfff" else ch for ch in new)
        report.append(f"SURR {i+1}: {new!r}")
    out.append(new)

tmp = p + ".tmp"
open(tmp, "w", encoding="utf-8", newline="").write("\n".join(out))
os.replace(tmp, p)

# verification: any remaining mojibake markers or '?'
res = open(p, encoding="utf-8", errors="replace").read()
report.append("leftover MOJI chars: " + str(sum(1 for ch in res if ch in MOJI)))
report.append("lines 18-19 now:")
for n in (18, 19):
    report.append(res.split("\n")[n - 1])
open(r"tools\repair_report.txt", "w", encoding="utf-8").write("\n".join(report))
