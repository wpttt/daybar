# NativeAOT probe (Windows)

One-off experiment to decide whether the Windows client can switch from the current
trimmed self-contained publish to NativeAOT without growing past the current size
(publish dir ~47 MB, installer ~30 MB).

Trigger: push to branch `build/win-aot-probe`, or manual `workflow_dispatch`.

Round 1 (run 51753339890) built `aot` and `aot-size`; results are recorded in the repo history.
Round 2 builds two variants on the same `windows-latest` runner and packs both with Velopack:

| variant | settings |
|---|---|
| baseline | current production settings (trimmed, no AOT) |
| aot-size2 | `-p:PublishAot=true -p:IlcOptimizationPreference=Size -p:EventSourceSupport=false -p:StackTraceSupport=false -p:IlcFoldIdenticalMethodBodies=true -p:UseSystemResourceKeys=true -p:DebugType=none -p:DebugSymbols=false` |

Velopack size is measured with a real `vpk pack` (packId `DayBar`, version `4.99.0`) for both
variants; the baseline pack is the calibration against the released 4.1.5 installer.

Outputs (artifact `DayBar-aot-probe`, 7 days):

- `results/summary.json`, `results/summary.md`, `results/<variant>.json` (per-run startup / memory / error log delta)
- `results/<variant>-runtime.zip` (no PDB) for manual UI / IME / tray checks
- `logs/*-restore.log`, `logs/*-publish.log`, `logs/vpk-*.log`

`measure-startup.ps1` records the time from `Process.Start` to the first visible
`DayBar 桌面日历` window, working set / private bytes / CPU at window and after settle.
It reads the app's `error.log` delta per run. `summarize.ps1` computes publish size
(with and without PDB), zip size, Velopack Setup size, medians and smoke status.

Not covered automatically (must be checked by hand on the downloaded aot zip):
tray icon, global hotkey, always-on-bottom blur, Chinese IME, sync, SQLite persistence,
Velopack update/install hooks.
