using System;

namespace DayBar.Services;

/// <summary>M6 开机自启：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run。</summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DayBar";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, false);
                return k?.GetValue(ValueName) != null;
            }
            catch { return false; }
        }
    }

    public static bool SetEnabled(bool on)
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k == null)
                return false;
            if (on)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe))
                    return false;
                k.SetValue(ValueName, "\"" + exe + "\"");
            }
            else
                k.DeleteValue(ValueName, false);
            return true;
        }
        catch (Exception ex)
        {
            Log.Err("Startup", ex);
            return false;
        }
    }
}
