import ctypes, time, sys
u = ctypes.windll.user32
u.SetProcessDPIAware()
x1, y1, x2, y2 = (round(int(v) * 1.5) for v in sys.argv[1:5])  # 虚拟坐标(150% 缩放) -> 物理像素
u.SetCursorPos(x1, y1); time.sleep(0.3)
u.mouse_event(0x0002, 0, 0, 0, 0); time.sleep(0.2)
steps = 20
for i in range(1, steps + 1):
    u.SetCursorPos(x1 + (x2 - x1) * i // steps, y1 + (y2 - y1) * i // steps)
    time.sleep(0.04)
time.sleep(0.25)
u.mouse_event(0x0004, 0, 0, 0, 0)
print('dragged', (x1, y1), '->', (x2, y2), flush=True)