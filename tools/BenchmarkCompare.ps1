# Before/after benchmark runner and comparator for SLG.
# Supports:
#   1) Snapshotting a Release build to artifacts without git worktrees:
#        pwsh -NoProfile -File tools/BenchmarkCompare.ps1 -SnapshotDir artifacts/perf-baseline
#   2) Running fresh-process benchmarks on BaselineBinDir & CandidateBinDir and comparing:
#        pwsh -NoProfile -File tools/BenchmarkCompare.ps1 `
#          -BaselineBinDir artifacts/perf-baseline-5944cff/Grasshopper/net8.0 `
#          -CandidateBinDir Grasshopper/bin/Release/net8.0 `
#          -BaselineLabel 5944cff -CandidateLabel current `
#          -OutputDir artifacts/perf-compare
#   3) Comparing two existing JSON reports:
#        pwsh -NoProfile -File tools/BenchmarkCompare.ps1 `
#          -BaselineJson artifacts/perf/baseline.json `
#          -CandidateJson artifacts/perf/candidate.json
[CmdletBinding()]
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$SnapshotDir = '',
    [string]$SourceBinDir = '',
    [string]$BaselineBinDir = '',
    [string]$CandidateBinDir = '',
    [string]$BaselineJson = '',
    [string]$CandidateJson = '',
    [string]$BaselineLabel = 'baseline',
    [string]$CandidateLabel = 'candidate',
    [string[]]$Categories = @('all'),
    [int]$Warmup = 40,
    [int]$Batches = 9,
    [string]$OutputDir = '',
    [string]$OutputMarkdown = '',
    [switch]$IncludeOffscreenCanvas,
    [double]$NoiseThresholdPct = 5.0
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path

# Mode 1: Snapshot existing Release binaries without touching git or locking outputs.
if (-not [string]::IsNullOrWhiteSpace($SnapshotDir)) {
    $src = if ([string]::IsNullOrWhiteSpace($SourceBinDir)) {
        Join-Path $root 'Grasshopper\bin\Release\net8.0'
    } else {
        (Resolve-Path $SourceBinDir).Path
    }
    $dst = if ([IO.Path]::IsPathRooted($SnapshotDir)) { $SnapshotDir } else { Join-Path $root $SnapshotDir }
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    foreach ($name in 'Slg.Core.dll', 'Slg.Grasshopper.gha', 'Slg.Core.pdb', 'Slg.Grasshopper.pdb') {
        $f = Join-Path $src $name
        if (Test-Path $f) {
            Copy-Item -LiteralPath $f -Destination (Join-Path $dst $name) -Force
        }
    }
    $sha = try { (git -C $root rev-parse --short HEAD 2>$null).Trim() } catch { 'unknown' }
    Write-Host "Snapshotted Release binaries ($sha) from '$src' -> '$dst'"
    Get-ChildItem -LiteralPath $dst -File | ForEach-Object {
        $h = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.Substring(0, 12)
        Write-Host ("  {0,-24} {1,10:N0} B  SHA256={2}" -f $_.Name, $_.Length, $h)
    }
    return
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $root ('artifacts\perf-compare-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}

$perfScript = Join-Path $PSScriptRoot 'Performance.ps1'

if ([string]::IsNullOrWhiteSpace($BaselineJson)) {
    if ([string]::IsNullOrWhiteSpace($BaselineBinDir)) {
        throw "Specify -BaselineJson or -BaselineBinDir (or -SnapshotDir to capture a snapshot)."
    }
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    $BaselineJson = Join-Path $OutputDir ("{0}.json" -f ($BaselineLabel -replace '[^A-Za-z0-9._-]', '_'))
    $runParams = @{
        Rhino = $Rhino
        BinDir = $BaselineBinDir
        Label = $BaselineLabel
        Categories = $Categories
        Warmup = $Warmup
        Batches = $Batches
        OutputJson = $BaselineJson
        IncludeOffscreenCanvas = [bool]$IncludeOffscreenCanvas
    }
    & $perfScript @runParams
}

if ([string]::IsNullOrWhiteSpace($CandidateJson)) {
    if ([string]::IsNullOrWhiteSpace($CandidateBinDir)) {
        $CandidateBinDir = Join-Path $root 'Grasshopper\bin\Release\net8.0'
    }
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    $CandidateJson = Join-Path $OutputDir ("{0}.json" -f ($CandidateLabel -replace '[^A-Za-z0-9._-]', '_'))
    $runParams = @{
        Rhino = $Rhino
        BinDir = $CandidateBinDir
        Label = $CandidateLabel
        Categories = $Categories
        Warmup = $Warmup
        Batches = $Batches
        OutputJson = $CandidateJson
        IncludeOffscreenCanvas = [bool]$IncludeOffscreenCanvas
    }
    & $perfScript @runParams
}

$base = Get-Content -LiteralPath $BaselineJson -Raw | ConvertFrom-Json
$cand = Get-Content -LiteralPath $CandidateJson -Raw | ConvertFrom-Json

$candById = @{}
foreach ($r in $cand.results) { $candById[$r.Id] = $r }

function Format-Us([double]$us) {
    if ($us -ge 1000.0) { return ('{0:F2} ms' -f ($us / 1000.0)) }
    return ('{0:F2} us' -f $us)
}

function Format-Bytes([long]$b) {
    if ([Math]::Abs($b) -ge 1048576) { return ('{0:F2} MiB' -f ($b / 1048576.0)) }
    if ([Math]::Abs($b) -ge 10240) { return ('{0:F1} KiB' -f ($b / 1024.0)) }
    return ('{0:N0} B' -f $b)
}

$rows = New-Object System.Collections.Generic.List[object]
foreach ($b in $base.results) {
    $c = $candById[$b.Id]
    if ($null -eq $c) { continue }
    if ($b.Status -ne 'ok' -or $c.Status -ne 'ok') {
        $rows.Add([pscustomobject]@{
            Category = $b.Category
            Id = $b.Id
            MetricKind = $b.MetricKind
            Status = "$($b.Status)->$($c.Status)"
            BaseMedian = $null
            CandMedian = $null
            TimeDeltaPct = $null
            Speedup = $null
            BaseAlloc = $null
            CandAlloc = $null
            AllocDeltaPct = $null
            Signal = 'skipped/error'
            Note = ($c.Note ?? $b.Note)
        })
        continue
    }
    if ($b.MetricKind -eq 'memory') {
        $deltaPct = if ($b.RetainedBytesPerItem -gt 0) {
            100.0 * ($c.RetainedBytesPerItem - $b.RetainedBytesPerItem) / $b.RetainedBytesPerItem
        } else { 0.0 }
        $rows.Add([pscustomobject]@{
            Category = $b.Category
            Id = $b.Id
            MetricKind = 'memory'
            Status = 'ok'
            BaseMedian = $b.RetainedBytesPerItem
            CandMedian = $c.RetainedBytesPerItem
            TimeDeltaPct = [Math]::Round($deltaPct, 2)
            Speedup = $null
            BaseAlloc = $b.RetainedBytesPerItem
            CandAlloc = $c.RetainedBytesPerItem
            AllocDeltaPct = [Math]::Round($deltaPct, 2)
            Signal = if ([Math]::Abs($deltaPct) -ge $NoiseThresholdPct) { 'change' } else { 'flat' }
            Note = $b.Title
        })
        continue
    }

    $bUs = [double]$b.MedianUs
    $cUs = [double]$c.MedianUs
    $timeDeltaPct = if ($bUs -gt 0) { 100.0 * ($cUs - $bUs) / $bUs } else { 0.0 }
    $speedup = if ($cUs -gt 0) { $bUs / $cUs } else { 0.0 }
    $bAlloc = [long]$b.AllocBytesPerOp
    $cAlloc = [long]$c.AllocBytesPerOp
    $allocDeltaPct = if ($bAlloc -gt 0) { 100.0 * ($cAlloc - $bAlloc) / $bAlloc } elseif ($cAlloc -eq 0) { 0.0 } else { 100.0 }

    # Compare absolute delta against combined IQR + relative threshold to flag noise.
    $combinedIqr = [double]$b.IqrUs + [double]$c.IqrUs
    $absDiff = [Math]::Abs($cUs - $bUs)
    $signal = if ($absDiff -le $combinedIqr -or [Math]::Abs($timeDeltaPct) -lt $NoiseThresholdPct) {
        'noise'
    } elseif ($timeDeltaPct -lt 0) {
        'faster'
    } else {
        'slower'
    }

    $rows.Add([pscustomobject]@{
        Category = $b.Category
        Id = $b.Id
        MetricKind = 'timing'
        Status = 'ok'
        BaseMedian = $bUs
        CandMedian = $cUs
        BaseIqr = [double]$b.IqrUs
        CandIqr = [double]$c.IqrUs
        TimeDeltaPct = [Math]::Round($timeDeltaPct, 2)
        Speedup = [Math]::Round($speedup, 2)
        BaseAlloc = $bAlloc
        CandAlloc = $cAlloc
        AllocDeltaPct = [Math]::Round($allocDeltaPct, 2)
        Signal = $signal
        Note = $b.Title
    })
}

$bName = $base.label
$cName = $cand.label
$md = New-Object System.Text.StringBuilder
[void]$md.AppendLine("# SLG Headless Benchmark Comparison: ``$bName`` vs ``$cName``")
[void]$md.AppendLine("")
[void]$md.AppendLine("- **Baseline:** ``$bName`` (`Slg.Core.dll` $(Format-Bytes $base.binaries.core.bytes) ``$($base.binaries.core.sha256.Substring(0,12))`` $($base.binaries.core.lastWriteUtc), `Slg.Grasshopper.gha` $(Format-Bytes $base.binaries.grasshopper.bytes) ``$($base.binaries.grasshopper.sha256.Substring(0,12))`` $($base.binaries.grasshopper.lastWriteUtc))")
[void]$md.AppendLine("- **Candidate:** ``$cName`` (`Slg.Core.dll` $(Format-Bytes $cand.binaries.core.bytes) ``$($cand.binaries.core.sha256.Substring(0,12))`` $($cand.binaries.core.lastWriteUtc), `Slg.Grasshopper.gha` $(Format-Bytes $cand.binaries.grasshopper.bytes) ``$($cand.binaries.grasshopper.sha256.Substring(0,12))`` $($cand.binaries.grasshopper.lastWriteUtc))")
[void]$md.AppendLine("- **Environment:** $($cand.environment.cpu) ($($cand.environment.logicalCores) logical cores), .NET $($cand.environment.dotnetVersion), pwsh $($cand.environment.pwshVersion), ``DOTNET_TieredCompilation=$($cand.environment.tieredCompilation)``")
[void]$md.AppendLine("")

$timingRows = @($rows | Where-Object { $_.Status -eq 'ok' -and $_.MetricKind -eq 'timing' })
$faster = @($timingRows | Where-Object { $_.Signal -eq 'faster' } | Sort-Object TimeDeltaPct)
$slower = @($timingRows | Where-Object { $_.Signal -eq 'slower' } | Sort-Object TimeDeltaPct -Descending)
$allocWins = @($timingRows | Where-Object { $_.AllocDeltaPct -le -5.0 } | Sort-Object AllocDeltaPct)

[void]$md.AppendLine("## Summary")
[void]$md.AppendLine("")
[void]$md.AppendLine("- Benchmarks compared: **$($timingRows.Count)** timing cases (faster: **$($faster.Count)**, slower: **$($slower.Count)**, within noise/threshold: **$($timingRows.Count - $faster.Count - $slower.Count)**; allocation reductions >= 5%: **$($allocWins.Count)**)")
if ($faster.Count -gt 0) {
    $top = ($faster | Select-Object -First 5 | ForEach-Object { "``$($_.Id)`` ($($_.Speedup)x, $($_.TimeDeltaPct)%)" }) -join ', '
    [void]$md.AppendLine("- Largest speedups: $top")
}
if ($slower.Count -gt 0) {
    $top = ($slower | Select-Object -First 5 | ForEach-Object { "``$($_.Id)`` ($($_.Speedup)x, +$($_.TimeDeltaPct)%)" }) -join ', '
    [void]$md.AppendLine("- Largest slowdowns: $top")
}
[void]$md.AppendLine("")
[void]$md.AppendLine("## Detailed Results")
[void]$md.AppendLine("")
[void]$md.AppendLine("| Category | Benchmark | $bName median | $cName median | Time Δ | Speedup | $bName alloc | $cName alloc | Alloc Δ | Signal |")
[void]$md.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |")

foreach ($r in $rows) {
    if ($r.Status -ne 'ok') {
        [void]$md.AppendLine("| $($r.Category) | ``$($r.Id)`` | - | - | - | - | - | - | - | $($r.Status): $($r.Note) |")
        continue
    }
    if ($r.MetricKind -eq 'memory') {
        $dSign = if ($r.AllocDeltaPct -gt 0) { '+' } else { '' }
        [void]$md.AppendLine("| $($r.Category) | ``$($r.Id)`` | - | - | - | - | $(Format-Bytes $r.BaseAlloc)/panel | $(Format-Bytes $r.CandAlloc)/panel | $dSign$($r.AllocDeltaPct)% | $($r.Signal) |")
        continue
    }
    $tSign = if ($r.TimeDeltaPct -gt 0) { '+' } else { '' }
    $aSign = if ($r.AllocDeltaPct -gt 0) { '+' } else { '' }
    [void]$md.AppendLine("| $($r.Category) | ``$($r.Id)`` | $(Format-Us $r.BaseMedian) | $(Format-Us $r.CandMedian) | $tSign$($r.TimeDeltaPct)% | $($r.Speedup)x | $(Format-Bytes $r.BaseAlloc) | $(Format-Bytes $r.CandAlloc) | $aSign$($r.AllocDeltaPct)% | $($r.Signal) |")
}

$mdText = $md.ToString()
Write-Host ""
Write-Host $mdText

if (-not [string]::IsNullOrWhiteSpace($OutputMarkdown)) {
    $mdDir = Split-Path -Parent $OutputMarkdown
    if ($mdDir) { New-Item -ItemType Directory -Force -Path $mdDir | Out-Null }
    Set-Content -LiteralPath $OutputMarkdown -Value $mdText -Encoding UTF8
    Write-Host "Saved Markdown comparison: $OutputMarkdown"
}
