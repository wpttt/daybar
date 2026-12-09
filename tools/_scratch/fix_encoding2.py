p = r"src\DayBar\Views\SidebarWindow.cs"
raw = open(p, "rb").read()
s = raw.decode("gbk", errors="replace")
print("FFFD after gbk decode:", s.count("\ufffd"))
try:
    back = s.encode("gbk", errors="replace")
    print("roundtrip equal:", back == raw)
    text = back.decode("utf-8", errors="replace")
    print("utf8 decode FFFD count:", text.count("\ufffd"))
    print("sample:", text[300:420].replace("\r\n", " | "))
except Exception as ex:
    print("ERR", ex)
