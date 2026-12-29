# Exercise the editor and the language service together without showing a window.
. "$PSScriptRoot/SolverSmoke.ps1"
function Invoke-EditorMethod($editor, [string]$method, [object[]]$arguments = @()) {
    $editor.GetType().GetMethod($method,36).Invoke($editor, $arguments)
}
$first = New-SolverBlock 'rec(2, 4)'
$second = New-SolverBlock "out { middle: frame.centerr }"
$second.Params.Input[0].AddSource($first.Params.Output[0])
[void](Invoke-Solver $first)
[void](Invoke-Solver $second -expectedError "Did you mean '.center'?")
$editor = Invoke-EditorMethod $second 'CreateEditor'
try {
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.Controls | Where-Object { $_ -is [Windows.Forms.ListBox] }
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::F8))
    if ($code.SelectionStart -ne $code.Text.IndexOf('centerr')) { throw 'F8 missed the last solve error' }
    $code.Select($code.Text.IndexOf('centerr') + 3, 0)
    Invoke-EditorMethod $editor 'Suggest' @($true)
    if ($list.Items[0] -notmatch '^center ') { throw 'Missing center suggestion' }
    Invoke-EditorMethod $editor 'AcceptChoice'
    if ($code.Text -cne 'out { middle: frame.center }') { throw 'Completion left a suffix' }
    $code.Text = 'frame.'
    $code.Select($code.TextLength, 0)
    Invoke-EditorMethod $editor 'Suggest' @($true)
    if (!($list.Items -match '^corners ') -or ($list.Items -match '^radius ')) { throw 'Receiver hints' }
    $code.Text = 'frame |> move(z) |> point_at(0.5)'
    $original = $code.Text
    $code.Select($original.IndexOf('point_at'), 8)
    Invoke-EditorMethod $editor 'FormatCode'
    if ($code.SelectedText -cne 'point_at' -or $code.Text -cne "frame`n  |> move(z)`n  |> point_at(0.5)") {
        throw 'Formatting lost the selection or indentation'
    }
    $code.Undo()
    if ($code.Text -cne $original) { throw 'Formatting not undoable' }
    Write-Output 'Editor passed runtime diagnostic jump, completion, typed properties, formatting and undo'
} finally { $editor.Dispose() }
