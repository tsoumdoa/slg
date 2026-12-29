# Exercise actual GH sockets and undo snapshots without starting a Rhino process.
. "$PSScriptRoot/SolverSmoke.ps1"
$block = New-SolverBlock 'out { low: width, high: height, middle: depth }'
$apply = $block.GetType().GetMethod('ApplySource',36)
$toggle = $block.GetType().GetMethod('ToggleTreeInput',36)
$treeField = $block.GetType().GetField('treeInputs',36)
$sourceField = $block.GetType().GetField('source',36)
function Save-Ports($component) {
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    if (!$archive.AppendObject($component,'Block')) { throw 'Cannot save block' }
    return $archive
}
function Assert-RejectedMove($component,[string]$draft) {
    $before = (Save-Ports $component).Serialize_Xml()
    try { [void]$apply.Invoke($component,@($draft)); throw "Accepted invalid move in $draft" }
    catch { if ($_.Exception.GetBaseException() -isnot [FormatException]) { throw } }
    if ((Save-Ports $component).Serialize_Xml() -cne $before) { throw "Rejected move changed block in $draft" }
}
$oldInputs = @($block.Params.Input)
$oldOutputs = @($block.Params.Output)
$upstream = New-SolverBlock 'out { a: 3, b: 7, c: 11 }'
$downstream = New-SolverBlock 'out { a: one, b: two, c: three }'
foreach ($index in 0..2) {
    $oldInputs[$index].AddSource($upstream.Params.Output[$index])
    $downstream.Params.Input[$index].AddSource($oldOutputs[$index])
}
[void]$toggle.Invoke($block,@('width'))
[void]$toggle.Invoke($block,@('depth'))
Invoke-Solver $upstream | Out-Null
$original = Save-Ports $block
foreach ($bad in 'in { height from width }; height',
    'in { width from height, height from absent }; width',
    'in { height from width, depth from height }; height + depth',
    'in { height from width, rise from height }; width + rise',
    'in { width from height, height from width }; out { low from high: 1 }',
    'out { high from low: 1, middle from high: 2 }') {
    Assert-RejectedMove $block $bad
}
$swap = 'in { width from height, height from width, depth }; out { low from high: width, high from low: height, middle: depth }'
[void]$apply.Invoke($block,@($swap))
foreach ($index in 0..2) {
    $old = @(1,0,2)[$index]
    if ($block.Params.Input[$index] -ne $oldInputs[$old] -or
        $block.Params.Output[$index] -ne $oldOutputs[$old] -or
        $block.Params.Input[$index].Sources[0] -ne $upstream.Params.Output[$old] -or
        $downstream.Params.Input[$old].Sources[0] -ne $block.Params.Output[$index]) {
        throw "Physical identity changed on swap at $index"
    }
}
if (!$treeField.GetValue($block).SetEquals([string[]]@('height','depth'))) { throw 'Swap lost tree mode' }
if ($sourceField.GetValue($block).Contains(' from ')) { throw 'Swap remained in source' }
$swapped = Save-Ports $block
$results = Invoke-Solver $block
if ($results[0].Branches[0][0].Value -ne 7 -or $results[1].Branches[0][0].Value -ne 3) { throw 'Wrong inputs after swap' }
$results = Invoke-Solver $downstream
if ($results[0].Branches[0][0].Value -ne 3 -or $results[1].Branches[0][0].Value -ne 7) { throw 'Recipients lost their source after swap' }

# Chain into a free name with the source of each move also becoming a destination.
[void]$apply.Invoke($block,@('in { height from width, rise from height, depth }; out { high from low: height, top from high: rise, middle: depth }'))
if ($block.Params.Input.Count -ne 4 -or $block.Params.Output.Count -ne 3 -or
    $oldInputs[0].NickName -cne 'rise' -or $oldInputs[1].NickName -cne 'height' -or
    $oldOutputs[0].NickName -cne 'top' -or $oldOutputs[1].NickName -cne 'high' -or
    !$treeField.GetValue($block).SetEquals([string[]]@('rise','depth'))) { throw 'Rename chain lost identity or tree mode' }
if (!$swapped.ExtractObject($block,'Block') -or $block.Params.Input[0] -ne $oldInputs[1] -or
    $block.Params.Output[1] -ne $oldOutputs[0] -or $downstream.Params.Input[0].Sources[0] -ne $oldOutputs[0] -or
    !$treeField.GetValue($block).SetEquals([string[]]@('height','depth'))) { throw 'Undo of chain failed' }
if (!$original.ExtractObject($block,'Block') -or $block.Params.Input[0] -ne $oldInputs[0] -or
    $block.Params.Output[0] -ne $oldOutputs[0] -or $downstream.Params.Input[0].Sources[0] -ne $oldOutputs[0] -or
    !$treeField.GetValue($block).SetEquals([string[]]@('width','depth'))) { throw 'Undo of swap failed' }

$legacy = [GH_IO.Serialization.GH_Archive]::new()
$fixture = [IO.File]::ReadAllText("$PSScriptRoot/../Tests/Fixtures/v0.1-width.xml")
if (!$legacy.Deserialize_Xml($fixture) -or !$legacy.ExtractObject($block,'Block')) { throw 'Failed to read legacy fixture' }
$firstSocket = $block.Params.Input[0]
$secondSocket = $block.Params.Input[1]
$firstSocket.AddSource($upstream.Params.Output[0])
$secondSocket.NickName = 'width'
Assert-RejectedMove $block 'in { w from width }; w'
$secondSocket.NickName = 'b'
Assert-RejectedMove $block 'in { b from width }; b'
[void]$apply.Invoke($block,@('in { b from width, width from b }; b + width'))
if ($block.Params.Input[0] -ne $firstSocket -or $block.Params.Input[1] -ne $secondSocket -or
    $firstSocket.NickName -cne 'b' -or $firstSocket.Sources[0] -ne $upstream.Params.Output[0]) { throw 'Legacy swap lost wire' }
Write-Output 'Simultaneous input/output swaps, chains, collisions, tree flags, undo snapshots and legacy migration passed'
