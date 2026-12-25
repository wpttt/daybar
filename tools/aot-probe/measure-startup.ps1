param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$DataDir,
    [int]$Runs = 5,
    [int]$Warmup = 1,
    [int]$SettleMs = 2500,
    [int]$DetectTimeoutMs = 15000,
    [string]$Label = 'run',
    [string]$OutJson = ''
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Exe)) { throw "exe not found: $Exe" }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
if (-not (Test-Path -LiteralPath $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
$DataDir = (Resolve-Path -LiteralPath $DataDir).Path
$errorLog = Join-Path $DataDir 'error.log'

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class DayBarAotProbe
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);

    // "DayBar " + U+684C U+9762 U+65E5 U+5386 ("DayBar " + desktop calendar)
    private static readonly string MainTitle = "DayBar " + (char)0x684C + (char)0x9762 + (char)0x65E5 + (char)0x5386;

    public static string[] VisibleTitles(int pid)
    {
        var titles = new List<string>();
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p == (uint)pid && IsWindowVisible(h))
            {
                var sb = new StringBuilder(512);
                GetWindowText(h, sb, sb.Capacity);
                titles.Add(sb.ToString());
            }
            return true;
        }, IntPtr.Zero);
        return titles.ToArray();
    }

    private static double MsSince(long startTs)
    {
        return (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;
    }

    public static string Wait(int pid, long startTs, int timeoutMs)
    {
        double firstMs = -1, mainMs = -1;
        string firstTitles = "", titlesAtMain = "", lastTitles = "";
        bool exited = false;
        Process proc = null;
        try { proc = Process.GetProcessById(pid); } catch { }
        while (MsSince(startTs) < timeoutMs)
        {
            if (proc != null)
            {
                try { if (proc.HasExited) { exited = true; break; } } catch { }
            }
            string[] titles = VisibleTitles(pid);
            if (titles.Length > 0)
            {
                lastTitles = string.Join(" | ", titles);
                if (firstMs < 0) { firstMs = MsSince(startTs); firstTitles = lastTitles; }
                for (int i = 0; i < titles.Length; i++)
                {
                    if (titles[i] == MainTitle) { mainMs = MsSince(startTs); titlesAtMain = lastTitles; break; }
                }
                if (mainMs >= 0) break;
            }
            Thread.Sleep(2);
        }
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0:F1};{1:F1};{2};{3};{4};{5}",
            firstMs, mainMs, exited ? 1 : 0, firstTitles, titlesAtMain, lastTitles);
    }
}
'@

$psi = [System.Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $Exe
$psi.WorkingDirectory = Split-Path -Parent $Exe
$psi.UseShellExecute = $false
$psi.EnvironmentVariables['DAYBAR_DATA_DIR'] = $DataDir

$rows = New-Object System.Collections.Generic.List[object]

function Invoke-One {
    param([int]$Run, [string]$Kind)

    $logBefore = 0
    if (Test-Path -LiteralPath $errorLog) { $logBefore = (Get-Item -LiteralPath $errorLog).Length }

    $startTs = [System.Diagnostics.Stopwatch]::GetTimestamp()
    $p = [System.Diagnostics.Process]::Start($psi)
    $firstWindowMs = $null; $mainWindowMs = $null
    $firstTitles = ''; $titlesAtMain = ''; $lastTitles = ''; $exitedFlag = $false
    $msg = [DayBarAotProbe]::Wait($p.Id, $startTs, $DetectTimeoutMs)
    $parts = $msg -split ';', 6
    if ($parts.Length -lt 6) { throw "unexpected wait result: $msg" }
    if ($parts[0] -ne '-1.0') { $firstWindowMs = [double]$parts[0] }
    if ($parts[1] -ne '-1.0') { $mainWindowMs = [double]$parts[1] }
    $exitedFlag = $parts[2] -eq '1'
    $firstTitles = $parts[3]; $titlesAtMain = $parts[4]; $lastTitles = $parts[5]
    $timedOut = ($mainWindowMs -eq $null)

    try { $p.Refresh() } catch { }
    $exitedNow = $true
    try { $exitedNow = $p.HasExited } catch { }
    $exitCode = $null
    if ($exitedNow) { try { $exitCode = $p.ExitCode } catch { } }
    $exitedEarly = ($exitedFlag -or $exitedNow) -and $timedOut

    $wsAtWindow = $null; $privAtWindow = $null; $cpuAtWindow = $null
    if (-not $exitedNow -and -not $timedOut) {
        $wsAtWindow = [math]::Round($p.WorkingSet64 / 1MB, 1)
        $privAtWindow = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
        $cpuAtWindow = [math]::Round($p.TotalProcessorTime.TotalMilliseconds, 1)
    }

    [System.Threading.Thread]::Sleep($SettleMs)
    try { $p.Refresh() } catch { }
    $ws = $null; $priv = $null; $cpu = $null; $threads = $null; $handles = $null
    $exitedBeforeSettle = $true
    try { $exitedBeforeSettle = $p.HasExited } catch { }
    if (-not $exitedBeforeSettle) {
        $ws = [math]::Round($p.WorkingSet64 / 1MB, 1)
        $priv = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
        $cpu = [math]::Round($p.TotalProcessorTime.TotalMilliseconds, 1)
        $threads = $p.Threads.Count
        $handles = $p.HandleCount
    }

    $errorDelta = ''
    try {
        if (Test-Path -LiteralPath $errorLog) {
            $after = (Get-Item -LiteralPath $errorLog).Length
            if ($after -gt $logBefore) {
                $fs = [System.IO.File]::Open($errorLog, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
                try {
                    [void]$fs.Seek($logBefore, [System.IO.SeekOrigin]::Begin)
                    $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
                    $errorDelta = $sr.ReadToEnd()
                } finally { $fs.Dispose() }
                if ($errorDelta.Length -gt 1500) { $errorDelta = $errorDelta.Substring($errorDelta.Length - 1500) }
            }
        }
    } catch { $errorDelta = "<error-log read failed: $($_.Exception.Message)>" }

    $row = [pscustomobject]@{
        label = $Label
        kind = $Kind
        run = $Run
        firstWindowMs = $firstWindowMs
        mainWindowMs = $mainWindowMs
        timedOut = $timedOut
        exitedEarly = $exitedEarly
        exitCode = $exitCode
        exitedBeforeSettle = $exitedBeforeSettle
        firstTitles = $firstTitles
        titlesAtMain = $titlesAtMain
        lastTitles = $lastTitles
        workingSetMB = $ws
        privateMB = $priv
        cpuMsAtSettle = $cpu
        threads = $threads
        handles = $handles
        wsAtWindowMB = $wsAtWindow
        privateAtWindowMB = $privAtWindow
        cpuMsAtWindow = $cpuAtWindow
        settleMs = $SettleMs
        errorLogDelta = $errorDelta
    }
    $rows.Add($row)
    $row | Select-Object label,kind,run,firstWindowMs,mainWindowMs,timedOut,exitedEarly,exitCode,workingSetMB,privateMB,cpuMsAtWindow,cpuMsAtSettle | Format-Table -AutoSize | Out-String -Width 220 | Write-Host

    try {
        if (-not $p.HasExited) {
            $p.Kill()
            if (-not $p.WaitForExit(5000)) { Write-Warning "process $($p.Id) did not exit" }
        }
    } catch { Write-Warning "kill failed: $($_.Exception.Message)" }
    [System.Threading.Thread]::Sleep(500)
}

for ($i = 1; $i -le $Warmup; $i++) { Invoke-One -Run $i -Kind 'warmup' }
for ($i = 1; $i -le $Runs; $i++) { Invoke-One -Run $i -Kind 'measured' }

if ($OutJson) {
    $dir = Split-Path -Parent $OutJson
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    ($rows.ToArray()) | ConvertTo-Json -Depth 6 | Set-Content -Path $OutJson -Encoding UTF8
}
