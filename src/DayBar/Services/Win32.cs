using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace DayBar.Services;

/// <summary>
/// 常驻条需要的少数原生窗口能力（Avalonia 没有直接暴露）：
///  · 沉到桌面最底层（HWND_BOTTOM），不抢焦点、不抢 z 序；
///  · 窗口本身不激活（WS_EX_NOACTIVATE），点它不会让当前程序失焦；
///  · 可选的系统级模糊（Windows 10/11 的 ACCENT_ENABLE_BLURBEHIND）。
/// </summary>
public static class Win32
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const long WS_EX_TOOLWINDOW = 0x00000080;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;

    private static readonly IntPtr HWND_BOTTOM = new(1);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [StructLayout(LayoutKind.Sequential)]
    private struct ACCENTPOLICY
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINCOMPATTRDATA
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WINCOMPATTRDATA data);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>常驻条用的句柄缓存，避免每次都反射取 Hwnd。</summary>
    private static IntPtr HandleOf(Window w)
    {
        try
        { return w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero; }
        catch { return IntPtr.Zero; }
    }

    /// <summary>把窗口压到所有普通窗口之下（桌面壁纸之上）。</summary>
    public static void Sink(Window w)
    {
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return;
        try
        {
            SetWindowPos(h, HWND_BOTTOM, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        catch { /* 原生调用失败不影响功能 */ }
    }

    /// <summary>
    /// 拖动时直接挪窗口：绕开 Avalonia 的异步 Position 反馈，拖起来不抖不闪。
    /// </summary>
    public static void MoveTo(Window w, int x, int y)
    {
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return;
        try
        {
            SetWindowPos(h, IntPtr.Zero, x, y, 0, 0,
                SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        catch { }
    }

    /// <summary>直接改窗口物理像素尺寸：不激活/无边框窗口对 Width 属性的响应常常不即时，这里兜底。</summary>
    public static void ResizeTo(Window w, int pxWidth, int pxHeight)
    {
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return;
        try
        {
            SetWindowPos(h, IntPtr.Zero, 0, 0, Math.Max(80, pxWidth), Math.Max(80, pxHeight),
                SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        catch { }
    }

    /// <summary>不激活 + 不出现在 Alt+Tab（ToolWindow），适合桌面常驻小部件。</summary>
    public static void MakeNonActivating(Window w)
    {
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return;
        try
        {
            long style = IntPtr.Size == 8 ? GetWindowLongPtr64(h, GWL_EXSTYLE).ToInt64() : GetWindowLong32(h, GWL_EXSTYLE);
            style |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            if (IntPtr.Size == 8)
                SetWindowLongPtr64(h, GWL_EXSTYLE, new IntPtr(style));
            else
                SetWindowLong32(h, GWL_EXSTYLE, (int)style);
        }
        catch { }
    }

    public static void ClearNonActivating(Window w)
    {
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return;
        try
        {
            long style = IntPtr.Size == 8 ? GetWindowLongPtr64(h, GWL_EXSTYLE).ToInt64() : GetWindowLong32(h, GWL_EXSTYLE);
            style &= ~WS_EX_NOACTIVATE;
            if (IntPtr.Size == 8)
                SetWindowLongPtr64(h, GWL_EXSTYLE, new IntPtr(style));
            else
                SetWindowLong32(h, GWL_EXSTYLE, (int)style);
        }
        catch { }
    }

    /// <summary>
    /// 透明窗 + 系统模糊。level：0 关闭；1 简单模糊；2 亚克力；3 带噪声的亚克力（Win11 观感）。
    /// 参数 radius 只影响我们自绘的卡片底色（见 SidebarWindow），这里只负责把背后的桌面糊掉。
    /// </summary>
    public static bool ApplyBlur(Window w, int level, int radius)
    {
        if (level <= 0)
            return ClearBlur(w);
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return false;
        try
        {
            var accent = new ACCENTPOLICY
            {
                AccentState = level switch { >= 3 => 4 /* ACCENT_ENABLE_ACRYLICBLURBEHIND_WIN11 */, 2 => 4, _ => 3 },
                AccentFlags = 0x20 | 0x40 | 0x80 | 0x100,
                GradientColor = unchecked((int)0x00FFFFFF),
                AnimationId = 0,
            };
            var size = Marshal.SizeOf<ACCENTPOLICY>();
            var ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WINCOMPATTRDATA { Attribute = 19 /* WCA_ACCENT_POLICY */, Data = ptr, SizeOfData = size };
            var hr = SetWindowCompositionAttribute(h, ref data);
            Marshal.FreeHGlobal(ptr);
            _ = radius;
            return hr != 0;
        }
        catch { return false; }
    }

    public static bool ClearBlur(Window w)
    {
        var h = HandleOf(w);
        if (h == IntPtr.Zero)
            return false;
        try
        {
            var accent = new ACCENTPOLICY { AccentState = 0 };
            var size = Marshal.SizeOf<ACCENTPOLICY>();
            var ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WINCOMPATTRDATA { Attribute = 19, Data = ptr, SizeOfData = size };
            var hr = SetWindowCompositionAttribute(h, ref data);
            Marshal.FreeHGlobal(ptr);
            return hr != 0;
        }
        catch { return false; }
    }
}

/// <summary>
/// 全局低级鼠标钩子：只在右键菜单打开期间挂上，用来实现「点窗体之外任何位置都关菜单」。
/// 低级钩子回调运行在安装线程（UI 线程）上，事件里只做轻量判断，真正的 UI 操作由调用方 Post。
/// </summary>
public sealed class GlobalMouseHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private readonly HookProc _proc;   // 保引用：被 GC 回收会导致回调悬空
    private IntPtr _handle;

    /// <summary>任意键按下（坐标为屏幕物理像素）。</summary>
    public event Action<PixelPoint>? Down;

    public GlobalMouseHook()
    {
        _proc = Callback;
        _handle = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_handle == IntPtr.Zero)
            throw new InvalidOperationException("SetWindowsHookEx(WH_MOUSE_LL) failed: " + Marshal.GetLastWin32Error());
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == WM_LBUTTONDOWN || wParam == WM_RBUTTONDOWN))
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                Down?.Invoke(new PixelPoint(info.pt.X, info.pt.Y));
            }
            catch { }
        }
        return CallNextHookEx(_handle, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
            return;
        try
        { UnhookWindowsHookEx(_handle); }
        catch { }
        _handle = IntPtr.Zero;
    }
}

/// <summary>全局热键：Ctrl + Alt + &lt;key&gt;（低级键盘钩子实现，不占用系统 RegisterHotKey 名额）。</summary>
public sealed class GlobalKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    private readonly HookProc _proc;
    private readonly int _vk;
    private IntPtr _handle;
    private DateTime _lastFire = DateTime.MinValue;

    public event Action? Triggered;

    public GlobalKeyHook(int virtualKey)
    {
        _vk = virtualKey;
        _proc = Callback;
        _handle = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_handle == IntPtr.Zero)
            throw new InvalidOperationException("SetWindowsHookEx(WH_KEYBOARD_LL) failed: " + Marshal.GetLastWin32Error());
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
        {
            try
            {
                int vk = Marshal.ReadInt32(lParam);
                bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                if (vk == _vk && ctrl && alt && (DateTime.Now - _lastFire).TotalMilliseconds > 500)
                {
                    _lastFire = DateTime.Now;
                    Triggered?.Invoke();
                }
            }
            catch { }
        }
        return CallNextHookEx(_handle, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
            return;
        try
        { UnhookWindowsHookEx(_handle); }
        catch { }
        _handle = IntPtr.Zero;
    }
}
