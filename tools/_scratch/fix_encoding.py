import sys

p = r"src\DayBar\Views\SidebarWindow.cs"
raw = open(p, "rb").read()
s = raw.decode("utf-8", errors="replace")
print("replacement chars:", s.count("\ufffd"))
try:
    back = s.encode("gbk", errors="strict")
    print("re-encoded bytes:", len(back))
    text = back.decode("utf-8", errors="strict")
    print("decoded ok, sample:", text[280:360].replace("\n", " | "))
    open(p, "wb").write(back)
    print("WROTE RECOVERED")
except Exception as ex:
    print("FAILED:", ex)
