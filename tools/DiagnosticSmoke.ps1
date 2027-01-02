# Exercise the shared inline/dialog code control in a fresh PowerShell 7 process.
. "$PSScriptRoot/EditorSmoke.ps1"
$block = New-SolverBlock "frame = rec(2, 3)`nframe.centerr"
Invoke-Solver $block -expectedError "Did you mean '.center'?" | Out-Null
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $header = $editor.GetType().GetField('header',36).GetValue($editor)
    function Assert-DiagnosticMarker([int]$start, [int]$length) {
        $a = $code.GetType().GetProperty('MarkerStart',36).GetValue($code)
        $n = $code.GetType().GetProperty('MarkerLength',36).GetValue($code)
        if ($a -ne $start -or $n -ne $length) { throw "Marker $a + $n instead of $start + $length" }
    }
    Assert-DiagnosticMarker $code.Text.IndexOf('centerr') 7
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::F8))
    if ($code.SelectedText -cne 'centerr') { throw 'F8 did not select the complete token' }
    $code.SelectedText = 'center'
    Assert-DiagnosticMarker -1 0
    $code.Undo()
    if (!$code.Text.EndsWith('centerr')) { throw 'Marker changes interfered with undo' }
    $code.Text = "x = 1`npoint(x, 25px)"
    Assert-DiagnosticMarker $code.Text.IndexOf('25px') 4
    if ($header.Text -notmatch 'mm, cm') { throw 'Missing units fix' }
    $code.Select(0,0)
    $img = [Drawing.Bitmap]::new($code.Width,$code.Height)
    try {
        $code.DrawToBitmap($img, [Drawing.Rectangle]::new([Drawing.Point]::Empty, $img.Size))
        $pos = $code.GetPositionFromCharIndex($code.Text.IndexOf('25px'))
        $count = 0
        for ($x = $pos.X; $x -lt $pos.X + 30; $x++) {
            for ($y = $pos.Y + $code.Font.Height - 5; $y -lt $pos.Y + $code.Font.Height; $y++) {
                $pixel = $img.GetPixel($x,$y)
                if ($pixel.R -gt 140 -and $pixel.R -gt $pixel.G + 45) { $count++ }
            }
        }
        if ($count -lt 12) { throw "Missing painted underline ($count pixels)" }
    } finally { $img.Dispose() }
    $code.Text = 'point(0,'
    Assert-DiagnosticMarker $code.TextLength 0
    $code.Text = 'point(0,1)'
    Assert-DiagnosticMarker -1 0
    Invoke-EditorMethod $editor 'ReportError' @('lib: Line 1, column 3: Bad module.')
    Assert-DiagnosticMarker -1 0
    if ($header.Text -notmatch 'Panel') { throw 'Library error pointed to the block' }
    Write-Output 'Editor diagnostic marker, token jump, paint, undo, stale marker removal and lib distinction passed'
} finally { $editor.Dispose() }
