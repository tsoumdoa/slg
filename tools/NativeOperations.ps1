# Runs the example of every operation and every "=> native: Type" idiom in one headless Rhino.
# Start it with NativeSmoke.ps1 -Checks NativeOperations.ps1, which enforces a timeout.
# With -Managed it starts no Rhino and skips what needs the kernel.
param([string]$Rhino = 'C:/Program Files/Rhino 8', [switch]$Managed)
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
$sys = "$Rhino/System"
$core = $null
if ($Managed) { [void][Reflection.Assembly]::LoadFrom("$sys/RhinoCommon.dll") }
else {
    $env:PATH = "$sys;$env:PATH"
    [void][Reflection.Assembly]::LoadFrom("$sys/netcore/RhinoCommon.dll")
    Write-Output 'Initializing headless RhinoCore...'
    $core = [Rhino.Runtime.InProcess.RhinoCore]::new(
        [string[]]@('/nosplash', '/notemplate'), [Rhino.Runtime.InProcess.WindowStyle]::NoWindow)
}
try {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path "$bin/Slg.Core.dll").Path)
    $plugin = [Reflection.Assembly]::LoadFrom((Resolve-Path "$bin/Slg.Grasshopper.gha").Path)
    $library = [Slg.Geometry]::Library(1000)
    $inside = [Reflection.BindingFlags]'NonPublic,Static'
    $typeName = $plugin.GetType('Slg.Geometry').GetMethod('TypeName', $inside)
    $snapshot = [Slg.Catalog].GetProperty('Current', $inside).GetValue($null)
    $declared = $snapshot.GetType().GetProperty('Declared', [Reflection.BindingFlags]'NonPublic,Instance').GetValue($snapshot)

    function Get-Leaves($value) {
        if ($value -is [Slg.Tree]) { foreach ($branch in $value.Branches.Values) { Get-Leaves $branch } }
        elseif ($value -is [object[]]) { foreach ($item in $value) { Get-Leaves $item } }
        else { , $value }
    }
    # The types of a result, with a complaint when Rhino calls some of its geometry invalid. Only the kernel can
    # tell, and looking for it in vain takes most of a second each time.
    function Get-Summary([string]$Code) {
        $script = [Slg.Script]::Compile($Code)
        $script.CheckNames($library.Keys)
        $result = $script.RunOutputs($null, $library)
        $leaves = @(foreach ($value in $result.Values) { Get-Leaves $value })
        if (!$Managed) {
            foreach ($leaf in $leaves) {
                if ($leaf.PSObject.Properties['IsValid'] -and !$leaf.IsValid) { throw "returned an invalid $($leaf.GetType().Name)" }
            }
        }
        $names = @($leaves | ForEach-Object { $typeName.Invoke($null, @(, $_.GetType())) } | Sort-Object -Unique)
        [pscustomobject]@{ Count = $leaves.Count; Types = $names -join ', ' }
    }

    $failures = [Collections.Generic.List[string]]::new()
    $ran = 0
    foreach ($op in $declared) {
        if ($Managed -and $op.NeedsRhino) { continue }
        try {
            $summary = Get-Summary $op.Example
            $ran++
            if ($op.NeedsRhino) { Write-Output "$($op.Name): $($summary.Count) $($summary.Types)" }
            if (!$summary.Count) { throw 'returned nothing' }
        } catch { $failures.Add("$($op.Name): $($op.Example) -- $($_.Exception.GetBaseException().Message)") }
    }
    Write-Output "$ran operation examples ran."

    $idioms = 0
    foreach ($file in Get-ChildItem "$PSScriptRoot/../GeometryTests/Idioms/*.txt") {
        $lines = [Collections.Generic.List[string]]::new()
        foreach ($line in [IO.File]::ReadAllLines($file)) {
            if ($line.StartsWith('##')) { continue }
            if (!$line.StartsWith('=>')) { $lines.Add($line); continue }
            $source = ($lines -join "`n").Trim()
            $lines.Clear()
            if ($Managed -or $line -notmatch '^=> native: (.+)$') { continue }
            # The inferred type names the containers too, such as List<Curve>.
            $expected = $Matches[1] -replace '^.*<|>+$'
            try {
                $summary = Get-Summary $source
                $idioms++
                if ($summary.Count -and $summary.Types -ne $expected) { throw "returned $($summary.Types) instead of $expected" }
            } catch { $failures.Add("$($file.Name): $source -- $($_.Exception.GetBaseException().Message)") }
        }
    }
    Write-Output "$idioms native idioms ran."
    if ($failures.Count) { $failures | Write-Output; throw "$($failures.Count) operations failed." }
} finally { if ($core) { $core.Dispose() } }
Write-Output 'SLG native checks completed.'
