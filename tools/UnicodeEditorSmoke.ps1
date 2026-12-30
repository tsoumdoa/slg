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
Write-Output 'Unicode comments and text retain their meaning through RichEdit load, paste and formatting.'
