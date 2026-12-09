p = 'README.md'
s = open(p, encoding='utf-8').read()

old = '''- **尺寸自适应**：待办 ≈ 屏宽 1/6、月历 ≈ 屏宽 1/3（高约 宽×1.06+86）；字号放大时窗口自动加宽'''
new = '''- **尺寸自适应**：待办 ≈ 屏宽 1/6、月历 ≈ 屏宽 1/3（高约 宽×1.06+86）；字号放大时窗口按比例加宽，但永不超出工作区'''
assert old in s
s = s.replace(old, new)

old = '''- **锁定/解锁**：右下角小锁切换；解锁后可拖边缘与右下角自由缩放，锁定后不可动'''
new = '''- **锁定/解锁**：右下角小锁切换；解锁后按住**顶栏拖动移动**、拖**右下角小锁缩放**，锁定后不可动（修复了此前解锁后拖不动、比例错位的问题）
- **始终置顶**：常驻条创建晚于工作台，永远浮在其他窗口之上，不会被工作台或浏览器盖住'''
assert old in s
s = s.replace(old, new)

old = '''- **全部**：清单视图，勾选框只负责完成，不会误触打开编辑窗'''
new = '''- **全部**：清单视图，勾选框只负责完成，不会误触打开编辑窗
- 常驻条「已完成」分组按**完成时刻倒序**（最近做完的在最前），便于阶段性回看'''
assert old in s
s = s.replace(old, new)

old = '''```powershell
# 开发运行
dotnet run --project src/DayBar

# 构建
dotnet build src/DayBar -c Debug

# 发布单文件（需目标机安装 .NET 8 Desktop Runtime）
dotnet publish src/DayBar -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -o dist
```

已发布的可执行文件：`dist/DayBar.exe`。'''
new = '''```powershell
# 开发运行
dotnet run --project src/DayBar

# 构建
dotnet build src/DayBar -c Debug

# 发布绿色版（自带运行库目录，目标机无需安装任何东西）
dotnet publish src/DayBar -c Release -r win-x64 --self-contained false -o dist
```

已发布的程序：`dist/DayBar.exe`（同目录 dll 为运行库，需整体拷贝）。

> 不要用 `-p:PublishSingleFile=true` 打包：当前 XAML 资源在单文件模式下会报
> `No precompiled XAML found for DayBar.App`，启动即崩。'''
assert old in s
s = s.replace(old, new)

old = '''- M5：自然语言快捷录入 + 全局热键 + 提醒'''
new = '''- M5：自然语言快捷录入 + 全局热键 + 提醒
- 已完成任务「按周/按项目」归档视图（阶段性总结）'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)
print('ok')