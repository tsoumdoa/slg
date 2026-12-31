# Real Grasshopper wire interaction, offscreen canvas and document undo stack.
$ErrorActionPreference='Stop'
$doc=[Grasshopper.Kernel.GH_Document]::new()
$canvas=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
$type=[Slg.BlockComponent]
$source=$type.GetField('source',36)
$apply=$type.GetMethod('ApplySource',36)
function New-DropBlock($text,$x) {
    $b=[Slg.BlockComponent]::new()
    $b.CreateAttributes()
    [void]$apply.Invoke($b,@($text))
    $b.Attributes.Pivot=[Drawing.PointF]::new($x,150)
    if (!$doc.AddObject($b,$false)) { throw 'Cannot add test block' }
    $b.Attributes.PerformLayout()
    return $b
}
try {
    $doc.Enabled=$false
    $canvas.Size=[Drawing.Size]::new(1100,750)
    $up=New-DropBlock 'out { width: 12 }' 125
    $initial='depth * 3'
    $block=New-DropBlock $initial 500
    $canvas.Document=$doc
    $canvas.Viewport.set_Zoom($false,1.25)
    $canvas.Viewport.ComputeProjection()
    $panel=$block.Attributes
    function Make-Mouse($point) {
        [Grasshopper.GUI.GH_CanvasMouseEvent]::new([Drawing.Point]::Round($canvas.Viewport.ProjectPoint($point)),
            $point,[Windows.Forms.MouseButtons]::Left,1,0)
    }
    function Drop-Wire($port,[switch]$cancel) {
        $before=$source.GetValue($block)
        $panel.PerformLayout()
        $box=$panel.GetType().GetProperty('WireTarget',36).GetValue($panel)
        $end=[Drawing.PointF]::new(($box.Left+$box.Width/2),($box.Top+$box.Height/2))
        $start=Make-Mouse $port.Attributes.OutputGrip
        $mouse=Make-Mouse $end
        $wire=[Grasshopper.GUI.Canvas.Interaction.GH_WireInteraction]::new($canvas,$start,$port)
        $canvas.ActiveInteraction=$wire
        [void]$wire.RespondToMouseMove($canvas,$mouse)
        # Supply the hover point directly so the test never moves the system pointer.
        $dragType=$panel.GetType().GetNestedType('WireDrag',32)
        $drag=[Activator]::CreateInstance($dragType,@($wire))
        if ($dragType.GetField('Source',36).GetValue($drag) -ne $port) { throw 'Wrong wire origin' }
        $arm=$dragType.GetMethod('Arm',36)
        if ($arm.Invoke($drag,@($panel,$block.Params.Input[0].Attributes.InputGrip))) { throw 'Captured an ordinary grip' }
        foreach ($i in 1..2) {
            if (!$arm.Invoke($drag,@($panel,$end))) { throw 'Header did not accept wire' }
            if ($i -eq 1) { $dragType.GetMethod('Detach',36).Invoke($drag,@()) }
        }
        if ($source.GetValue($block) -cne $before) { throw 'Hover modified the block' }
        if ($cancel) {
            $escape=[Windows.Forms.KeyEventArgs]::new([Windows.Forms.Keys]::Escape)
            $canvas.GetType().GetMethod('OnKeyDown',36).Invoke($canvas,@($escape))
        }
        $release=[Windows.Forms.MouseEventArgs]::new('Left',1,$mouse.ControlX,$mouse.ControlY,0)
        $canvas.GetType().GetMethod('OnMouseUp',36).Invoke($canvas,@($release))
        if ($cancel -and $source.GetValue($block) -cne $before) { throw 'Escape created an input' }
    }
    $width=$up.Params.Output[0]
    Drop-Wire $width -cancel
    Drop-Wire $width
    if ($canvas.ActiveInteraction -or ($block.Params.Input.NickName -join ',') -cne 'depth,width,lib' -or
        $block.Params.Input[1].Sources[0] -ne $width -or $source.GetValue($block) -notmatch 'depth, width: Number') {
        throw "Wire drop failed: $($source.GetValue($block))"
    }
    if (!$doc.Undo() -or $source.GetValue($block) -cne $initial -or $width.Recipients.Count) { throw 'Wire undo failed' }
    if (!$doc.Redo() -or $block.Params.Input[1].Sources[0] -ne $width) { throw 'Wire redo failed' }

    $slider=[Grasshopper.Kernel.Special.GH_NumberSlider]::new()
    $slider.CreateAttributes()
    $slider.NickName='Wall Height'
    $slider.Attributes.Pivot=[Drawing.PointF]::new(50,350)
    if (!$doc.AddObject($slider,$false)) { throw 'No slider' }
    $slider.Attributes.PerformLayout()
    Drop-Wire $slider
    if ($block.Params.Input[2].Sources[0] -ne $slider -or $source.GetValue($block) -notmatch 'Wall_Height: Number') {
        throw 'Slider name, wire or type was lost'
    }
    $add=$type.GetMethod('AddWireInput',36)
    Drop-Wire $slider
    if ($block.Params.Input[3].NickName -cne 'Wall_Height_2') { throw 'Duplicate name was not disambiguated' }
    $mixed=[Grasshopper.Kernel.Parameters.Param_GenericObject]::new()
    $mixed.NickName='lib'
    $path=[Grasshopper.Kernel.Data.GH_Path]::new(2)
    [void]$mixed.AddVolatileData($path,0,[Grasshopper.Kernel.Types.GH_Number]::new(1))
    [void]$mixed.AddVolatileData($path,1,[Grasshopper.Kernel.Types.GH_String]::new('abc'))
    $add.Invoke($block,@($canvas,$mixed))
    if ($source.GetValue($block) -notmatch 'lib_2\s*}' -or $block.Params.Input[-1].NickName -cne 'lib') {
        throw 'Mixed data guessed a guard or replaced lib'
    }
    Write-Output 'Wire drag, release, undo/redo, slider naming and mixed data passed.'
} finally {
    $canvas.Document=$null
    $canvas.Dispose()
    $doc.Dispose()
}
