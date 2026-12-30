# SLG Headless Before/After Benchmarks

Reproducible headless microbenchmarks for SLG covering **core**, **editor** (language service), **GH conversion**, **slider caching**, **Helix**, **large trees**, and **managed geometry** without launching Rhino or showing any GUI windows.

## Files

- [tools/Performance.ps1](../tools/Performance.ps1) — Shadow-copies `Slg.Core.dll` and `Slg.Grasshopper.gha` to a temporary staging folder and runs the compiled C# harness in a fresh `pwsh -NoProfile` child process with `DOTNET_TieredCompilation=0`. Never locks `Grasshopper/bin/Release/net8.0`.
- [tools/BenchmarkHarness.cs](../tools/BenchmarkHarness.cs) — Compiled C# benchmark runner (headless cases across 7 categories + optional offscreen canvas category).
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
  -Rounds 3 -IncludeOffscreenCanvas `
  -OutputDir artifacts/perf-results `
  -OutputMarkdown artifacts/perf-results/compare.md
```

### 4. Compare two previously saved JSON reports

```powershell
pwsh -NoProfile -File tools/BenchmarkCompare.ps1 `
  -BaselineJson artifacts/perf-results/baseline-5944cff-1.json `
  -CandidateJson artifacts/perf-results/current-release-1.json
```

## Methodology

- **No shared output locks:** `Performance.ps1` copies `Slg.Core.dll` and `Slg.Grasshopper.gha` to a per-run temp folder before launching the benchmark child process, and cleans up the staging folder after exit. Concurrent builds into `Grasshopper/bin/Release/net8.0` will not be blocked by loaded benchmark DLLs.
- **Fresh process & deterministic JIT:** Each pass runs in a new `pwsh -NoProfile` process with `DOTNET_TieredCompilation=0` (override with `-AllowTieredCompilation`).
- **Timing & allocation stats:** Cases with validation hooks check results before timing. The runner warms up, forces a full GC, then runs 9 timed batches. The runner reports median, min, Q1, Q3, IQR, p90, max (`Stopwatch.GetTimestamp()`), and median thread-local managed allocations (`GC.GetAllocatedBytesForCurrentThread()`).
- **Process variation.** With `-Rounds 3`, the runner alternates which build goes first and reports the median of the three process medians. For each build, the noise estimate is the larger of the median within-process IQR and the range of the process medians. Deltas within the sum of these estimates or below 15% are marked as noise. This is a heuristic.
- **Cache comparison.** The same-build table compares `RunOutputs` and `RunCached` on identical input sequences. The latter uses reflection to support older assemblies. On `5944cff` the harness falls back to `RunOutputs` and removes the cache wrapper from callback expressions. Historical comparisons include evaluator changes as well as caching. The `gh.solve.*` rows repeat identical inputs and include cache hits after warmup. They measure the whole solve path.
- **Adverse workloads.** The changing list case mutates one element in place. The cheap slider case scales a list. The two callback cases vary a slider and either change the key on every item or reuse the same average. The latter is intentionally expensive without caching. In normal scripts, calculate the average once before mapping.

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
| Helix twist | 0.373 ms | 0.209 ms |
| Slider faces height | 6.223 ms | 3.094 ms |
| Slider faces minimum area | 5.279 ms | 2.370 ms |

### Reading the results

The managed suite uses a data access adapter for `slider.gh.*`, including a Helix profile made with rectangles and circles. The synthetic heavy case builds 1,000 points and changes only their vertical translation. It deliberately maximizes reusable work. The native tests above use the actual example definitions, including downstream components. Neither measures live viewport FPS or unmanaged heap usage. Offscreen canvas tests measure painting into a bitmap.
