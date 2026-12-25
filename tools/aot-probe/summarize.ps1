param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$SummaryJson,
    [Parameter(Mandatory)][string]$MarkdownOut
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$Root = (Resolve-Path -LiteralPath $Root).Path
$resultDir = Join-Path $Root 'results'
if (-not (Test-Path -LiteralPath $resultDir)) { New-Item -ItemType Directory -Path $resultDir -Force | Out-Null }
$inv = [System.Globalization.CultureInfo]::InvariantCulture

function Get-Median {
    param($Values)
    $nums = @($Values | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ } | Sort-Object)
    if ($nums.Count -eq 0) { return $null }
    $mid = [int][math]::Floor($nums.Count / 2)
    if ($nums.Count % 2 -eq 1) { return [double]$nums[$mid] }
    return ([double]$nums[$mid - 1] + [double]$nums[$mid]) / 2.0
}

function F {
    param($Value, [string]$Format = '0.0')
    if ($null -eq $Value) { return '-' }
    return ([double]$Value).ToString($Format, $inv)
}

$variants = @(
    @{ Name = 'baseline'; Note = 'current trimmed publish (no AOT)' },
    @{ Name = 'aot-size'; Note = 'PublishAot=true, Size + EventSource/StackTrace off' },
    @{ Name = 'aot-size2'; Note = 'PublishAot=true, Size + EventSource/StackTrace off + FoldIdentical/SystemResourceKeys/DebugType=none' }
)

$entries = @()
foreach ($v in $variants) {
    $name = $v.Name
    $dir = Join-Path $Root $name
    $entry = [ordered]@{
        variant = $name
        note = $v.Note
        built = $false
        exeBytes = $null
        totalBytes = 0
        runtimeBytes = 0
        runtimeFiles = 0
        pdbBytes = 0
        xmlBytes = 0
        runtimeZipBytes = 0
        hasCoreClr = $false
        topFiles = @()
        measure = $null
        smoke = 'not built'
    }

    $vpkDir = Join-Path $Root "vpk-$name"
    if (Test-Path -LiteralPath $vpkDir) {
        $setup = @(Get-ChildItem -LiteralPath $vpkDir -File -Filter '*Setup*.exe' -ErrorAction SilentlyContinue | Sort-Object Length -Descending | Select-Object -First 1)
        if ($setup.Count -gt 0) { $entry.setupBytes = [int64]$setup[0].Length }
    }

    if (Test-Path -LiteralPath (Join-Path $dir 'DayBar.exe')) {
        $entry.built = $true
        $allFiles = @(Get-ChildItem -LiteralPath $dir -Recurse -File)
        $sum = ($allFiles | Measure-Object -Property Length -Sum).Sum
        if ($null -eq $sum) { $sum = 0 }
        $pdbFiles = @($allFiles | Where-Object { $_.Extension -ieq '.pdb' })
        $xmlFiles = @($allFiles | Where-Object { $_.Extension -ieq '.xml' })
        $runtimeFiles = @($allFiles | Where-Object { $_.Extension -ine '.pdb' })
        $pdbSum = ($pdbFiles | Measure-Object -Property Length -Sum).Sum
        $xmlSum = ($xmlFiles | Measure-Object -Property Length -Sum).Sum
        $runtimeSum = ($runtimeFiles | Measure-Object -Property Length -Sum).Sum
        if ($null -eq $pdbSum) { $pdbSum = 0 }
        if ($null -eq $xmlSum) { $xmlSum = 0 }
        if ($null -eq $runtimeSum) { $runtimeSum = 0 }
        $entry.exeBytes = (Get-Item -LiteralPath (Join-Path $dir 'DayBar.exe')).Length
        $entry.totalBytes = [int64]$sum
        $entry.runtimeBytes = [int64]$runtimeSum
        $entry.runtimeFiles = $runtimeFiles.Count
        $entry.pdbBytes = [int64]$pdbSum
        $entry.xmlBytes = [int64]$xmlSum
        $entry.hasCoreClr = Test-Path -LiteralPath (Join-Path $dir 'coreclr.dll')
        $dirLen = $dir.Length
        $top = @($allFiles | Sort-Object Length -Descending | Select-Object -First 10 | ForEach-Object {
            @{ name = $_.FullName.Substring($dirLen).TrimStart('\'); mb = [math]::Round($_.Length / 1MB, 2) }
        })
        $entry.topFiles = $top

        $zipPath = Join-Path $resultDir "$name-runtime.zip"
        Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
        $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($f in $runtimeFiles) {
                $rel = $f.FullName.Substring($dirLen).TrimStart('\').Replace('\', '/')
                $ze = $zip.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
                $zs = $ze.Open()
                $fs = [System.IO.File]::OpenRead($f.FullName)
                try { $fs.CopyTo($zs) } finally { $fs.Dispose(); $zs.Dispose() }
            }
        } finally { $zip.Dispose() }
        $entry.runtimeZipBytes = (Get-Item -LiteralPath $zipPath).Length
    }

    $measureFile = Join-Path $resultDir "$name.json"
    if (Test-Path -LiteralPath $measureFile) {
        $raw = Get-Content -LiteralPath $measureFile -Raw
        $data = $raw | ConvertFrom-Json
        $rows = @($data | Where-Object { $_.kind -eq 'measured' })
        $mainMs = @($rows | Where-Object { $null -ne $_.mainWindowMs } | ForEach-Object { [double]$_.mainWindowMs })
        $firstMs = @($rows | Where-Object { $null -ne $_.firstWindowMs } | ForEach-Object { [double]$_.firstWindowMs })
        $ws = @($rows | Where-Object { $null -ne $_.workingSetMB } | ForEach-Object { [double]$_.workingSetMB })
        $priv = @($rows | Where-Object { $null -ne $_.privateMB } | ForEach-Object { [double]$_.privateMB })
        $cpuWin = @($rows | Where-Object { $null -ne $_.cpuMsAtWindow } | ForEach-Object { [double]$_.cpuMsAtWindow })
        $cpuSettle = @($rows | Where-Object { $null -ne $_.cpuMsAtSettle } | ForEach-Object { [double]$_.cpuMsAtSettle })
        $minMs = $null; $maxMs = $null
        if ($mainMs.Count -gt 0) {
            $mm = $mainMs | Measure-Object -Minimum -Maximum
            $minMs = [double]$mm.Minimum; $maxMs = [double]$mm.Maximum
        }
        $errorDeltas = @($rows | Where-Object { $_.errorLogDelta } | ForEach-Object { $_.errorLogDelta })
        $entry.measure = [ordered]@{
            runs = $rows.Count
            mainWindowDetected = $mainMs.Count
            timeouts = @($rows | Where-Object { $_.timedOut }).Count
            exitedEarly = @($rows | Where-Object { $_.exitedEarly }).Count
            firstWindowMsMedian = Get-Median $firstMs
            mainWindowMsMedian = Get-Median $mainMs
            mainWindowMsMin = $minMs
            mainWindowMsMax = $maxMs
            workingSetMBMedian = Get-Median $ws
            privateMBMedian = Get-Median $priv
            cpuMsAtWindowMedian = Get-Median $cpuWin
            cpuMsAtSettleMedian = Get-Median $cpuSettle
            errorLogRuns = $errorDeltas.Count
            errorLogDeltas = @($errorDeltas)
        }
        if ($rows.Count -eq 0) { $entry.smoke = 'no measured rows' }
        elseif ($mainMs.Count -eq $rows.Count) { $entry.smoke = "$($mainMs.Count)/$($rows.Count) main window ok" }
        else { $entry.smoke = "$($mainMs.Count)/$($rows.Count) main window, $($rows.Count - $mainMs.Count) failed" }
    }
    $entries += [pscustomobject]$entry
}

$summary = [pscustomobject]@{
    generatedAt = (Get-Date).ToString('o')
    variants = $entries
}
$summaryParent = Split-Path -Parent $SummaryJson
if ($summaryParent -and -not (Test-Path -LiteralPath $summaryParent)) { New-Item -ItemType Directory -Path $summaryParent -Force | Out-Null }
$summary | ConvertTo-Json -Depth 8 | Set-Content -Path $SummaryJson -Encoding UTF8

$md = New-Object System.Collections.Generic.List[string]
$md.Add('## DayBar NativeAOT probe')
$md.Add('')
$md.Add('| variant | built | publish MB (no PDB) | zip MB (no PDB) | Setup MB | exe MB | main window ms median (min-max) | WS MB | private MB | CPU ms @window | smoke |')
$md.Add('|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|')
foreach ($e in $entries) {
    $m = $e.measure
    $mainTxt = '-'
    if ($null -ne $m -and $null -ne $m.mainWindowMsMedian) {
        $mainTxt = "$(F $m.mainWindowMsMedian) ($(F $m.mainWindowMsMin) - $(F $m.mainWindowMsMax))"
    }
    $pubTxt = '-'; $zipTxt = '-'; $exeTxt = '-'; $setupTxt = '-'
    if ($e.built) {
        $pubTxt = F ($e.runtimeBytes / 1MB)
        $zipTxt = F ($e.runtimeZipBytes / 1MB)
        $exeTxt = F ($e.exeBytes / 1MB)
    }
    if ($null -ne $e.setupBytes) { $setupTxt = F ($e.setupBytes / 1MB) }
    $wsTxt = '-'; $privTxt = '-'; $cpuTxt = '-'
    if ($null -ne $m) {
        $wsTxt = F $m.workingSetMBMedian
        $privTxt = F $m.privateMBMedian
        $cpuTxt = F $m.cpuMsAtWindowMedian
    }
    $md.Add("| $($e.variant) | $(if ($e.built) { 'yes' } else { 'no' }) | $pubTxt | $zipTxt | $setupTxt | $exeTxt | $mainTxt | $wsTxt | $privTxt | $cpuTxt | $($e.smoke) |")
}
$md.Add('')
$md.Add('- baseline = current trimmed publish; aot-size = Size + EventSourceSupport/StackTraceSupport off; aot-size2 = aot-size + IlcFoldIdenticalMethodBodies/UseSystemResourceKeys/DebugType=none.')
$md.Add('- Setup MB = real Velopack installer produced by vpk pack in this run (packId DayBar, version 4.99.0).')
$md.Add('- Startup measured from Process.Start to the visible main window (title matched via Unicode char codes); warm data dir, 2 warmups + 5 measured runs per variant.')
$md.Add('- Manual checks still needed on the downloaded aot runtime zip: tray icon, global hotkey, always-on-bottom blur, Chinese IME, sync, SQLite persistence, Velopack.')
$md.Add('- Per-run JSON and publish logs are in the workflow artifacts (DayBar-aot-probe).')
$md | Set-Content -Path $MarkdownOut -Encoding UTF8
