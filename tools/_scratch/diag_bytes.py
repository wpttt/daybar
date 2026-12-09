import unicodedata

p = r"src\DayBar\Views\SidebarWindow.cs"
raw = open(p, "rb").read()
print("size", len(raw))

# find all invalid utf-8 positions
bad = []
i = 0
while i < len(raw):
    try:
        raw[i:].decode("utf-8")
        break
    except UnicodeDecodeError as e:
        pos = i + e.start
        bad.append(pos)
        i = pos + 1
print("invalid spots:", len(bad))
print("first 12 offsets:", bad[:12])

for pos in bad[:6]:
    lo = max(0, pos - 50)
    seg = raw[lo:pos + 50]
    print("---- offset", pos)
    print("bytes:", seg.hex())
    print("latin1:", seg.decode("latin1").replace("\r\n", " | "))

# show lines 540-560 using errors=replace to see structure
txt = raw.decode("utf-8", errors="replace")
lines = txt.split("\n")
for n in range(543, 556):
    print(f"{n+1}: {lines[n]!r}")
