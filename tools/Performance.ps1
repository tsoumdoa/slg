# Reproducible headless Release microbenchmarks for SLG.
# Runs in a fresh PowerShell 7 child process against a shadow-copied binary
# directory so shared build outputs (Grasshopper/bin/Release) are never locked.
# No GUI windows are shown and no live Rhino process is required.
[CmdletBinding()]
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$BinDir = '',
    [string]$Label = 'current',
    [string[]]$Categories = @('all'),
    [int]$Warmup = 40,
    [int]$Batches = 9,
    [string]$OutputJson = '',
    [switch]$IncludeOffscreenCanvas,
    [switch]$AllowTieredCompilation,
    [switch]$NoShadowCopy,
    [string]$SourceBinDir = ''
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
if ([string]::IsNullOrWhiteSpace($BinDir)) {
    $BinDir = Join-Path $root 'Grasshopper\bin\Release\net8.0'
}
$resolvedBin = (Resolve-Path $BinDir).Path
$corePath = Join-Path $resolvedBin 'Slg.Core.dll'
$ghaPath = Join-Path $resolvedBin 'Slg.Grasshopper.gha'
if (!(Test-Path $corePath) -or !(Test-Path $ghaPath)) {
    throw "Missing Slg.Core.dll or Slg.Grasshopper.gha in '$resolvedBin'. Build Release first (dotnet build Slg.sln -c Release)."
}

# Outer wrapper: shadow-copy binaries and spawn a fresh child pwsh process with
# DOTNET_TieredCompilation=0 so shared build outputs are never locked and JIT
# state is clean on every run.
if (-not $NoShadowCopy) {
    $stage = Join-Path ([IO.Path]::GetTempPath()) ("slg-perf-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    try {
        foreach ($name in 'Slg.Core.dll', 'Slg.Grasshopper.gha', 'Slg.Core.pdb', 'Slg.Grasshopper.pdb') {
            $src = Join-Path $resolvedBin $name
            if (Test-Path $src) {
                Copy-Item -LiteralPath $src -Destination (Join-Path $stage $name) -Force
            }
        }
        $pwshExe = (Get-Process -Id $PID).Path
        $childArgs = @(
            '-NoProfile',
            '-File', $PSCommandPath,
            '-NoShadowCopy',
            '-Rhino', $Rhino,
            '-BinDir', $stage,
            '-SourceBinDir', $resolvedBin,
            '-Label', $Label,
            '-Categories', ($Categories -join ','),
            '-Warmup', $Warmup.ToString(),
            '-Batches', $Batches.ToString()
        )
        if (-not [string]::IsNullOrWhiteSpace($OutputJson)) {
            $childArgs += @('-OutputJson', $OutputJson)
        }
        if ($IncludeOffscreenCanvas) { $childArgs += '-IncludeOffscreenCanvas' }
        if ($AllowTieredCompilation) { $childArgs += '-AllowTieredCompilation' }

        $prevTiered = $env:DOTNET_TieredCompilation
        try {
            if (-not $AllowTieredCompilation) {
                $env:DOTNET_TieredCompilation = '0'
            }
            & $pwshExe @childArgs
            $code = $LASTEXITCODE
            if ($code -ne 0) {
                throw "Benchmark child process failed with exit code $code."
            }
        } finally {
            if ($null -eq $prevTiered) {
                Remove-Item Env:DOTNET_TieredCompilation -ErrorAction SilentlyContinue
            } else {
                $env:DOTNET_TieredCompilation = $prevTiered
            }
        }
    } finally {
        $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
        $tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\','/')
        if ((Split-Path -Parent $resolvedStage) -eq $tempRoot -and (Split-Path -Leaf $resolvedStage) -match '^slg-perf-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
    return
}

# Child process execution: load staged assemblies and run compiled C# harness.
$originBin = if ([string]::IsNullOrWhiteSpace($SourceBinDir)) { $resolvedBin } else { $SourceBinDir }
$originCore = Join-Path $originBin 'Slg.Core.dll'
$originGha = Join-Path $originBin 'Slg.Grasshopper.gha'
$coreInfoPath = if (Test-Path $originCore) { $originCore } else { $corePath }
$ghaInfoPath = if (Test-Path $originGha) { $originGha } else { $ghaPath }
$coreInfo = Get-Item -LiteralPath $coreInfoPath
$ghaInfo = Get-Item -LiteralPath $ghaInfoPath
$coreHash = (Get-FileHash -LiteralPath $corePath -Algorithm SHA256).Hash
$ghaHash = (Get-FileHash -LiteralPath $ghaPath -Algorithm SHA256).Hash

Add-Type -AssemblyName System.Windows.Forms
$gh = "$Rhino/Plug-ins/Grasshopper"
$refs = @(
    "$Rhino/System/RhinoCommon.dll",
    "$gh/GH_IO.dll",
    "$gh/Grasshopper.dll",
    "$Rhino/System/Eto.dll",
    $corePath,
    $ghaPath
)
foreach ($f in $refs) {
    if (!(Test-Path $f)) { throw "Missing required reference assembly: $f" }
    [void][Reflection.Assembly]::LoadFrom($f)
}

$extraRefs = @(
    (Get-ChildItem "$PSHOME/ref/*.dll").FullName
    [Drawing.Graphics].Assembly.Location
    [Windows.Forms.Control].Assembly.Location
    [Windows.Forms.Keys].Assembly.Location
    "$PSHOME/System.Windows.Forms.Primitives.dll"
    "$PSHOME/System.Private.Windows.Core.dll"
    "$PSHOME/System.Private.Windows.GdiPlus.dll"
) | Where-Object { $_ -and (Test-Path $_) }

$harnessPath = Join-Path $PSScriptRoot 'BenchmarkHarness.cs'
Add-Type -Path $harnessPath `
    -CompilerOptions @('/optimize+', '/nowarn:1701,1702') `
    -ReferencedAssemblies ($refs + $extraRefs)

$catCsv = ($Categories -join ',')
Write-Host ("=== SLG Headless Benchmarks [{0}] ===" -f $Label)
Write-Host ("BinDir: {0}" -f $originBin)
Write-Host ("Slg.Core.dll:        {0:N0} B | SHA256 {1}" -f $coreInfo.Length, $coreHash.Substring(0, 12))
Write-Host ("Slg.Grasshopper.gha: {0:N0} B | SHA256 {1}" -f $ghaInfo.Length, $ghaHash.Substring(0, 12))
Write-Host ("Runtime: .NET {0} | pwsh {1} | TieredCompilation={2} | Batches={3} | Warmup={4}" -f `
    [Environment]::Version, $PSVersionTable.PSVersion, ($env:DOTNET_TieredCompilation ?? '<default>'), $Batches, $Warmup)
Write-Host ""

$swTotal = [Diagnostics.Stopwatch]::StartNew()
$resultsJson = [SlgBenchmarkRunner]::RunAll($root, $catCsv, $Warmup, $Batches, [bool]$IncludeOffscreenCanvas)
$swTotal.Stop()

Write-Host ""
Write-Host ("Completed in {0:F2} s" -f $swTotal.Elapsed.TotalSeconds)

if (-not [string]::IsNullOrWhiteSpace($OutputJson)) {
    $outDir = Split-Path -Parent $OutputJson
    if ($outDir) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
    $gitHead = try { (git -C $root rev-parse HEAD 2>$null).Trim() } catch { '' }
    $gitDirty = try { [bool](git -C $root status --porcelain 2>$null) } catch { $false }
    $cpuName = try { (Get-CimInstance Win32_Processor -ErrorAction Stop | Select-Object -First 1).Name.Trim() } catch { [Environment]::GetEnvironmentVariable('PROCESSOR_IDENTIFIER') }
    $payload = [ordered]@{
        schemaVersion = 1
        label = $Label
        timestampUtc = [DateTime]::UtcNow.ToString('o')
        elapsedSeconds = [Math]::Round($swTotal.Elapsed.TotalSeconds, 3)
        environment = [ordered]@{
            os = [Environment]::OSVersion.VersionString
            cpu = $cpuName
            logicalCores = [Environment]::ProcessorCount
            dotnetVersion = [Environment]::Version.ToString()
            pwshVersion = $PSVersionTable.PSVersion.ToString()
            tieredCompilation = ($env:DOTNET_TieredCompilation ?? 'default')
            rhinoPath = $Rhino
            gitHead = $gitHead
            gitDirty = $gitDirty
            categories = $catCsv
            includeOffscreenCanvas = [bool]$IncludeOffscreenCanvas
            warmup = $Warmup
            batches = $Batches
        }
        binaries = [ordered]@{
            sourceBinDir = $originBin
            core = [ordered]@{
                bytes = $coreInfo.Length
                lastWriteUtc = $coreInfo.LastWriteTimeUtc.ToString('o')
                sha256 = $coreHash
            }
            grasshopper = [ordered]@{
                bytes = $ghaInfo.Length
                lastWriteUtc = $ghaInfo.LastWriteTimeUtc.ToString('o')
                sha256 = $ghaHash
            }
        }
        caveats = @(
            'Headless process without live Rhino/RhinoCore (rhcommon_c native P/Invoke ops such as Brep, Mesh, Curve.DivideByCount, Surface.CreateExtrusion, Box/Cylinder/Sphere GH_Convert.ToGoo, and Circle/Box Transform are excluded).',
            'No GUI windows are shown; GH component solves use an in-memory IGH_DataAccess adapter (BenchDataAccess) rather than a live Grasshopper document scheduler or viewport.',
            'Single-workstation wall-clock timings vary with background load and CPU frequency scaling; use IQR and repeated rounds to separate real changes from noise.'
        )
        results = ($resultsJson | ConvertFrom-Json)
    }
    $payload | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutputJson -Encoding UTF8
    Write-Host ("Saved JSON report: {0}" -f $OutputJson)
}
