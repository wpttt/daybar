p = 'src/DayBar/Views/SettingsView.cs'
s = open(p, encoding='utf-8').read()

old = '''"锁定后不可拖动/缩放；解锁后可按住顶栏拖动、拖右下角改变大小。常驻条始终贴在桌面最底层，不会盖住其他窗口。"'''
new = '''"锁定后不可拖动/缩放；解锁后可按住顶栏拖动、拖右下角改变大小。常驻条始终浮在其他窗口之上（不会被工作台或浏览器盖住），点到它就临时压到最前。"'''
assert old in s
s = s.replace(old, new)

old2 = '''"默认 34%，配合下方的模糊度可以做到「几乎看不见但随时能扫一眼」。"'''
new2 = '''"默认 67%，配合下方的模糊度可以做到「几乎看不见但随时能扫一眼」。"'''
assert old2 in s
s = s.replace(old2, new2)
open(p, 'w', encoding='utf-8').write(s)
print('ok')