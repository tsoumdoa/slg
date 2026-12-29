# Automatic completion should preserve the name the user is writing.
. "$PSScriptRoot/EditorSmoke.ps1"
$block = New-SolverBlock 'radius * 2'
$block.Params.Input[0].AddSource((New-SolverBlock '5').Params.Output[0])
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.Show()
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.Controls | Where-Object { $_ -is [Windows.Forms.ListBox] }
    function Show-Auto($text) {
        $code.Text = $text
        $code.Select($code.TextLength, 0)
        Invoke-EditorMethod $editor 'Suggest' @($false)
    }
    foreach ($text in '2 * rad', "count = 5`nco", "f = (radius: Number) -> {`n  rad", "in { radius: Number }`nrad") {
        Show-Auto $text
        if (!$list.Visible -or $list.SelectedIndex -lt 0) { throw "No automatic name at $text" }
        $expected = if ($text.EndsWith('co')) { $text + 'unt' } else { $text + 'ius' }
        [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
        if ($code.Text -cne $expected) { throw "Expected $expected but got $($code.Text)" }
    }
    foreach ($text in 'in { rad','out { result: 1, rad') {
        Show-Auto $text
        if ($list.Visible) { throw "Call suggested in a declaration at $text" }
    }
    $assignment = "double = n -> n * 2`ng = double"
    Show-Auto $assignment
    if ($list.SelectedIndex -ge 0 -or (Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter)) -or
        $code.Text -cne $assignment) { throw 'A function-valued assignment became a call' }
    Invoke-EditorMethod $editor 'Suggest' @($true)
    if (!$list.Visible -or $list.SelectedIndex -lt 0) { throw 'Explicit user-function completion was disabled' }
    Write-Output 'Local and wired names, declarations and first-class function assignments passed'
} finally { $editor.Dispose() }
