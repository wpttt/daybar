# NativeAOT probe (Windows)

One-off experiment to decide whether the Windows client can switch from the current
trimmed self-contained publish to NativeAOT without growing past the current size
(publish dir ~47 MB, installer ~30 MB).

Trigger: push to branch `build/win-aot-probe`, or manual `workflow_dispatch`.

The workflow builds three variants on the same `windows-latest` runner from the same
source and measures each with `measure-startup.ps1`:

| variant | settings |
|---|---|
| baseline | current production settings (trimmed, no AOT) |
| aot | `-p:PublishAot=true` |
| aot-size | `-p:PublishAot=true -p:IlcOptimizationPreference=Size -p:EventSourceSupport=false -p:StackTraceSupport=false` |

Outputs (artifact `DayBar-aot-probe`, 7 days):

- `results/summary.json`, `results/summary.md`, `results/<variant>.json` (per-run startup / memory / error log delta)
- `results/<variant>-runtime.zip` (no PDB) for manual UI / IME / tray checks
- `logs/*-restore.log`, `logs/*-publish.log`

`measure-startup.ps1` records the time from `Process.Start` to the first visible
`DayBar 桌面日历` window, working set / private bytes / CPU at window and after settle.
It reads the app's `error.log` delta per run. `summarize.ps1` computes publish size
(with and without PDB), zip size, medians and smoke status.

Not covered automatically (must be checked by hand on the downloaded aot zip):
tray icon, global hotkey, always-on-bottom blur, Chinese IME, sync, SQLite persistence,
Velopack update/install hooks.
