# SLG Headless Before/After Benchmarks

Reproducible headless microbenchmarks for SLG covering **core**, **editor** (language service), **GH conversion**, **slider caching**, **Helix**, **large trees**, and **managed geometry** without launching Rhino or showing any GUI windows.

## Files

- [tools/Performance.ps1](../tools/Performance.ps1) — Shadow-copies `Slg.Core.dll` and `Slg.Grasshopper.gha` to a temporary staging folder and runs the compiled C# harness in a fresh `pwsh -NoProfile` child process with `DOTNET_TieredCompilation=0`. Never locks `Grasshopper/bin/Release/net8.0`.
- [tools/BenchmarkHarness.cs](../tools/BenchmarkHarness.cs) — Compiled C# benchmark runner (84 headless cases across 7 categories + optional offscreen canvas category).
- [tools/BenchmarkCompare.ps1](../tools/BenchmarkCompare.ps1) — Snapshots Release binaries, runs paired before/after benchmarks, and produces console + Markdown delta tables with IQR noise filtering.

## How to Run (Windows `pwsh`)

Run from the repository root with PowerShell 7 (`pwsh`) and Rhino 8 installed (only the managed assemblies `RhinoCommon.dll`, `GH_IO.dll`, `Grasshopper.dll`, and `Eto.dll` are loaded; Rhino itself is never started).

### 1. Snapshot a baseline Release build (before making changes)

```powershell
dotnet build Slg.sln -c Release
pwsh -NoProfile -File tools/BenchmarkCompare.ps1 `
  -SnapshotDir artifacts/perf-baseline-before
```

### 2. Run a single headless benchmark pass

```powershell
pwsh -NoProfile -File tools/Performance.ps1 `
  -BinDir Grasshopper/bin/Release/net8.0 `
  -Label current `
  -OutputJson artifacts/perf-results/current.json
```

Filter to specific categories (`core`, `editor`, `gh`, `slider`, `helix`, `trees`, `geometry`):

```powershell
pwsh -NoProfile -File tools/Performance.ps1 `
  -Categories core,gh,slider,helix `
  -Label quick-check
```

Optional legacy offscreen GDI+ canvas bitmap paint benchmarks (disabled by default to stay strictly non-GUI):

```powershell
pwsh -NoProfile -File tools/Performance.ps1 -IncludeOffscreenCanvas
```

### 3. Run a paired before/after comparison

```powershell
# After rebuilding your candidate changes:
dotnet build Slg.sln -c Release

pwsh -NoProfile -File tools/BenchmarkCompare.ps1 `
  -BaselineBinDir artifacts/perf-baseline-5944cff/Grasshopper/net8.0 `
  -CandidateBinDir Grasshopper/bin/Release/net8.0 `
  -BaselineLabel baseline-5944cff `
  -CandidateLabel current-release `
  -OutputDir artifacts/perf-results `
  -OutputMarkdown artifacts/perf-results/compare.md
```

### 4. Compare two previously saved JSON reports

```powershell
pwsh -NoProfile -File tools/BenchmarkCompare.ps1 `
  -BaselineJson artifacts/perf-results/baseline-5944cff.json `
  -CandidateJson artifacts/perf-results/current-release.json
```

## Methodology

- **No shared output locks:** `Performance.ps1` copies `Slg.Core.dll` and `Slg.Grasshopper.gha` to a per-run temp folder before launching the benchmark child process, and cleans up the staging folder after exit. Concurrent builds into `Grasshopper/bin/Release/net8.0` will not be blocked by loaded benchmark DLLs.
- **Fresh process & deterministic JIT:** Each pass runs in a new `pwsh -NoProfile` process with `DOTNET_TieredCompilation=0` (override with `-AllowTieredCompilation`).
- **Timing & allocation stats:** Cases with validation hooks check results before timing. The runner warms up, forces a full GC, then runs 9 timed batches. The runner reports median, min, Q1, Q3, IQR, p90, max (`Stopwatch.GetTimestamp()`), and median thread-local managed allocations (`GC.GetAllocatedBytesForCurrentThread()`).
- **Noise filtering:** `BenchmarkCompare.ps1` marks timing deltas as `noise` when `|candidate - baseline| <= (baseline_IQR + candidate_IQR)` or `|delta%| < 5%`. Allocation deltas (`B/op`) are deterministic per build and are the cleanest indicator of algorithmic/memory wins even under machine load.
- **SolveCache auto-detection:** The `slider.core.cached_*` and `helix.run.cached_*` cases probe `Slg.SolveCache` + `Script.RunCached` via reflection. On builds without `SolveCache` (such as `5944cff`), they automatically fall back to uncached `Script.RunOutputs` so before/after comparisons map 1:1 on the same benchmark IDs.

## Measured results against 5944cff

The Windows run used an AMD Ryzen AI Max+ 395, PowerShell 7.6.11 and nine timed batches per case. The [full comparison](PerformanceResults.md) includes timings, allocations and binary identifiers. These numbers describe one machine. Recheck small differences across several runs.

### Grasshopper document solves

Use a licensed Rhino 8 installation and a directory containing the example definitions. Run the same harness with each set of Release binaries.

```powershell
$env:SLG_BENCH_SLIDERS = '1'
$env:DOTNET_TieredCompilation = '0'
pwsh -NoProfile -File tools/NativeSmoke.ps1 -Definitions artifacts/Examples
pwsh -NoProfile -File tools/GeometryCacheSmoke.ps1 -SpawnNative
```

Each test changes one slider in a headless RhinoCore document. After one warmup batch, the harness takes the median of nine batches of twelve solves, checking for Grasshopper errors and populated downstream viewers.

| Document and slider | 5944cff | Candidate |
|---|---:|---:|
| Helix twist | 0.326 ms | 0.248 ms |
| Slider faces height | 5.939 ms | 3.084 ms |
| Slider faces minimum area | 5.033 ms | 2.266 ms |

### Reading the results

The managed suite uses a data access adapter for `slider.gh.*`, including a Helix profile made with rectangles and circles. The synthetic heavy case builds 1,000 points and changes only their vertical translation. It deliberately maximizes reusable work. The native tests above use the actual example definitions, including downstream components. Neither measures live viewport FPS or unmanaged heap usage. Offscreen canvas tests measure painting into a bitmap.
