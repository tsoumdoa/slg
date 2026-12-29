# Verify inline type feedback on real controls, without opening the editor window.
. "$PSScriptRoot/EditorSmoke.ps1"
$upstream = New-SolverBlock 'rec(5, 10)'
$block = New-SolverBlock "pads = frame.corners |> map(p -> circle(p, 1))`nout { centers: pads.center }"
$block.Params.Input[0].AddSource($upstream.Params.Output[0])
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $status = $editor.GetType().GetField('status',36).GetValue($editor)
    [void]$code.Handle
    foreach ($check in 'frame Rectangle', 'pads List<Circle>', 'corners List<Point>', 'circle Circle', 'centers List<Point>') {
        $name, $type = $check.Split(' ')
        $code.Select(($code.Text.IndexOf($name) + 1), 0)
        Invoke-EditorMethod $editor 'ShowHint'
        if (!$status.Text.Contains("$name  →  $type")) { throw "Expected $check at caret, got $($status.Text)" }
        if ((Invoke-EditorMethod $editor 'ReferenceToken') -cne $name) { throw "F1 lookup missed $name" }
    }
    $mouse = $code.GetType().GetMethod('OnMouseMove',36)
    $tip = $editor.GetType().GetField('hover',36).GetValue($editor)
    $point = $code.GetPositionFromCharIndex($code.Text.IndexOf('frame') + 1)
    $mouse.Invoke($code, @([Windows.Forms.MouseEventArgs]::new(0, 0, $point.X, $point.Y + 2, 0)))
    if ($tip.GetToolTip($code) -cne 'frame  →  Rectangle') { throw 'Missing hover detail' }
    $mouse.Invoke($code, @([Windows.Forms.MouseEventArgs]::new(0, 0, 1, 200, 0)))
    if ($tip.GetToolTip($code)) { throw 'Stale tooltip in blank space' }
    if ($upstream.Params.Output[0].VolatileDataCount) { throw 'Type hints caused a solve' }
    $editor.GetType().GetMethod('ReportError',36).Invoke($editor, @('Line 1, column 1: trouble'))
    if (!$status.Text.Contains('trouble')) { throw 'Type hint hid a diagnostic' }
    $code.Text = 'frame.'
    if ($editor.GetType().GetField('typeHints',36).GetValue($editor).Length -ne 0) { throw 'Stale type hints' }
    Write-Output 'Hover and caret type feedback, F1 lookup, unsolved wire hints and diagnostic priority passed'
} finally { $editor.Dispose() }
