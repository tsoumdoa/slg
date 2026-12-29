# Exercise a module solved through the GH adapter and the real offscreen editor.
. "$PSScriptRoot/EditorSmoke.ps1"
$block = New-SolverBlock 'mark(2)'
$library = '_make = (n: Number) -> point(n, 2); mark = _make; through = (x: Number, f: Function) -> f(x)'
[void](Invoke-Solver $block $library)
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.Show()
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.Controls | Where-Object { $_ -is [Windows.Forms.ListBox] }
    function Show-ModuleMatches([string]$text) {
        $code.Text = $text
        $code.Select($code.TextLength, 0)
        Invoke-EditorMethod $editor 'Suggest' @($true)
    }
    Show-ModuleMatches '_ma'
    if ($list.Visible) { throw 'Private helper leaked' }
    Show-ModuleMatches 'mar'
    if (!$list.Visible -or $list.Items[0] -cne 'mark(n: Number) → Point') { throw 'Missing exported signature' }
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Tab))
    if ($code.Text -cne 'mark()' -or $editor.GetType().GetField('activeSignature',36).GetValue($editor) -cne 'mark(n: Number) → Point') {
        throw 'No inline signature after accepting a module function'
    }
    foreach ($prefix in 'through(1, ', '1 |> through(', 'range(4) |> map(') {
        Show-ModuleMatches ($prefix + 'mar')
        [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
        if ($code.Text -cne ($prefix + 'mark')) { throw 'Expected a bare function in callback slot' }
    }
    Show-ModuleMatches 'through(1, mark).'
    if (!$list.Visible -or $list.FindString('x →') -lt 0 -or $list.FindString('area →') -ge 0) { throw 'Module return type lost' }
    Show-ModuleMatches 'mark = a -> a; mar'
    if (!$list.Visible -or $list.Items[0] -cne 'mark(a)') { throw 'Local failed to shadow module' }
    [void](Invoke-Solver $block 'mark = n -> n; updated = n -> n + 1')
    Show-ModuleMatches 'upd'
    if (!$list.Visible -or $list.Items[0] -notlike 'updated(n)*') { throw 'Stale module after upstream solve' }
    Write-Output 'Module signatures, private aliases, callbacks, return types and shadowing passed.'
} finally { $editor.Dispose() }
