# Real RichEdit controls, no live canvas, global keystrokes or clipboard.
. "$PSScriptRoot/EditorSmoke.ps1"
foreach ($inline in $false, $true) {
    $editor = Invoke-EditorMethod (New-SolverBlock '1') 'CreateEditor'
    try {
        $editor.TopLevel = $false
        if ($inline) { Invoke-EditorMethod $editor 'PrepareInline' }
        $editor.Show()
        $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
        $editor.ActiveControl = $code
        $command = $code.GetType().GetMethod('ProcessCmdKey', 36)
        function Test-KeyEdit([Windows.Forms.Keys]$key, $before, $start, $length, $expected) {
            $code.Text = $before
            $code.Select($start, $length)
            $code.ClearUndo()
            $msg = [Windows.Forms.Message]::Create($code.Handle, 0x100, [IntPtr]([int]$key -band 0xffff), [IntPtr]0)
            if (!$command.Invoke($code, @($msg, $key))) { throw "$key ignored" }
            if ($code.Text -cne $expected) { throw "$key returned [$($code.Text)] instead of [$expected]" }
            if ($before -cne $expected) {
                $code.Undo()
                if ($code.Text -cne $before -or $code.CanUndo) { throw "$key is not a single undo" }
                $code.Redo()
                if ($code.Text -cne $expected) { throw "Cannot redo $key" }
            }
        }
        # Ctrl+Shift+Enter forces a newline even while the example is highlighted.
        $code.Text = '  rec'
        $code.Select($code.TextLength, 0)
        $code.ClearUndo()
        $list = $editor.GetType().GetField('choices', 36).GetValue($editor)
        Invoke-EditorMethod $editor 'Suggest' @($false)
        if (!$list.Visible) { throw 'Missing automatic suggestions' }
        $msg = [Windows.Forms.Message]::new()
        if (!$command.Invoke($code, @($msg, [Windows.Forms.Keys]'Control, Shift, Enter')) -or $list.Visible -or
            $code.Text -cne "  rec`n  ") { throw 'Automatic menu captured an indented newline' }
        $code.Undo()
        if ($code.Text -cne '  rec') { throw 'Automatic proposal undo failed' }
        $code.Select(5, 0)
        Invoke-EditorMethod $editor 'Suggest' @($true)
        if (!$command.Invoke($code, @($msg, [Windows.Forms.Keys]::Enter)) -or
            !$code.Text.StartsWith('  rec(') -or !$code.SelectionLength) { throw 'Lost deliberate example insertion' }
        $withExample = $code.Text
        if (!$command.Invoke($code, @($msg, [Windows.Forms.Keys]::Tab)) -or
            $code.SelectedText -cne '2m') { throw 'Tab missed height' }
        if (!$command.Invoke($code, @($msg, [Windows.Forms.Keys]::Tab)) -or
            $code.Text -cne $withExample -or $code.SelectionStart -ne $code.TextLength) { throw 'Lost selected-argument Tab' }
        $original = "a = 1`nb = 2`na + b"
        $indented = "  a = 1`n  b = 2`na + b"
        Test-KeyEdit 'Tab' $original 1 11 $indented
        Test-KeyEdit 'Shift, Tab' $indented 3 13 $original
        Test-KeyEdit 'Shift, Tab' "`ta`n b`nc" 0 7 "a`nb`nc"
        Test-KeyEdit 'Control, OemQuestion' $indented 0 16 "  /// a = 1`n  // b = 2`na + b"
        Test-KeyEdit 'Control, OemQuestion' "  // a`n`n//b" 0 11 "  a`n`nb"
        Test-KeyEdit 'Control, OemQuestion' '  width' 4 0 '  /// width'
        Test-KeyEdit 'Enter' 'out {}' 5 0 "out {`n  `n}"
        Test-KeyEdit 'Enter' '  |> move(:Z)' 13 0 "  |> move(:Z)`n  "
        Test-KeyEdit 'Control, Shift, Enter' 'width' 5 0 "width`n"
        Test-KeyEdit 'Control, Shift, Enter' '// {' 4 0 "// {`n"
        foreach ($key in 'Control, OemMinus','Control, Shift, OemMinus','Control, Shift, Space') {
            Test-KeyEdit $key 'origin' 3 0 'origin'
        }
        if ($inline) {
            Test-KeyEdit 'Tab' 'width' 0 0 '  width'
            Test-KeyEdit 'Shift, Tab' '  width' 2 0 'width'
            Test-KeyEdit 'Shift, Tab' 'width' 0 0 'width'
        } else {
            $code.Select(0,0)
            foreach ($key in 'Tab','Shift, Tab') {
                if (Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]$key)) { throw "Modal $key should move focus" }
            }
        }
    } finally { $editor.Dispose() }
}
Write-Output 'Indentation, line comments, safe shortcuts, selection boundaries, modal focus and undo passed'
