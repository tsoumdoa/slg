# Real GH parameter objects, wires and archives, no Rhino process.
. "$PSScriptRoot/SolverSmoke.ps1"
$block = New-SolverBlock 'out { area: width * 2, total: width + 1 }'
$apply = $block.GetType().GetMethod('ApplySource',36)
$upstream = New-SolverBlock '21'
$wire = $block.Params.Input[0]
$wire.AddSource($upstream.Params.Output[0])
Invoke-Solver $upstream | Out-Null
$area = $block.Params.Output[0]
$other = $block.Params.Output[1]
$downstream = New-SolverBlock 'value + 1'
$downstream.Params.Input[0].AddSource($area)
$before = [GH_IO.Serialization.GH_Archive]::new()
if (!$before.AppendObject($block,'block')) { throw 'Snapshot failed' }
foreach ($bad in 'out { size from missing: 1 }', 'out { total from area: 1 }',
        'in { w from width }; out { size from area: w, n from stale: 2 }') {
    try { [void]$apply.Invoke($block,@($bad)); throw 'Accepted invalid output rename' }
    catch { if ($_.Exception.GetBaseException() -isnot [FormatException]) { throw } }
    if ($area.NickName -cne 'area' -or $wire.NickName -cne 'width' -or $downstream.Params.Input[0].Sources[0] -ne $area) {
        throw 'Invalid rename changed a socket or wire'
    }
}
[void]$apply.Invoke($block,@('in { w from width }; out { total: w + 1, size from area: w * 2 }'))
if ($area.NickName -cne 'size' -or $block.Params.Output.Count -ne 2 -or
    $block.Params.Output[1] -ne $area -or $block.Params.Output[0] -ne $other -or
    $downstream.Params.Input[0].Sources[0] -ne $area) { throw 'Rename lost wire or recreated output' }
Invoke-Solver $block | Out-Null
if ((Invoke-Solver $downstream)[0].Branches[0][0].Value -ne 43) { throw 'Renamed output failed to solve' }
$after = [GH_IO.Serialization.GH_Archive]::new()
if (!$after.AppendObject($block,'block')) { throw 'Cannot save renamed block' }
$copy = New-SolverBlock '1'
if (!$after.ExtractObject($copy,'block') -or $copy.Params.Output[1].InstanceGuid -ne $area.InstanceGuid -or
    $copy.GetType().GetField('source',36).GetValue($copy) -cne 'in { w }; out { total: w + 1, size: w * 2 }') {
    throw 'Saved source or output ID changed'
}
if (!$before.ExtractObject($block,'block') -or $block.Params.Output[0] -ne $area -or $area.NickName -cne 'area' -or
    $block.Params.Input[0] -ne $wire -or $wire.NickName -cne 'width' -or
    $downstream.Params.Input[0].Sources[0] -ne $area) { throw 'Snapshot restore lost a renamed socket' }
$single = New-SolverBlock '2'
$r = $single.Params.Output[0]
[void]$apply.Invoke($single,@('out { result from R: 2 }'))
if ($single.Params.Output[0] -ne $r -or $r.NickName -cne 'result') { throw 'Single output conversion failed' }
Write-Output 'Output rename, collision rejection, reorder, solve, archive and snapshot restore passed'
$short = New-SolverBlock "dga = 21`nout { dga, twice: dga * 2 }"
$socket = $short.Params.Output[0]
$values = Invoke-Solver $short
if ($values[0].Branches[0][0].Value -ne 21 -or $values[1].Branches[0][0].Value -ne 42) { throw 'Bare output failed' }
[void]$apply.Invoke($short,@("dga = 21`nout { dga: 2, twice: dga * 2 }"))
$values = Invoke-Solver $short
if ($short.Params.Output[0] -ne $socket -or $values[0].Branches[0][0].Value -ne 2 -or $values[1].Branches[0][0].Value -ne 42) { throw 'Explicit output changed local or socket' }
Write-Output 'Bare and explicit output values and socket identity passed'
