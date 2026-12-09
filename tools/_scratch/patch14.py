p=r'tools/dumpwins.ps1'
s=open(p,encoding='utf-8-sig').read()
if 'GetForegroundWindow' not in s:
    s=s.replace('[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);',
                '[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);\n  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();')
    s=s.replace('foreach ($l in [MW]::Dump($p.Id)) { Write-Output "after $l" }',
                'foreach ($l in [MW]::Dump($p.Id)) { Write-Output "after $l" }\nWrite-Output ("foreground " + [MW]::GetForegroundWindow())')
    open(p,'w',encoding='utf-8-sig').write(s)
print('ok')