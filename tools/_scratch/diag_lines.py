p = r"src\DayBar\Views\SidebarWindow.cs"
raw = open(p, "rb").read()
txt = raw.decode("utf-8", errors="replace")
lines = txt.split("\n")
out = [f"total lines {len(lines)}"]
bad = [(i, l) for i, l in enumerate(lines) if "\ufffd" in l]
out.append(f"damaged lines: {len(bad)}")
for i, l in bad:
    out.append(f"--- line {i+1}: {l!r}")
open(r"tools\diag_out.txt", "w", encoding="utf-8").write("\n".join(out))
