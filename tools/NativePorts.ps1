# Called by NativeWorker after loading Grasshopper inside the isolated RhinoCore.
$ErrorActionPreference = 'Stop'
$type = [Slg.BlockComponent]
$apply = $type.GetMethod('ApplySource',36)
$change = $type.GetMethod('ChangePort',36)
$source = $type.GetField('source',36)
$trees = $type.GetField('treeInputs',36)
$doc = [Grasshopper.Kernel.GH_Document]::new()
function New-PortBlock([string]$text) {
    $b = [Slg.BlockComponent]::new()
    $b.CreateAttributes()
    [void]$apply.Invoke($b,@($text))
    if (!$doc.AddObject($b,$false)) { throw 'Could not add socket test block' }
    return $b
}
function Edit-Port($b, [bool]$isInput, $old, $new, [string]$expression = '0') {
    [void]$change.Invoke($b,@($isInput,$old,$new,$expression))
}
function Assert-Blocked($b, [bool]$isInput, $old, $new, [string]$reason) {
    $before = $source.GetValue($b)
    $ids = @($b.Params.Input.InstanceGuid) + @($b.Params.Output.InstanceGuid)
    try { Edit-Port $b $isInput $old $new }
    catch {
        if ($_.Exception.GetBaseException().Message -notmatch $reason) { throw }
        if ($before -cne $source.GetValue($b) -or ($ids -join ',') -ne
            ((@($b.Params.Input.InstanceGuid) + @($b.Params.Output.InstanceGuid)) -join ',')) {
            throw 'Rejected socket edit changed source or parameters'
        }
        return
    }
    throw "Unexpectedly accepted socket edit $old -> $new"
}
function Assert-Connected([string]$inputName,[string]$outputName) {
    $inlet = $block.Params.Input[0]
    $outlet = $block.Params.Output[0]
    if ($inlet.NickName -cne $inputName -or $outlet.NickName -cne $outputName -or
        $inlet.InstanceGuid -ne $inId -or $outlet.InstanceGuid -ne $outId -or
        $inlet.SourceCount -ne 1 -or $inlet.Sources[0].InstanceGuid -ne $up.Params.Output[0].InstanceGuid -or
        $outlet.Recipients.Count -ne 1 -or $sink.Params.Input[0].Sources[0].InstanceGuid -ne $outId -or
        !$trees.GetValue($block).SetEquals([string[]]@($inputName))) {
        throw "Wire, Tree access or identity changed for $inputName / $outputName"
    }
}
try {
    $doc.Enabled = $false
    $up = New-PortBlock '21'
    $block = New-PortBlock "in { width: Number }`nwidth * 2"
    $sink = New-PortBlock 'value + 1'
    $block.Params.Input[0].AddSource($up.Params.Output[0])
    $sink.Params.Input[0].AddSource($block.Params.Output[0])
    $inId = $block.Params.Input[0].InstanceGuid
    $outId = $block.Params.Output[0].InstanceGuid
    [void]$type.GetMethod('ToggleTreeInput',36).Invoke($block,@('width'))
    Assert-Blocked $block $true 'width' $null 'disconnect'
    Assert-Blocked $block $false 'R' $null 'disconnect'
    Assert-Blocked $block $true 'lib' $null 'reserved'
    Edit-Port $block $true 'width' 'span'
    Assert-Connected 'span' 'R'
    if (!$doc.Undo()) { throw 'Input undo not recorded' }
    Assert-Connected 'width' 'R'
    if (!$doc.Redo()) { throw 'Input redo not recorded' }
    Assert-Connected 'span' 'R'
    Edit-Port $block $false 'R' 'area'
    Assert-Connected 'span' 'area'
    if (!$doc.Undo()) { throw 'Output undo not recorded' }
    Assert-Connected 'span' 'R'
    if (!$doc.Redo()) { throw 'Output redo not recorded' }
    Assert-Connected 'span' 'area'

    Edit-Port $block $true $null 'label' 'Text'
    Edit-Port $block $false $null 'doubleArea' 'span * 4'
    Assert-Connected 'span' 'area'
    if (($block.Params.Input.NickName -join ',') -cne 'span,label,lib' -or
        ($block.Params.Output.NickName -join ',') -cne 'area,doubleArea' -or
        $source.GetValue($block) -notmatch 'label\s*:\s*Text') { throw 'Socket addition did not update code' }
    Assert-Blocked $block $true 'span' 'label' 'exists'
    Assert-Blocked $block $false 'area' 'doubleArea' 'exists'
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    $copy = [Slg.BlockComponent]::new()
    $copy.CreateAttributes()
    if (!$archive.AppendObject($block,'Block') -or !$archive.ExtractObject($copy,'Block') -or
        $source.GetValue($copy) -cne $source.GetValue($block) -or $source.GetValue($copy).Contains(' from ') -or
        $copy.Params.Input[0].InstanceGuid -ne $inId -or $copy.Params.Output[0].InstanceGuid -ne $outId -or
        $copy.Params.Input[0].Sources[0].ProxyGuid -ne $up.Params.Output[0].InstanceGuid -or
        !$trees.GetValue($copy).Contains('span')) { throw 'Archive lost socket metadata' }
    $doc.Enabled = $true
    $doc.NewSolution($true)
    if ($sink.Params.Output[0].VolatileData.get_Branch(0)[0].Value -ne 43 -or
        $block.Params.Output[1].VolatileData.get_Branch(0)[0].Value -ne 84) { throw 'Live graph returned incorrect results' }
    $doc.Enabled = $false
    Edit-Port $block $false 'doubleArea' $null
    Edit-Port $block $true 'label' $null
    Assert-Connected 'span' 'area'
    if ($block.Params.Input.Count -ne 2 -or $block.Params.Output.Count -ne 1) { throw 'Removal left extra sockets' }
    if (!$doc.Undo() -or $block.Params.Input[1].NickName -cne 'label' -or
        !$doc.Redo() -or $block.Params.Input.Count -ne 2) { throw 'Removal undo or redo failed' }
    Assert-Connected 'span' 'area'

    $spare = New-PortBlock 'in { spare }; out { saved: 1 }'
    $spare.Params.Input[0].SetPersistentData([Grasshopper.Kernel.Types.GH_Number]::new(9))
    $consumer = New-PortBlock 'data'
    $consumer.Params.Input[0].AddSource($spare.Params.Output[0])
    [void]$apply.Invoke($spare,@('2'))
    Assert-Blocked $spare $true 'spare' $null 'stored data'
    Assert-Blocked $spare $false 'saved' $null 'disconnect'
    $spare.Params.Input[0].PersistentData.Clear()
    Edit-Port $spare $true 'spare' $null
    if ($spare.Params.Input.Count -ne 1 -or $spare.Params.Output.Count -ne 2) { throw 'Detached input not removed safely' }
    $consumer.Params.Input[0].RemoveAllSources()
    Edit-Port $spare $false 'saved' $null
    if ($spare.Params.Output.Count -ne 1 -or $source.GetValue($spare) -cne '2') { throw 'Detached output not removed safely' }
    $consumer.Params.Input[0].AddSource($spare.Params.Output[0])
    [void]$apply.Invoke($spare,@('out { single: 3 }'))
    Assert-Blocked $spare $false 'single' $null 'unused R'
    $consumer.Params.Input[0].RemoveAllSources()
    Edit-Port $spare $false 'single' $null
    if ($spare.Params.Output.Count -ne 1 -or $spare.Params.Output[0].NickName -cne 'R') { throw 'Default output not restored' }
    $implicit = New-PortBlock 'width * 2'
    $implicit.Params.Input[0].AddSource($up.Params.Output[0])
    $original = $implicit.Params.Input[0]
    Edit-Port $implicit $true 'width' 'distance'
    if ($source.GetValue($implicit) -notmatch 'distance \* 2' -or $implicit.Params.Input[0] -ne $original -or
        $original.Sources[0] -ne $up.Params.Output[0]) { throw 'Implicit input rename lost the reference or wire' }
    $original.RemoveAllSources()
    Assert-Blocked $implicit $true 'distance' $null 'referenced'

    $canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
    try {
        $canvas.Size = [Drawing.Size]::new(900,600)
        $canvas.Document = $doc
        $block.Attributes.PerformLayout()
        [void]$type.GetMethod('EditFromKeyboard',36).Invoke($block,@($canvas))
        Assert-Blocked $block $true $null 'extra' 'draft'
        $type.GetField('inline',36).GetValue($block).Finish.Invoke($false)
    } finally { $canvas.Document = $null; $canvas.Dispose() }
    Write-Output 'Native socket commands passed live solving, undo/redo, Tree access, archive, draft and disconnection safeguards.'
} finally { $doc.Dispose() }
