p='src/DayBar/Views/SidebarWindow.cs'
s=open(p,encoding='utf-8').read()
old='''        Opened += (_, _) =>
        {
            ApplyChrome();
            ApplyLook();'''
new='''        Opened += (_, _) =>
        {
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1")
                Log.Err("BarDebug", new Exception($"bounds={Bounds} pos={Position} screens={Screens.ScreenCount} primary={Screens.Primary?.Bounds} wa={Screens.Primary?.WorkingArea} sc={Screens.Primary?.Scaling}"));
            ApplyChrome();
            ApplyLook();'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)
print("ok")