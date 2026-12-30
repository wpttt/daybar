using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace DayBar.Services;

/// <summary>
/// 常驻条的「毛玻璃」背景：把桌面壁纸里对应窗口的那一块裁下来自己糊一遍。
/// 常驻条压在桌面最底层，只有桌面上没有别的窗口时它才可见 —— 这时它背后就是壁纸，
/// 所以「裁壁纸 + 高斯模糊」和真实的系统模糊观感一致，而且模糊半径可以随设置任意调。
/// （系统 API 的 SetWindowCompositionAttribute 在透明分层窗口上不生效，实测完全没变化。）
/// </summary>
public static class Backdrop
{
    private static byte[]? _src;
    private static int _sw, _sh;
    private static string? _sig = "\0";

    private static string? WallpaperPath()
    {
        try
        {
            var reg = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
            if (!string.IsNullOrWhiteSpace(reg) && File.Exists(reg))
                return reg;
        }
        catch { }
        try
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
            if (File.Exists(p))
                return p;
        }
        catch { }
        return null;
    }

    /// <summary>
    /// 当前壁纸文件的指纹（路径 + 大小 + 修改时间）：用户换了壁纸（或系统轮换壁纸更新了 TranscodedWallpaper），
    /// 指纹就会变。调用方据此判断要不要重裁背景。
    /// </summary>
    public static string? WallpaperSignature() => SignatureOf(WallpaperPath());

    private static string? SignatureOf(string? path)
    {
        if (path == null)
            return null;
        try
        {
            var fi = new FileInfo(path);
            return fi.Exists ? $"{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}" : path;
        }
        catch { return path; }
    }

    private static void Ensure()
    {
        var path = WallpaperPath();
        var sig = SignatureOf(path);
        if (sig == _sig)
            return;   // 壁纸没变，复用已解码的缓存
        _sig = sig;
        _src = null;
        if (path == null)
            return;
        try
        {
            using var bmp = new Bitmap(path);
            var ps = bmp.PixelSize;
            if (ps.Width < 8 || ps.Height < 8)
                return;
            var stride = ps.Width * 4;
            var size = stride * ps.Height;
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                bmp.CopyPixels(new PixelRect(0, 0, ps.Width, ps.Height), ptr, size, stride);
                var arr = new byte[size];
                Marshal.Copy(ptr, arr, 0, size);
                // 有些解码器给的是 RGBA，直接当 BGRA 用会红蓝互换
                if (bmp.Format == PixelFormat.Rgba8888)
                {
                    for (int i = 0; i + 3 < arr.Length; i += 4)
                        (arr[i], arr[i + 2]) = (arr[i + 2], arr[i]);
                }
                _src = arr;
                _sw = ps.Width;
                _sh = ps.Height;
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        catch (Exception ex) { Log.Err("Wallpaper", ex); }
    }

    /// <summary>
    /// 生成窗口矩形背后的模糊壁纸。<paramref name="strength"/> 0..1，越大越糊。
    /// 拿不到壁纸时返回 null（调用方退回纯色底）。
    /// </summary>
    public static WriteableBitmap? Render(PixelRect rect, PixelSize screen, double strength)
    {
        Ensure();
        if (_src == null)
            return null;
        int w = Math.Max(1, rect.Width), h = Math.Max(1, rect.Height);
        if (screen.Width <= 0 || screen.Height <= 0)
            return null;
        if (w > 2400 || h > 2400)
            return null;   // 防御：异常尺寸不画

        // 壁纸按「填充」方式铺满虚拟屏幕，再按同一坐标映射裁窗口那块
        double scale = Math.Max((double)screen.Width / _sw, (double)screen.Height / _sh);
        double dw = _sw * scale, dh = _sh * scale;
        double ox = (screen.Width - dw) / 2, oy = (screen.Height - dh) / 2;

        // 模糊半径 r（与 strength 对应）。只在窗口内模糊、边缘 Clamp 外推，等于把窗口边框那圈
        // 像素复制到窗口外面，半径越大透过常驻条看到的壁纸越像被「钉住向内伸」：
        // 与真实桌面壁纸有位移。改为向窗口四周各多采样 r 像素（仍用同一坐标映射），
        // 模糊完再裁回窗口大小 —— 窗口边缘的颜色就来自窗口外的真实壁纸，与桌面连续。
        double k = Math.Clamp(strength, 0, 1);
        // 滑块最低档（模糊度 1/100）视为不做模糊：0 半径直接裁窗口矩形，
        // 不做边缘外推，避免「模糊度很低也有一两像素位移」。
        int r = k * 100 < 2 ? 0 : (int)Math.Round(k * 22);
        int ow = w + 2 * r, oh = h + 2 * r;
        var buf = new byte[ow * oh * 4];

        for (int y = 0; y < oh; y++)
        {
            int sy = (int)Math.Floor((rect.Y + y - r - oy) / scale);
            if (sy < 0)
                sy = 0;
            else if (sy >= _sh)
                sy = _sh - 1;
            int srcRow = sy * _sw;
            int o = y * ow * 4;
            for (int x = 0; x < ow; x++)
            {
                int sx = (int)Math.Floor((rect.X + x - r - ox) / scale);
                if (sx < 0)
                    sx = 0;
                else if (sx >= _sw)
                    sx = _sw - 1;
                int si = (srcRow + sx) * 4;
                buf[o] = _src[si];
                buf[o + 1] = _src[si + 1];
                buf[o + 2] = _src[si + 2];
                buf[o + 3] = 255;
                o += 4;
            }
        }

        if (r > 0)
        {
            var tmp = new byte[buf.Length];
            BoxH(buf, tmp, ow, oh, r);
            BoxV(tmp, buf, ow, oh, r);
        }
        var outBuf = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(buf, ((y + r) * ow + r) * 4, outBuf, y * w * 4, w * 4);
        return ToBitmap(outBuf, w, h);
    }

    private static void BoxH(byte[] src, byte[] dst, int w, int h, int r)
    {
        int windows = r * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            int a0 = 0, a1 = 0, a2 = 0, a3 = 0;
            for (int i = -r; i <= r; i++)
            {
                int x = Math.Clamp(i, 0, w - 1) * 4 + row;
                a0 += src[x];
                a1 += src[x + 1];
                a2 += src[x + 2];
                a3 += src[x + 3];
            }
            for (int x = 0; x < w; x++)
            {
                int o = row + x * 4;
                dst[o] = (byte)(a0 / windows);
                dst[o + 1] = (byte)(a1 / windows);
                dst[o + 2] = (byte)(a2 / windows);
                dst[o + 3] = (byte)(a3 / windows);
                int add = Math.Clamp(x + r + 1, 0, w - 1) * 4 + row;
                int rem = Math.Clamp(x - r, 0, w - 1) * 4 + row;
                a0 += src[add] - src[rem];
                a1 += src[add + 1] - src[rem + 1];
                a2 += src[add + 2] - src[rem + 2];
                a3 += src[add + 3] - src[rem + 3];
            }
        }
    }

    private static void BoxV(byte[] src, byte[] dst, int w, int h, int r)
    {
        int windows = r * 2 + 1;
        var acc = new int[4];
        var col = new int[4];
        for (int x = 0; x < w; x++)
        {
            int cx = x * 4;
            acc[0] = acc[1] = acc[2] = acc[3] = 0;
            for (int i = -r; i <= r; i++)
            {
                int y = Math.Clamp(i, 0, h - 1) * w * 4 + cx;
                for (int c = 0; c < 4; c++)
                    acc[c] += src[y + c];
            }
            for (int y = 0; y < h; y++)
            {
                int o = y * w * 4 + cx;
                for (int c = 0; c < 4; c++)
                    dst[o + c] = (byte)(acc[c] / windows);
                int ya = Math.Clamp(y + r + 1, 0, h - 1) * w * 4 + cx;
                int yr = Math.Clamp(y - r, 0, h - 1) * w * 4 + cx;
                for (int c = 0; c < 4; c++)
                { col[c] = src[ya + c] - src[yr + c]; acc[c] += col[c]; }
            }
        }
    }

    private static WriteableBitmap ToBitmap(byte[] bgra, int w, int h)
    {
        var wb = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = wb.Lock())
        {
            if (fb.RowBytes == w * 4)
            {
                Marshal.Copy(bgra, 0, fb.Address, bgra.Length);
            }
            else
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(bgra, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
            }
        }
        return wb;
    }
}
