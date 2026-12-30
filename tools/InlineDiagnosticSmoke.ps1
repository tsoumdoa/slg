. "$PSScriptRoot/EditorSmoke.ps1"
$canvas=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    $canvas.Size=[Drawing.Size]::new(900,600)
    foreach($title in '',"// Frame`n") {
        $block=New-SolverBlock ($title+"frame = rec(2,3)`nframe.centerr")
        Invoke-Solver $block -expectedError 'centerr' | Out-Null
        $attr=$block.Attributes
        $attr.Pivot=[Drawing.PointF]::new(200,150)
        $attr.PerformLayout()
        $body=$attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
        Invoke-EditorMethod $block 'EditInline' @($canvas,[Drawing.PointF]::new(($body.Left+31),($body.Top+7)))
        $editor=$canvas.Controls | Where-Object {$_.GetType().Name -eq 'BlockEditor'}
        $code=$editor.Controls | Where-Object {$_ -is [Windows.Forms.RichTextBox]}
        $hint=$editor.GetType().GetProperty('HeaderHint',36)
        $line=if ($title){3}else{2}
        if ($hint.GetValue($editor) -notmatch "Line $line,") {throw "Lost saved error $($hint.GetValue($editor))"}
        $canvas.Viewport.set_Zoom($false,1.5)
        $canvas.Viewport.ComputeProjection()
        [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::F8))
        if ($code.SelectedText -cne 'centerr') {throw 'Lost F8 after inline entry and zoom'}
        $code.SelectedText='center'
        if ($editor.GetType().GetProperty('HasError',36).GetValue($editor) -or $hint.GetValue($editor) -match 'centerr') {throw 'Stale error'}
        Invoke-EditorMethod $block 'InterruptEditor'
        if (!$editor.IsDisposed) {throw 'Orphaned inline editor'}
        $attr.PerformLayout()
        Invoke-EditorMethod $block 'EditInline' @($canvas,$body.Location)
        $editor=$canvas.Controls | Where-Object {$_.GetType().Name -eq 'BlockEditor'}
        if (!$editor.Source.EndsWith('.center') -or !$editor.GetType().GetProperty('Dirty',36).GetValue($editor)) {throw 'Interrupted draft lost'}
        # A second interruption after an external edit must not silently adopt
        # the changed block as the baseline of the old draft.
        Invoke-EditorMethod $block 'ApplySource' @("// Revised`n2")
        Invoke-EditorMethod $editor 'ApplyCode'
        if ($editor.IsDisposed -or $hint.GetValue($editor) -notmatch 'Block changed') {throw 'Missing source conflict'}
        Invoke-EditorMethod $block 'InterruptEditor'
        $attr.PerformLayout()
        Invoke-EditorMethod $block 'EditInline' @($canvas,$body.Location)
        $editor=$canvas.Controls | Where-Object {$_.GetType().Name -eq 'BlockEditor'}
        if ($editor.Source -cne '2' -or $editor.GetType().GetProperty('Dirty',36).GetValue($editor)) {throw 'Stale draft rebased after source conflict'}
        $editor.Finish.Invoke($false)
    }
    # A selection containing just a newline must paint a cell after the
    # text. Compare to the same background pixel without a selection.
    $block=New-SolverBlock "a = 1`na"
    $attr=$block.Attributes
    $attr.Pivot=[Drawing.PointF]::new(200,150)
    $attr.PerformLayout()
    $body=$attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
    Invoke-EditorMethod $block 'EditInline' @($canvas,$body.Location)
    $editor=$canvas.Controls | Where-Object {$_.GetType().Name -eq 'BlockEditor'}
    $code=$editor.Controls | Where-Object {$_ -is [Windows.Forms.RichTextBox]}
    $bitmap=[Drawing.Bitmap]::new(120,45)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.TranslateTransform(-$body.Left,-$body.Top)
        $colors=foreach ($length in 0,1) {
            $code.Select(5,$length)
            Invoke-EditorMethod $attr 'Render' @($canvas,$graphics,[Grasshopper.GUI.Canvas.GH_CanvasChannel]::Objects)
            $bitmap.GetPixel(66,12).ToArgb()
        }
        if ($colors[0] -eq $colors[1]) {throw 'Invisible newline selection'}
    } finally { $graphics.Dispose(); $bitmap.Dispose(); $editor.Dispose() }
    $b=New-SolverBlock 'width'
    $b.Params.Input[0].AddSource($first.Params.Output[0])
    Invoke-EditorMethod $b 'ApplySource' @('1')
    Invoke-Solver $b | Out-Null
    if ($b.GetType().GetField('warningCaption',36).GetValue($b) -notmatch 'width' -or
        !(Invoke-EditorMethod $b 'IsUnused' @($b.Params.Input[0]))) {throw 'Unused port warning missing'}
    Write-Output 'Inline runtime markers, zoom, F8, interrupted draft recovery and unused wire warnings passed'
} finally { $canvas.Dispose() }
