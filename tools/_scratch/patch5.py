p='src/DayBar/Views/SettingsView.cs'
s=open(p,encoding='utf-8').read()

old='''    private static void SetBarTint(MainViewModel vm, int mode)
    {
        vm.Settings.SidebarTintMode = mode;
        vm.SaveSettings();
    }'''
new='''    private static void SetBarTint(MainViewModel vm, int mode)
    {
        vm.Settings.SidebarTintMode = mode;
        vm.SaveSettings();
        // 常驻条的主色跟着一起换，并重建设置页让选中态同步
        vm.NotifySettings();
    }'''
assert old in s
s=s.replace(old,new)
open(p,'w',encoding='utf-8').write(s)
print("ok")