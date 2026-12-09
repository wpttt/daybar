import ctypes, time, sys
u = ctypes.windll.user32
u.SetProcessDPIAware()
x1, y1, x2 = int(sys.argv[1]), int(sys.argv[2]), int(sys.argv[3])
u.SetCursorPos(x1, y1); time.sleep(0.25)
u.mouse_event(0x0002, 0, 0, 0, 0); time.sleep(0.15)
steps = 12
for i in range(1, steps + 1):
    u.SetCursorPos(x1 + (x2 - x1) * i // steps, y1); time.sleep(0.03)
time.sleep(0.15)
u.mouse_event(0x0004, 0, 0, 0, 0)
print('dragged', x1, y1, '->', x2, flush=True)