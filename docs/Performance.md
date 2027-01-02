# SLG performance checks

Run these from the repository root with PowerShell 7 on Windows and Rhino 8 installed. Run the benchmark in a fresh process to avoid cached assemblies.

```powershell
dotnet build Slg.sln -c Release
$env:DOTNET_TieredCompilation = '0'
pwsh -NoProfile -File tools/Performance.ps1
```

The script warms each case 40 times, reports the median time of nine batches and measures thread-local managed allocation per operation. It compiles the loop in C# to avoid timing PowerShell invocation. The geometry library is requested at 1,000 model units per meter. The solver uses real GH parameters and a data-access adapter. The paint test draws the object pass into a bitmap with no wires or Grasshopper scheduler. It does not measure live viewport FPS or native geometry memory.

## Local Release measurements

| Operation | v0.9.0 time | v0.10.0 time | v0.9.0 allocated | v0.10.0 allocated |
| --- | ---: | ---: | ---: | ---: |
| Scalar GH solve with adapter | 13.84 µs | 5.82 µs | 43,768 B | 8,080 B |
| Read one flat branch among 1,000 | 817.91 µs | 1.94 µs | 230,008 B | 7,024 B |
| Typed multiplication of 1,000 values | 125.80 µs | 68.94 µs | 126,368 B | 79,216 B |
| Validate the face selector | 172.02 µs | 112.83 µs | 174,344 B | 112,608 B |
| Member suggestions on that script | 106.55 µs | 99.89 µs | 137,128 B | 137,144 B |
| Paint 100 tiny blocks at 25% | 4.38 ms | 1.38 ms | 128,000 B | 3,200 B |
| Paint one tiny block at 100% | 78.67 µs | 70.93 µs | 1,280 B | 112 B |

Timings vary with machine load. These are observations from one workstation. The branch lookup uses a prebuilt tree with single-item branches. Nested values still require materialization to preserve paths. At overview zoom the renderer skips unreadable text. Full detail returns on zoom or typing. Drawing resources are shared per canvas and released with the canvas.

The approximate retained managed heap per unsolved small panel over a cohort of 500 was 3,712 B before and 3,752 B after. The two plugin binaries grew from 403 KiB to about 442 KiB. The main improvement is less temporary allocation during solves and drawing. The standalone member suggestion probe still allocates about 137 KB. In the editor the receiver type now comes back with the suggestions to avoid a second probe.

## Limits

Each synchronous evaluation has a shared collection expansion budget of 2,000,000 slots. Repeated intermediate results count, including parent broadcasts and the upper bound for filters. Sequence generation has its own 1,000,000-item limit. This does not cap native Rhino memory. Use a smaller sample, reduce a list before mapping it or split very large jobs into stages. Press Esc in Grasshopper to stop a long evaluation. A single call into Rhino finishes first. An evaluation also ends with an error after 100 million steps. A compiled callback counts as one step for each item.

Run `tools/NativeSmoke.ps1` separately to test the Rhino kernel and a Grasshopper document with undo. Use `tools/CanvasPixelsSmoke.ps1` for view/edit comparisons and `tools/DraftSizeSmoke.ps1` for changes made after typing.
