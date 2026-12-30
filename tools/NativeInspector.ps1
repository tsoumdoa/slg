# Real RhinoCore + GH_Document, with no visible Windows menu or top-level form.
$ErrorActionPreference='Stop'
$doc=[Grasshopper.Kernel.GH_Document]::new()
$other=[Grasshopper.Kernel.GH_Document]::new()
$canvas=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    $doc.Enabled=$false
    $other.Enabled=$false
    $canvas.Size=[Drawing.Size]::new(1100,750)
    $block=[Slg.BlockComponent]::new()
    $block.CreateAttributes()
    $block.Attributes.Pivot=[Drawing.PointF]::new(320,220)
    $type=$block.GetType()
    $source=$type.GetField('source',36)
    $initial="in { width: Number }`nout { twice: width * 2 }"
    [void]$type.GetMethod('ApplySource',36).Invoke($block,@($initial))
    if (!$doc.AddObject($block,$false)) { throw 'No test block' }
    $canvas.Document=$doc
    $canvas.Viewport.set_Zoom($false,1.5)
    $canvas.Viewport.ComputeProjection()
    $a=$block.Attributes
    $a.PerformLayout()
    $id=$block.Params.Input[0].InstanceGuid
    $box=$a.Bounds
    function Get-Inspector {
        $children=@($canvas.Controls | Where-Object { $_.GetType().Name -eq 'SocketInspector' })
        if ($children.Count -ne 1) { throw "Expected one canvas inspector, got $($children.Count)" }
        return $children[0]
    }
    foreach ($i in 0..24) {
        $p=$block.Params.Input[0].Attributes.Bounds
        $pt=[Drawing.PointF]::new(($p.X+$p.Width/2),($p.Y+$p.Height/2))
        $mouse=[Grasshopper.GUI.GH_CanvasMouseEvent]::new([Drawing.Point]::Round($canvas.Viewport.ProjectPoint($pt)),
            $pt,[Windows.Forms.MouseButtons]::Right,1,0)
        $route=$doc.FindAttribute($pt,$false)
        [void]$route.RespondToMouseUp($canvas,$mouse)
        [Windows.Forms.Application]::DoEvents()
        $control=Get-Inspector
        if ($control -is [Windows.Forms.Form] -or $control -is [Windows.Forms.ToolStrip]) {throw 'Stock popup returned'}
        $canvas.Document=$other
        [Windows.Forms.Application]::DoEvents()
        if (!$control.IsDisposed -or $canvas.Controls.Contains($control)) { throw 'Document switch left stale socket controls' }
        $canvas.Document=$doc
        $a.PerformLayout()
        if ($source.GetValue($block) -cne $initial -or $a.Bounds -ne $box -or $id -ne $block.Params.Input[0].InstanceGuid) {
            throw 'Dismissal changed source, layout or socket identity'
        }
    }
    Write-Output '25 native right-click and document-switch cycles passed.'
} finally {
    $canvas.Document=$null
    $canvas.Dispose()
    $other.Dispose()
    $doc.Dispose()
}
