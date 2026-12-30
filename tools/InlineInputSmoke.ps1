# Real inline RichEdit, selection and row cache. No global keyboard or clipboard access.
. "$PSScriptRoot/EditorSmoke.ps1"
$block = New-SolverBlock "// Example`nwidth = 1234`ndepth = 56`nheight = 78`nwidth + depth + height"
$modal = Invoke-EditorMethod $block 'CreateEditor'
try {
    $modal.TopLevel = $false
    $modal.Show()
    $code = $modal.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $status = $modal.GetType().GetField('status',36).GetValue($modal)
    $header = $modal.GetType().GetField('header',36).GetValue($modal)
    $list = $modal.GetType().GetField('choices',36).GetValue($modal)
    $buttons = @($modal.Controls | Where-Object { $_ -is [Windows.Forms.Button] } | Sort-Object TabIndex)
    if ($code.AcceptsTab -or $code.ScrollBars -ne 'Both' -or $buttons.Count -ne 3 -or
        ($buttons.TabIndex -join ',') -ne '1,2,3' -or ($buttons.TabStop -contains $false)) { throw 'Modal navigation' }
    foreach ($dpi in 96,144,192,96) {
        $modal.ClientSize = [Drawing.Size]::new(490 * $dpi / 96, 270 * $dpi / 96)
        Invoke-EditorMethod $modal 'ScaleModal' @($dpi)
        if (!$header.Visible -or !$header.Text -or !$status.AccessibleName -or !$header.AccessibleName -or
            $status.Bottom -gt $header.Top -or $header.Bottom -gt $code.Top -or
            $header.Bottom -ne [Math]::Round(49 * $dpi / 96) -or $list.ItemHeight -lt $list.Font.Height -or
            $buttons[0].Font.Size -ne [Math]::Round(13 * $dpi / 96)) { throw "Modal toolbar scaling at $dpi" }
    }
} finally { $modal.Dispose() }
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
$canvas.Size = [Drawing.Size]::new(900,600)
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.FormBorderStyle = 'None'
    $editor.MinimumSize = [Drawing.Size]::Empty
    $editor.AutoScaleMode = 'None'
    Invoke-EditorMethod $editor 'PrepareInline'
    $canvas.Controls.Add($editor)
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    Invoke-EditorMethod $editor 'SetGrid' @(2, 28, [single]6, 0)
    $editor.Show()
    function Read-InlineProperty($name) { $editor.GetType().GetProperty($name,36).GetValue($editor) }
    foreach ($zoom in 1.0, 2.0, 0.5, 3.0, 2.0) {
        $bounds = [Drawing.Rectangle]::new(12, 20, [int](220 * $zoom), [int](42 * $zoom))
        Invoke-EditorMethod $editor 'AnchorToCode' @($bounds, $zoom)
    }
    if (!$code.AcceptsTab -or $code.ScrollBars -ne 'None') { throw 'Inline scrollbars or tab handling' }
    $tip = $editor.GetType().GetField('canvasTip',36)
    Invoke-EditorMethod $editor 'SetGrid' @(6, 28, [single]6, 0)
    foreach ($point in @([Drawing.PointF]::new(32, 75), [Drawing.PointF]::new(215, 55))) {
        Invoke-EditorMethod $editor 'CanvasHover' @([Drawing.PointF]::new(32, 55), [Drawing.Point]::Empty)
        if ($tip.GetValue($editor) -notmatch 'width') { throw 'Hover missed a valid token' }
        Invoke-EditorMethod $editor 'CanvasHover' @($point, [Drawing.Point]::Empty)
        if ($tip.GetValue($editor)) { throw "Stale hover at $point" }
    }
    Invoke-EditorMethod $editor 'SetGrid' @(2, 28, [single]6, 0)
    $step = $code.GetPositionFromCharIndex($code.GetFirstCharIndexFromLine(2)).Y - $code.GetPositionFromCharIndex(0).Y
    if ($step -ne 60) { throw "Bad inline spacing after zoom: $step" }
    if ((Read-InlineProperty 'Dirty') -or !(Read-InlineProperty 'CanScrollRows')) { throw 'Wrong initial draft state' }
    $command = $code.GetType().GetMethod('ProcessCmdKey', 36)
    foreach ($key in 'B', 'I', 'U', 'D2') {
        $msg = [Windows.Forms.Message]::new()
        if (!$command.Invoke($code, @($msg, ([Windows.Forms.Keys]::Control -bor [Windows.Forms.Keys]$key)))) {
            throw "RichEdit formatting shortcut still enabled: $key"
        }
    }
    $code.Select(8,0)
    Invoke-EditorMethod $editor 'CanvasSelect' @([Drawing.PointF]::new(43.2, 9), $true, $false)
    if ($code.SelectionStart -ne 2 -or $code.SelectionLength -ne 6) { throw 'Shift-click ignored keyboard caret' }
    # Send Shift+Right to this hidden RichEdit only, restoring the calling
    # thread's keyboard state even on failure.
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SelectionProbe {
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, int msg, IntPtr key, IntPtr flags);
    public static void ShiftRight(IntPtr handle) {
        var original = new byte[256];
        var keys = new byte[256];
        keys[0x10] = keys[0xa0] = 0x80;
        if (!GetKeyboardState(original) || !SetKeyboardState(keys)) throw new InvalidOperationException();
        try { SendMessageW(handle, 0x100, (IntPtr)0x27, (IntPtr)1); }
        finally { SetKeyboardState(original); }
    }
}
'@
    [SelectionProbe]::ShiftRight($code.Handle)
    if ($code.SelectionStart -ne 3 -or $code.SelectionLength -ne 5) { throw 'Shift+Right extended the wrong end of the backward drag' }
    $code.Select($code.TextLength,0)
    if ((Read-InlineProperty 'FirstRow') -ne 2) { throw 'Caret did not follow keyboard edit' }
    Invoke-EditorMethod $editor 'CanvasSelect' @([Drawing.PointF]::new(30, -9), $true, $false)
    if ((Read-InlineProperty 'FirstRow') -ne 1) { throw 'Upward drag followed the wrong endpoint' }
    $previous = Invoke-EditorMethod $editor 'RowText' @(1)
    $code.Select(8,4)
    $code.SelectedText = "`t789"
    if (!(Read-InlineProperty 'Dirty') -or (Invoke-EditorMethod $editor 'RowText' @(0)) -cne 'width =     789') {
        throw 'Stale inline row after edit'
    }
    if (![object]::ReferenceEquals($previous,(Invoke-EditorMethod $editor 'RowText' @(1)))) { throw 'Untouched row reallocated' }
    if ($null -ne $code.GetType().GetField('highlighted',36).GetValue($code)) { throw 'Invisible syntax formatting' }
    $code.Undo()
    if ((Read-InlineProperty 'Dirty') -or (Invoke-EditorMethod $editor 'RowText' @(0)) -cne 'width = 1234') { throw 'Undo lost original draft' }
    $code.Select(0,0)
    $code.SelectedText = "`n"
    if ((Read-InlineProperty 'RowTotal') -ne 5 -or (Invoke-EditorMethod $editor 'RowText' @(1)) -cne 'width = 1234') {
        throw 'Row insertion did not shift offsets'
    }
    $code.Undo()
    if ((Read-InlineProperty 'RowTotal') -ne 4 -or (Read-InlineProperty 'Dirty')) { throw 'Bad row state after undo' }
    Invoke-EditorMethod $editor 'AnchorToCode' @([Drawing.Rectangle]::new(800,550,440,84), 2.0)
    $code.Select($code.TextLength,0)
    if ((Read-InlineProperty 'FirstRow') -ne 3 -or (Read-InlineProperty 'FirstColumn') -lt 20) {
        throw 'Caret left the canvas at the bottom right edge'
    }
    # A four-line panel fits only one row above the bottom edge at this zoom.
    Invoke-EditorMethod $editor 'SetGrid' @(4, 28, [single]6, 0)
    if (!(Read-InlineProperty 'CanScrollRows')) { throw 'Clipped rows cannot be reached by wheel' }
    Invoke-EditorMethod $editor 'ScrollRows' @(3)
    if ((Read-InlineProperty 'FirstRow') -ne 3) { throw 'Scrolling down at EOF jumped up' }
    Invoke-EditorMethod $editor 'ScrollRows' @(-3)
    if (Read-InlineProperty 'FirstRow') { throw 'Wheel could not reach the first row' }
    Invoke-EditorMethod $editor 'ScrollRows' @(3)
    if ((Read-InlineProperty 'FirstRow') -ne 3) { throw 'Wheel could not reach the last row' }
    $code.Text = '1'
    $code.SelectAll()
    $code.SelectedText = '123456789'
    $code.Undo()
    if ($code.Text -cne '1' -or (Read-InlineProperty 'FirstColumn')) { throw 'Undo hid the restored line' }
    Write-Output 'Inline spacing, shift-click, upward selection, draft cache and undo passed'
} finally { $editor.Dispose(); $canvas.Dispose() }
