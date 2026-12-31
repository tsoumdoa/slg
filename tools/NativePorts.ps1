# Called by NativeWorker after loading Grasshopper inside the isolated RhinoCore.
$ErrorActionPreference = 'Stop'
$type = [Slg.BlockComponent]
$apply = $type.GetMethod('ApplySource',36)
$change = $type.GetMethod('ChangePort',36)
$insert = $type.GetMethod('InsertPort',36)
$setGuard = $type.GetMethod('SetInputGuard',36)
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
    Assert-Refused $b { Edit-Port $b $isInput $old $new } $reason
}
function Assert-Refused($b, [scriptblock]$action, [string]$reason) {
    $before = $source.GetValue($b)
    $ids = @($b.Params.Input.InstanceGuid) + @($b.Params.Output.InstanceGuid)
    try { & $action }
    catch {
        if ($_.Exception.GetBaseException().Message -notmatch $reason) { throw }
        if ($before -cne $source.GetValue($b) -or ($ids -join ',') -ne
            ((@($b.Params.Input.InstanceGuid) + @($b.Params.Output.InstanceGuid)) -join ',')) {
            throw 'Rejected socket edit changed source or parameters'
        }
        return
    }
    throw "Unexpectedly accepted socket edit $action"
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
    $piped = New-PortBlock '16 |> out(start) |> sqrt() |> out(end)'
    $linked = New-PortBlock 'value + 1'
    $linked.Params.Input[0].AddSource($piped.Params.Output[0])
    $tapId = $piped.Params.Output[0].InstanceGuid
    Edit-Port $piped $false 'start' 'initial'
    if ($source.GetValue($piped) -cne '16 |> out(initial) |> sqrt() |> out(end)' -or
        $linked.Params.Input[0].Sources[0].InstanceGuid -ne $tapId) { throw 'Output pipe rename lost its wire' }
    if (!$doc.Undo() -or $piped.Params.Output[0].NickName -cne 'start' -or !$doc.Redo() -or
        $linked.Params.Input[0].Sources[0].InstanceGuid -ne $tapId) { throw 'Output pipe undo/redo lost its wire' }
    $doc.Enabled = $true
    $doc.NewSolution($true)
    if ($linked.Params.Output[0].VolatileData.get_Branch(0)[0].Value -ne 17 -or
        $piped.Params.Output[1].VolatileData.get_Branch(0)[0].Value -ne 4) { throw 'Wrong intermediate or final value' }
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

    # Start with three inferred inputs. Guarding a later one must not drag
    # it to the beginning, even when the following parameter is still inferred.
    $ordered = New-PortBlock 'width + height + depth'
    $observer = New-PortBlock 'v * 2'
    $observer.Params.Input[0].AddSource($ordered.Params.Output[0])
    $resultId = $ordered.Params.Output[0].InstanceGuid
    $originalIds = @($ordered.Params.Input.InstanceGuid)
    foreach ($i in 0..2) { $ordered.Params.Input[$i].AddSource($up.Params.Output[0]) }
    [void]$type.GetMethod('ToggleTreeInput',36).Invoke($ordered,@('height'))
    function Assert-InputOrder([string]$expected,[string]$treeLabel) {
        if (($ordered.Params.Input.NickName -join ',') -cne $expected -or
            !$trees.GetValue($ordered).SetEquals([string[]]@($treeLabel))) { throw "Wrong input order or tree flag for $expected" }
        $existing = @($ordered.Params.Input | Where-Object { $_.InstanceGuid -in $originalIds })
        if (($existing.InstanceGuid -join ',') -ne ($originalIds -join ',')) { throw 'Existing inputs reordered or replaced' }
        foreach ($p in $existing[0..2]) {
            if ($p.SourceCount -ne 1 -or $p.Sources[0].InstanceGuid -ne $up.Params.Output[0].InstanceGuid) { throw 'Lost upstream wire' }
        }
    }
    [void]$setGuard.Invoke($ordered,@('height','Number'))
    Assert-InputOrder 'width,height,depth,lib' 'height'
    if ($source.GetValue($ordered) -notmatch 'height\s*:\s*Number') { throw 'Missing guard in source' }
    if (!$doc.Undo() -or $source.GetValue($ordered) -cne 'width + height + depth') { throw 'Guard undo failed' }
    Assert-InputOrder 'width,height,depth,lib' 'height'
    if (!$doc.Redo() -or $source.GetValue($ordered) -notmatch 'height\s*:\s*Number') { throw 'Guard redo failed' }
    Assert-InputOrder 'width,height,depth,lib' 'height'
    [void]$setGuard.Invoke($ordered,@('height',$null))
    if ($source.GetValue($ordered) -match 'height\s*:') { throw 'Guard not removed' }
    Assert-InputOrder 'width,height,depth,lib' 'height'
    [void]$apply.Invoke($ordered,@('width + height + depth'))
    Edit-Port $ordered $true 'height' 'rise'
    Assert-InputOrder 'width,rise,depth,lib' 'rise'
    if (!$doc.Undo()) { throw 'Inferred rename undo failed' }
    Assert-InputOrder 'width,height,depth,lib' 'height'
    if (!$doc.Redo()) { throw 'Inferred rename redo failed' }
    Assert-InputOrder 'width,rise,depth,lib' 'rise'
    [void]$insert.Invoke($ordered,@($true,1,'code','Text'))
    Assert-InputOrder 'width,code,rise,depth,lib' 'rise'
    $codeId = $ordered.Params.Input[1].InstanceGuid
    Assert-Refused $ordered { $insert.Invoke($ordered,@($true,-1,'bad','0')) } 'position'
    Assert-Refused $ordered { $insert.Invoke($ordered,@($true,5,'bad','0')) } 'position'
    Assert-Refused $ordered { $insert.Invoke($ordered,@($false,2,'bad','0')) } 'position'
    Assert-Refused $ordered { $insert.Invoke($ordered,@($true,0,'width','0')) } 'already exists'
    Assert-Refused $ordered { $setGuard.Invoke($ordered,@('missing','Text')) } 'active input'
    Assert-Refused $ordered { $setGuard.Invoke($ordered,@('lib','Text')) } 'reserved'
    Assert-Refused $ordered { $setGuard.Invoke($ordered,@('rise','Curve, other')) } 'input type'
    if (!$doc.Undo()) { throw 'Indexed input undo failed' }
    Assert-InputOrder 'width,rise,depth,lib' 'rise'
    if (!$doc.Redo() -or $ordered.Params.Input[1].InstanceGuid -ne $codeId) { throw 'Indexed input redo failed' }
    Assert-InputOrder 'width,code,rise,depth,lib' 'rise'
    [void]$insert.Invoke($ordered,@($false,0,'before','width'))
    if (($ordered.Params.Output.NickName -join ',') -cne 'before,R' -or
        $ordered.Params.Output[1].InstanceGuid -ne $resultId -or
        $observer.Params.Input[0].Sources[0].InstanceGuid -ne $resultId) { throw 'Insertion before R changed wire' }
    [void]$insert.Invoke($ordered,@($false,1,'between','rise * 3'))
    if (($ordered.Params.Output.NickName -join ',') -cne 'before,between,R') { throw 'Middle output insertion failed' }
    if (!$doc.Undo() -or ($ordered.Params.Output.NickName -join ',') -cne 'before,R' -or
        !$doc.Redo() -or ($ordered.Params.Output.NickName -join ',') -cne 'before,between,R' -or
        $ordered.Params.Output[2].InstanceGuid -ne $resultId -or
        $observer.Params.Input[0].Sources[0].InstanceGuid -ne $resultId) { throw 'Output insertion undo/redo lost wire' }
    # Verify actual GH routing, including the inner gap beside each label.
    $a = $ordered.Attributes
    $a.Pivot = [Drawing.PointF]::new(1400,700)
    $a.ExpireLayout()
    $a.PerformLayout()
    $center = $a.GetType().GetMethod('SocketCenter',36)
    foreach ($side in $true,$false) {
        $ports = if ($side) { $ordered.Params.Input } else { $ordered.Params.Output }
        $n = $ports.Count - [int]$side
        foreach ($index in 0..$n) {
            $point = $center.Invoke($a,@($side,$index,$false))
            if ($doc.FindAttribute($point,$false) -ne $a) { throw "Insert hit intercepted at $point" }
            if ($index -eq $n) {continue}
            $point = $center.Invoke($a,@($side,$index,$true))
            if ($doc.FindAttribute($point,$false) -ne $a) { throw "Remove hit intercepted at $point" }
            $label = $ports[$index].Attributes
            $rect = $label.Bounds
            $mid = [Drawing.PointF]::new(($rect.Left+$rect.Width/2),($rect.Top+$rect.Height/2))
            if ($doc.FindAttribute($mid,$false) -ne $label) { throw "Label hit intercepted at $mid" }
        }
    }
    $history = [GH_IO.Serialization.GH_Archive]::new()
    $restored = [Slg.BlockComponent]::new()
    $restored.CreateAttributes()
    if (!$history.AppendObject($ordered,'Block') -or !$history.ExtractObject($restored,'Block') -or
        $source.GetValue($restored) -cne $source.GetValue($ordered) -or
        $source.GetValue($restored) -notmatch 'code\s*:\s*Text' -or !$trees.GetValue($restored).Contains('rise') -or
        ($restored.Params.Input.InstanceGuid -join ',') -ne ($ordered.Params.Input.InstanceGuid -join ',') -or
        ($restored.Params.Output.InstanceGuid -join ',') -ne ($ordered.Params.Output.InstanceGuid -join ',')) {
        throw 'Archive changed inserted sockets, guards or order'
    }
    $doc.Enabled = $true
    $doc.NewSolution($true)
    if ($observer.Params.Output[0].VolatileData.get_Branch(0)[0].Value -ne 126 -or
        $ordered.Params.Output[1].VolatileData.get_Branch(0)[0].Value -ne 63) { throw 'Live indexed graph failed' }
    $doc.Enabled = $false
    Write-Output 'Native indexed socket insertion and guard editing preserved implicit order, identities, tree flags and wires.'

    $spare = New-PortBlock 'in { spare }; out { saved: 1 }'
    $spare.Params.Input[0].SetPersistentData([Grasshopper.Kernel.Types.GH_Number]::new(9))
    $consumer = New-PortBlock 'data'
    $consumer.Params.Input[0].AddSource($spare.Params.Output[0])
    [void]$apply.Invoke($spare,@('2'))
    Assert-Blocked $spare $true 'spare' $null 'stored data'
    Assert-Refused $spare { $setGuard.Invoke($spare,@('spare','Number')) } 'active input'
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
        Assert-Refused $block { $insert.Invoke($block,@($false,0,'firstResult','1')) } 'draft'
        Assert-Refused $block { $setGuard.Invoke($block,@('span','Text')) } 'draft'
        $type.GetField('inline',36).GetValue($block).Finish.Invoke($false)
    } finally { $canvas.Document = $null; $canvas.Dispose() }
    Write-Output 'Native socket commands passed live solving, undo/redo, Tree access, archive, draft and disconnection safeguards.'
} finally { $doc.Dispose() }
