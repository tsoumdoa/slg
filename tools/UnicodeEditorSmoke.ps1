. "$PSScriptRoot/EditorSmoke.ps1"
# Exercise the same plain-text insertion used by paste without touching the clipboard.
foreach ($id in 12,133,8232,8233) {
    $separator = [char]$id
    foreach ($inline in $false,$true) {
        $comment = '1  // estimate' + $separator + '+ 10'
        $literal = '"a' + $separator + 'b"'
        $editor = Invoke-EditorMethod (New-SolverBlock $comment) 'CreateEditor'
        try {
            $editor.TopLevel=$false
            if ($inline) { Invoke-EditorMethod $editor 'PrepareInline' }
            $editor.Show()
            $box=$editor.Controls | Where-Object {$_ -is [Windows.Forms.RichTextBox]}
            Invoke-EditorMethod $editor 'FormatCode'
            if ([Slg.Script]::Compile($editor.Source).Run() -ne 1) { throw "Load activated comment at $id" }
            foreach ($sample in @($comment,$literal)) {
                # Form feed must be escaped inside a JSON string.
                if ($sample -ceq $literal -and $id -eq 12) {continue}
                $box.SelectAll()
                Invoke-EditorMethod $box 'InsertPlainText' @($sample)
                Invoke-EditorMethod $editor 'FormatCode'
                $actual=[Slg.Script]::Compile($editor.Source).Run()
                $expected=[Slg.Script]::Compile($sample).Run()
                if (!$actual.Equals($expected)) {throw "Paste changed value at $id"}
            }
        } finally { $editor.Dispose() }
    }
}
foreach ($inline in $false,$true) {
    foreach ($sample in "1 // note`r`r`n+ 9", "1 // note`0 more`n+ 9") {
        $editor = Invoke-EditorMethod (New-SolverBlock $sample) 'CreateEditor'
        try {
            $editor.TopLevel = $false
            if ($inline) { Invoke-EditorMethod $editor 'PrepareInline' }
            $editor.Show()
            $box = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
            foreach ($method in 'load','paste') {
                if ($method -eq 'paste') {
                    $box.SelectAll()
                    Invoke-EditorMethod $box 'InsertPlainText' @($sample)
                }
                Invoke-EditorMethod $editor 'FormatCode'
                if ([Slg.Script]::Compile($editor.Source).Run() -ne 10) { throw "RichEdit $method lost an expression after a comment" }
            }
        } finally { $editor.Dispose() }
    }
    foreach ($id in 11,12,8232,8233) {
        $line = if ($id -lt 32) { "a = 1 // note$([char]$id) more`n" } else { '"a' + [char]$id + 'b" + ' }
        $block = New-SolverBlock ("// Title`n" + $line + 'circel(origin, 1m)')
        [void](Invoke-Solver $block -expectedError 'circel')
        $editor = Invoke-EditorMethod $block 'CreateEditor'
        try {
            $editor.TopLevel = $false
            if ($inline) {
                Invoke-EditorMethod $editor 'PrepareInline'
                Invoke-EditorMethod $editor 'ReportSavedError' @($block.RuntimeMessages('Error')[0])
            }
            $editor.Show()
            $box = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
            Invoke-EditorMethod $editor 'JumpToDiagnostic'
            if ($box.SelectedText -cne 'circel') { throw "Wrong saved error token after $id in inline=$inline" }
            $site = $block.GetType().GetField('errorSite',36).GetValue($block)
            if ($site.Column -ne $box.Lines[-1].IndexOf('circel') + 1) { throw "Wrong preview column after $id" }
        } finally { $editor.Dispose() }
    }
}
Write-Output 'RichEdit load, paste, formatting and diagnostic positions retain logical SLG lines and escaped text.'
