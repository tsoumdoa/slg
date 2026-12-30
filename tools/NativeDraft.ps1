# A real GH document change must not rebase the interrupted draft over Undo.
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
    $apply=$type.GetMethod('ApplySource',36)
    $source=$type.GetField('source',36)
    [void]$apply.Invoke($block,@('1'))
    if (!$doc.AddObject($block,$false)) { throw 'No test block' }
    $canvas.Document=$doc
    function Open-Draft {
        $block.Attributes.PerformLayout()
        [void]$type.GetMethod('EditFromKeyboard',36).Invoke($block,@($canvas))
        return $type.GetField('inline',36).GetValue($block)
    }
    $editor=Open-Draft
    $code=$editor.GetType().GetField('code',36).GetValue($editor)
    $code.Text='2'
    $editor.Finish.Invoke($true)
    if ($source.GetValue($block) -cne '2') { throw 'Run did not update source' }
    $editor=Open-Draft
    $code=$editor.GetType().GetField('code',36).GetValue($editor)
    $code.Text='3'
    $canvas.Document=$other
    if (!$editor.IsDisposed) { throw 'Document change retained the editor' }
    $canvas.Document=$doc
    $editor=Open-Draft
    if ($editor.Source -cne '3') { throw 'Lost the unchanged-source draft' }
    if (!$doc.Undo() -or $source.GetValue($block) -cne '1') { throw 'Document undo failed' }
    if (!$editor.IsDisposed) {
        [void]$editor.GetType().GetMethod('ApplyCode',36).Invoke($editor,@())
        if ($source.GetValue($block) -cne '1' -or $editor.IsDisposed) { throw 'Run ignored a source conflict' }
    }
    $canvas.Document=$other
    $canvas.Document=$doc
    $editor=Open-Draft
    if ($editor.Source -cne '1') { throw 'Stale draft was rebased after document change' }
    $editor.Finish.Invoke($false)
    if (!$doc.Redo() -or $source.GetValue($block) -cne '2') { throw 'Document redo failed' }
    Write-Output 'Native document switch, valid draft recovery, stale draft rejection and undo/redo passed.'
} finally {
    $canvas.Document=$null
    $canvas.Dispose()
    $other.Dispose()
    $doc.Dispose()
}
