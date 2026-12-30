# Offscreen menu and geometry-parameter checks. -Native additionally needs an
# initialized RhinoCore and Grasshopper host for a real GH_Document undo stack.
param(
    [string]$Rhino='C:/Program Files/Rhino 8',
    [string]$Bin="$PSScriptRoot/../Grasshopper/bin/Release/net8.0",
    [switch]$Native
)
$ErrorActionPreference='Stop'
$gh="$Rhino/Plug-ins/Grasshopper"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$Rhino/System/Eto.dll", "$gh/GH_IO.dll",
         "$gh/Grasshopper.dll", "$Bin/Slg.Core.dll", "$Bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
$type=[Slg.BlockComponent]
$menuMethod=$type.GetMethod('AppendUtilities',36)
$apply=$type.GetMethod('ApplySource',36)
$source=$type.GetField('source',36)
function Open-TestMenu($block) {
    $menu=[Windows.Forms.ToolStripDropDownMenu]::new()
    [void]$menuMethod.Invoke($block,@($menu))
    return $menu
}
function New-MenuBlock {
    $b=[Slg.BlockComponent]::new()
    $b.CreateAttributes()
    return $b
}
$sample=New-MenuBlock
[void]$apply.Invoke($sample,@('width * 2'))
$rootMenu=[Windows.Forms.ToolStripDropDownMenu]::new()
try {
    [void]$type.GetMethod('AppendAdditionalComponentMenuItems',36).Invoke($sample,@($rootMenu))
    if (($rootMenu.Items.Text -join '|') -cne 'Edit SLG…|Sockets|SLG tools') { throw "Unexpected root menu $($rootMenu.Items.Text)" }
    $tree=$rootMenu.Items[1].DropDownItems | Where-Object Text -eq 'Tree access'
    if ($tree.DropDownItems[0].Text -ne 'width') { throw 'Missing input in Sockets' }
    if ($rootMenu.Items[2].DropDownItems.Count -ne 5 -or
        $rootMenu.Items[2].DropDownItems.Text -notcontains 'Show solve time') { throw 'Missing panel tools' }
} finally { $rootMenu.Dispose() }
foreach ($i in 0..3) {
    $b=New-MenuBlock
    $m=Open-TestMenu $b
    try {
        if ($m.Items[0].AccessibleName -cne 'Insert example') { throw 'Missing example menu' }
        $initial=$source.GetValue($b)
        $m.Items[0].DropDownItems[$i].PerformClick()
        $script=$source.GetValue($b)
        if ($script -ceq $initial) { throw "Example $i did not apply" }
        $program=[Slg.Script]::Compile($script)
        if ($i -eq 0 -and ($b.Params.Input.NickName -join ',') -cne 'width,depth,lib') { throw 'Slider inputs missing' }
        if ($i -ne 1) {
            $values=[Collections.Generic.Dictionary[string,object]]::new()
            $values['width']=2400.0
            $values['depth']=1200.0
            [void]$program.Run($values,[Slg.Geometry]::Library(1000))
        }
        $m.Items[0].DropDownItems[($i+1)%4].PerformClick()
        if ($source.GetValue($b) -cne $script) { throw 'Stale menu replaced a script' }
    } finally { $m.Dispose() }
}
$b=New-MenuBlock
$recipient=[Grasshopper.Kernel.Parameters.Param_GenericObject]::new()
$recipient.AddSource($b.Params.Output[0])
$m=Open-TestMenu $b
try {
    if ($m.Items.Count -ne 1) { throw 'Wired starter offered destructive replacement' }
} finally { $m.Dispose() }
$recipient.RemoveAllSources()
[void]$apply.Invoke($b,@('out { shape: circle(3), center: origin }'))
$b.Attributes.PerformLayout()
$port=$b.Params.Output[1]
$m=Open-TestMenu $b
try {
    if ($m.Items.Count -ne 1 -or $m.Items[0].AccessibleName -cne 'Show output in Rhino' -or $m.Items[0].Enabled -or
        ($m.Items[0].DropDownItems.Text -join ',') -cne 'shape,center') { throw 'Detached output choices' }
} finally { $m.Dispose() }
$create=$type.GetMethod('CreateViewer',36)
$viewer=$create.Invoke($b,@($port,[Drawing.RectangleF[]]@()))
if ($viewer.Hidden -or !$b.Hidden -or $viewer.NickName -cne 'center' -or
    $viewer.Attributes.Bounds.Left -le $b.Attributes.Bounds.Right -or
    [Math]::Abs($viewer.Attributes.InputGrip.Y-$port.Attributes.OutputGrip.Y) -gt 1) { throw 'Viewer placement or visibility' }
$next=$create.Invoke($b,@($port,[Drawing.RectangleF[]]@($viewer.Attributes.Bounds)))
if ($next.Attributes.Bounds.Top -lt $viewer.Attributes.Bounds.Bottom) { throw 'Viewer overlapped a neighbor' }
$viewer.AddSource($port)
if ($viewer.SourceCount -ne 1 -or ![object]::ReferenceEquals($port, $viewer.Sources[0])) { throw 'Wrong geometry source' }
$viewer.RemoveAllSources()
Write-Output 'Example menus, disabled states, named outputs, geometry wire and obstacle avoidance passed.'
if ($Native) {
    $doc=[Grasshopper.Kernel.GH_Document]::new()
    try {
        $doc.Enabled=$false
        if (!$doc.AddObject($b,$false)) { throw 'Test block not added' }
        $m=Open-TestMenu $b
        try { $m.Items[0].DropDownItems[1].PerformClick() } finally { $m.Dispose() }
        if ($doc.ObjectCount -ne 2 -or $port.Recipients.Count -ne 1 -or $port.Recipients[0].Hidden -or !$b.Hidden) {
            throw 'Geometry parameter or wire missing'
        }
        if (!$doc.Undo() -or $doc.ObjectCount -ne 1 -or $port.Recipients.Count) { throw 'Undo failed' }
        if (!$doc.Redo() -or $doc.ObjectCount -ne 2 -or $port.Recipients.Count -ne 1) { throw 'Redo failed' }
        Write-Output 'Geometry parameter addition, wire and undo/redo passed.'
        $portId=$port.InstanceGuid
        [void]$apply.Invoke($b,@('out { shape: circle(3), pointOut from center: origin }'))
        if (!$doc.Undo() -or $b.Params.Output[1].NickName -cne 'center' -or $b.Params.Output[1].InstanceGuid -ne $portId -or
            $b.Params.Output[1].Recipients.Count -ne 1) { throw 'Rename undo broke the wire' }
        if (!$doc.Redo() -or $b.Params.Output[1].NickName -cne 'pointOut' -or $b.Params.Output[1].InstanceGuid -ne $portId -or
            $b.Params.Output[1].Recipients.Count -ne 1) { throw 'Rename redo broke the wire' }
        Write-Output 'Output rename and downstream wire survived native undo and redo.'
        $canvas=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
        try {
            $canvas.Size=[Drawing.Size]::new(900,600)
            $b.Attributes.PerformLayout()
            $type.GetMethod('EditInline',36).Invoke($b,@($canvas,$b.Attributes.Pivot))
            $editor=$type.GetField('inline',36).GetValue($b)
            if (!$editor) {throw 'Missing editor before delete'}
            [void]$doc.RemoveObject($b,$false)
            if (!$editor.IsDisposed -or $type.GetField('inline',36).GetValue($b)) { throw 'Editor survived removal' }
            Write-Output 'Removing a component dismissed its inline editor.'
        } finally { $canvas.Dispose() }
    } finally { $doc.Dispose() }
}
