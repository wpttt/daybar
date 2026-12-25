using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DayBar.Services;

/// <summary>
/// 登录 token 的静态保护（settings 表里的 sync.token）。
///
///   Windows —— DPAPI（CurrentUser + 应用熵）：库里只留密文，整库被拷走也解不开；
///   macOS   —— 登录钥匙串（/usr/bin/security）：库里只留一个占位符；
///   其他    —— 原样保存（Linux 上跑测试 / CI 用）。
///
/// 读的时候，旧版本留下的明文会被原样返回，由调用方顺手改写成受保护形式
/// （见 <see cref="SyncStore.LoadAccount"/>）。写入侧任何一步失败都退回明文：
/// 登录态坏了比 token 裸奔更糟。读出侧失败则返回空串——解不开的 token 只能重新登录。
/// </summary>
public static class SecretStore
{
    private const string KeychainService = "top.daybar.app.sync";
    private const string DpapiPrefix = "dpapi:";
    private const string KeychainPrefix = "keychain:";
    private const int CryptprotectUiForbidden = 0x1;

    /// <summary>
    /// 测试专用：关掉静态保护，token 一律明文落库。
    ///
    /// 为什么需要它：macOS 的钥匙串项是**全局**的（service + account 固定），
    /// 测试并行跑时互相覆盖同一个槽位——「数据目录迁移」那条用例读到的
    /// 不是自己写的 token，整个测试工程在 Mac 上一直是红的。
    /// 更要命的是：测试写进去的就是 App 真正在用的那个槽位，
    /// 跑一次 <c>dotnet test</c> 就把 App 的登录 token 顶掉了，
    /// 表现为设置页突然「登录已过期」——其实数据好好地躺在云端。
    ///
    /// **只在 macOS 上打开**（见 tests/DayBar.Tests/TestSetup.cs）：
    /// Windows 用的是 DPAPI（按用户 + 应用熵），不占全局槽位，没有污染问题；
    /// 而且 SecretStoreTests 要断言 dpapi: 前缀与「密文不含明文」，
    /// 在 Windows 上关掉保护会让那几条用例变红。
    /// </summary>
    internal static bool DisableProtection { get; set; }

    /// <summary>库里的值是否已经受保护（不是明文）。</summary>
    public static bool IsProtected(string stored) =>
        stored.StartsWith(DpapiPrefix, StringComparison.Ordinal)
        || stored.StartsWith(KeychainPrefix, StringComparison.Ordinal);

    /// <summary>把明文换成可以落库的形式。</summary>
    public static string Protect(string key, string plain)
    {
        if (string.IsNullOrEmpty(plain))
            return "";
        if (DisableProtection)
            return plain;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var blob = Dpapi(true, Encoding.UTF8.GetBytes(plain), Entropy(key));
                if (blob != null)
                    return DpapiPrefix + Convert.ToBase64String(blob);
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (KeychainSet(key, plain))
                    return KeychainPrefix + key;
            }
        }
        catch (Exception ex)
        {
            Log.Err("SecretStore.Protect", ex);
        }
        Log.Info("SecretStore: token stored without protection");
        return plain;
    }

    /// <summary>把库里的值还原成明文；旧版本的明文原样返回。</summary>
    public static string Unprotect(string key, string stored)
    {
        if (string.IsNullOrEmpty(stored))
            return "";
        if (DisableProtection)
            return stored;
        try
        {
            if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                // 密文换了平台/用户就解不开，只能重新登录。
                if (!OperatingSystem.IsWindows())
                    return "";
                var blob = Dpapi(false, Convert.FromBase64String(stored[DpapiPrefix.Length..]), Entropy(key));
                return blob == null ? "" : Encoding.UTF8.GetString(blob);
            }
            if (stored.StartsWith(KeychainPrefix, StringComparison.Ordinal))
                return KeychainGet(key) ?? "";
        }
        catch (Exception ex)
        {
            Log.Err("SecretStore.Unprotect", ex);
            return "";
        }
        return stored;
    }

    /// <summary>登出时清掉受保护的值（钥匙串项 / DPAPI 不需要额外清理）。</summary>
    public static void Forget(string key)
    {
        if (DisableProtection || !OperatingSystem.IsMacOS())
            return;
        try
        {
            RunSecurity(new[] { "delete-generic-password", "-s", KeychainService, "-a", key }, null);
        }
        catch (Exception ex)
        {
            Log.Err("SecretStore.Forget", ex);
        }
    }

    private static byte[] Entropy(string key) => Encoding.UTF8.GetBytes("DayBar.sync|" + key);

    // ───────────── Windows DPAPI ─────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn, IntPtr szDataDescr, ref DataBlob pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn, IntPtr ppszDataDescr, ref DataBlob pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[]? Dpapi(bool protect, byte[] data, byte[] entropy)
    {
        var input = default(DataBlob);
        var ent = default(DataBlob);
        var output = default(DataBlob);
        try
        {
            input = Alloc(data);
            ent = Alloc(entropy);
            var ok = protect
                ? CryptProtectData(ref input, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out output);
            if (!ok || output.pbData == IntPtr.Zero || output.cbData <= 0)
                return null;
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            if (input.pbData != IntPtr.Zero)
                Marshal.FreeHGlobal(input.pbData);
            if (ent.pbData != IntPtr.Zero)
                Marshal.FreeHGlobal(ent.pbData);
            if (output.pbData != IntPtr.Zero)
                LocalFree(output.pbData);
        }
    }

    private static DataBlob Alloc(byte[] data)
    {
        var blob = new DataBlob { cbData = data.Length, pbData = Marshal.AllocHGlobal(Math.Max(data.Length, 1)) };
        Marshal.Copy(data, 0, blob.pbData, data.Length);
        return blob;
    }

    // ───────────── macOS 钥匙串 ─────────────

    private static bool KeychainSet(string account, string secret)
    {
        // 首选：-w 放最后，密码从 stdin 读，不出现在进程参数里（写两遍，
        // 兼容会要求重输一次的 security 版本）。不接受这种写法的版本退回参数传递。
        if (RunSecurity(new[] { "add-generic-password", "-U", "-s", KeychainService, "-a", account, "-w" },
                secret + "\n" + secret + "\n") == 0)
            return true;
        return RunSecurity(new[] { "add-generic-password", "-U", "-s", KeychainService, "-a", account, "-w", secret }, null) == 0;
    }

    private static string? KeychainGet(string account)
    {
        var (code, stdout) = RunSecurityCapture(new[] { "find-generic-password", "-s", KeychainService, "-a", account, "-w" });
        if (code != 0)
            return null;
        var secret = stdout.TrimEnd('\r', '\n');
        return string.IsNullOrEmpty(secret) ? null : secret;
    }

    private static int RunSecurity(string[] args, string? stdin)
    {
        var (code, _) = RunSecurityCapture(args, stdin);
        return code;
    }

    private static (int Code, string Stdout) RunSecurityCapture(string[] args, string? stdin = null)
    {
        var psi = new ProcessStartInfo("/usr/bin/security")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p == null)
            return (-1, "");
        if (stdin != null)
            p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        var stdout = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        if (!p.WaitForExit(10_000))
        {
            try
            { p.Kill(true); }
            catch { /* 已退出 */ }
            return (-1, "");
        }
        return (p.ExitCode, stdout);
    }
}
