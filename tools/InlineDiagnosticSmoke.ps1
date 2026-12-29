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
        $editor.Finish.Invoke($false)
    }
    $b=New-SolverBlock 'width'
    $b.Params.Input[0].AddSource($first.Params.Output[0])
    Invoke-EditorMethod $b 'ApplySource' @('1')
    Invoke-Solver $b | Out-Null
    if ($b.GetType().GetField('warningCaption',36).GetValue($b) -notmatch 'width' -or
        !(Invoke-EditorMethod $b 'IsUnused' @($b.Params.Input[0]))) {throw 'Unused port warning missing'}
    Write-Output 'Inline runtime markers, zoom, F8, interrupted draft recovery and unused wire warnings passed'
} finally { $canvas.Dispose() }
