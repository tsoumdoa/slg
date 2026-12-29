# Verify the real RichEdit control without displaying a window.
. "$PSScriptRoot/SolverSmoke.ps1"
$block = New-SolverBlock '1'
$box = [Activator]::CreateInstance($block.GetType().Assembly.GetType('Slg.DiagnosticTextBox'), $true)
try {
    $box.ForeColor = [Drawing.Color]::FromArgb(239, 234, 221)
    $source = "abc`n  |> fn(50mm) // hi"
    $box.Text = $source
    [void]$box.Handle
    function Assert-TokenColor([int]$index, [int]$r, [int]$g, [int]$b) {
        $box.Select($index, 1)
        if ($box.SelectionColor.ToArgb() -ne [Drawing.Color]::FromArgb($r, $g, $b).ToArgb()) {
            throw "Unexpected color at $index on $($box.SelectedText)"
        }
    }
    Assert-TokenColor 1 239 234 221
    Assert-TokenColor 6 184 208 148
    Assert-TokenColor 9 184 208 148
    Assert-TokenColor 13 236 186 119
    Assert-TokenColor 20 161 157 145
    if ($box.CanUndo) { throw 'Initial highlighting created undo history' }
    $box.Select(12, 4)
    $box.SelectedText = 'abc'
    if ($box.SelectionStart -ne 15 -or $box.SelectionLength) { throw 'Caret moved' }
    Assert-TokenColor 13 239 234 221
    $box.Undo()
    if ($box.Text -cne $source) { throw 'Highlight swallowed undo' }
    Assert-TokenColor 13 236 186 119
    $box.Redo()
    Assert-TokenColor 13 239 234 221
    Write-Output 'Syntax colors, caret, undo and redo passed'
} finally { $box.Dispose() }
