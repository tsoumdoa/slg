# Offscreen Grasshopper keyboard routing. This never invokes a document save.
. "$PSScriptRoot/EditorSmoke.ps1"
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    $canvas.Size = [Drawing.Size]::new(850, 500)
    $block = New-SolverBlock ("// Bad frame`n" + ((1..15 | ForEach-Object { "n$_ = $_`n" }) -join '') + "frame = rec(2, 3)`nframe.centerr")
    Invoke-Solver $block -expectedError 'centerr' | Out-Null
    $attr = $block.Attributes
    $attr.Pivot = [Drawing.PointF]::new(240,180)
    $attr.Selected = $true
    $attr.PerformLayout()
    $body = $attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
    $click = [Drawing.PointF]::new(($body.Left + 43), ($body.Top + 7))
    Invoke-EditorMethod $block 'EditInline' @($canvas, $click)
    $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    if ($code.SelectionStart -ne 2 -or $code.SelectionLength) { throw 'Mouse click overridden by saved diagnostic' }
    $editor.Finish.Invoke($false)
    $attr.Selected = $true
    $key = [Windows.Forms.KeyEventArgs]::new([Windows.Forms.Keys]::F2)
    [void]$attr.RespondToKeyDown($canvas,$key)
    $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    if (!$key.Handled -or $code.SelectedText -cne 'centerr' -or !$editor.GetType().GetProperty('FirstRow',36).GetValue($editor)) {
        throw 'F2 did not expose the offscreen runtime error'
    }
    $editor.Finish.Invoke($false)
    foreach ($inline in $true,$false) {
        $one = New-SolverBlock '1'
        $editor = Invoke-EditorMethod $one 'CreateEditor'
        try {
            $editor.TopLevel = $false
            if ($inline) {
                $editor.MinimumSize = [Drawing.Size]::Empty
                $editor.FormBorderStyle = 'None'
                Invoke-EditorMethod $editor 'PrepareInline'
                $canvas.Controls.Add($editor)
                Invoke-EditorMethod $editor 'SetGrid' @(1, 12, [single]6, 0)
                Invoke-EditorMethod $editor 'AnchorToCode' @([Drawing.Rectangle]::new(740, 2, 80, 25), [double]0.5)
            }
            $editor.Show()
            $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
            $code.Select(1,0)
            $code.SelectedText = ' + 2'
            $cmd = $code.GetType().GetMethod('ProcessCmdKey',36)
            $msg = [Windows.Forms.Message]::Create($code.Handle,0x100,[IntPtr]83,[IntPtr]0)
            foreach ($try in 1,2) {
                if (!$cmd.Invoke($code,@($msg,([Windows.Forms.Keys]::Control -bor [Windows.Forms.Keys]::S)))) { throw 'Ctrl+S escaped the editor' }
                $notice = $editor.GetType().GetField('saveNotice',36).GetValue($editor)
                $surface = if ($inline) { $canvas } else { $editor }
                if (!$notice.Visible -or $notice.Text -notmatch 'Draft not saved.*Ctrl\+Enter' -or
                    $notice.Parent -ne $surface -or !$surface.ClientRectangle.Contains($notice.Bounds)) { throw "Clipped warning $($notice.Bounds)" }
                if ($editor.IsDisposed -or $code.Text -cne '1 + 2' -or $one.GetType().GetField('source',36).GetValue($one) -cne '1') {
                    throw 'Ctrl+S closed the editor, applied or lost draft'
                }
                $code.Select($try,0)
                if ($notice.Visible) { throw 'Reminder did not dismiss' }
            }
        } finally { $editor.Dispose() }
        if (!$notice.IsDisposed) { throw 'Leaked save reminder' }
    }
    Write-Output 'F2 follows saved errors, mouse honors clicks and Ctrl+S warns without applying or dropping drafts'
} finally { $canvas.Dispose() }
