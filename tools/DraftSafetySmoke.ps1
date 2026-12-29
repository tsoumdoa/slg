. "$PSScriptRoot/EditorSmoke.ps1"
$b=New-SolverBlock "// Dimensions`nin { width: Number }`nout { size: width }"
$b.Params.Input[0].AddSource($first.Params.Output[0])
$editor=Invoke-EditorMethod $b 'CreateEditor'
try {
    $editor.TopLevel=$false
    $editor.FormBorderStyle='None'
    $editor.MinimumSize=[Drawing.Size]::Empty
    Invoke-EditorMethod $editor 'PrepareInline'
    $editor.Show()
    $code=$editor.Controls | Where-Object {$_ -is [Windows.Forms.RichTextBox]}
    $list=$editor.Controls | Where-Object {$_ -is [Windows.Forms.ListBox]}
    $hint=$editor.GetType().GetProperty('HeaderHint',36)
    $code.Text="a = 1`nb = 2`n4 + @"
    if ($hint.GetValue($editor) -notmatch 'Line 4, column 5') { throw "Wrong syntax line: $($hint.GetValue($editor))" }
    Invoke-EditorMethod $editor 'ReportSavedError' @('Output size: Line 4, column 1: runtime error')
    if ($hint.GetValue($editor) -notmatch 'Line 4' -or $editor.GetType().GetProperty('Marker',36).GetValue($editor) -ne 12) {throw 'Wrong runtime line'}
    Invoke-EditorMethod $editor 'ReportError' @('lib: Line 3, column 1: unknown')
    if ($hint.GetValue($editor) -notmatch 'lib: Line 3' -or $editor.GetType().GetProperty('Marker',36).GetValue($editor) -ge 0) {throw 'Marked lib error in local code'}
    $code.Text='widht + 1'
    if ($hint.GetValue($editor) -notmatch 'widht from width') {throw 'Hidden wire warning'}
    foreach ($item in @(@('in { w: Number from ','width'),@('out { v from ','size'))) {
        $code.Text=$item[0]
        $code.Select($code.TextLength,0)
        Invoke-EditorMethod $editor 'Suggest' @($false)
        if ($list.Items.Count -ne 1 -or $list.Items[0] -cne $item[1]) {throw 'Wrong rename choices'}
    }
    foreach ($text in 'out { area:', 'out { area: ', 'out{ x : ', 'in { p:', 'in{ p: ', 'move(p, :') {
        $code.Text=$text
        $code.Select($code.TextLength,0)
        Invoke-EditorMethod $editor 'Suggest' @($false)
        if ($list.Visible -eq $text.StartsWith('out')) {throw "Colon suggestion error at $text"}
    }
    foreach ($text in 'a = pi','true') {
        $code.Text=$text
        $code.Select($code.TextLength,0)
        Invoke-EditorMethod $editor 'Suggest' @($false)
        if ((Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter)) -or $text -cne $code.Text) {throw "Enter changed $text"}
    }
    $code.Text='rec'
    $code.Select(3,0)
    Invoke-EditorMethod $editor 'Suggest' @($true)
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
    if (!$code.SelectionLength) {throw 'Expected selected arguments'}
    $before=$code.Text
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Tab))
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Tab))
    if ($code.SelectionStart -ne $code.TextLength -or $code.Text -cne $before) {throw 'Tab overwrote selected arguments'}
    $decision=$editor.GetType().GetProperty('ConfirmExit',36)
    $editor.Finish=[Action[bool]]{param($apply) $script:finished=$apply}
    $script:finished=$null
    $decision.SetValue($editor,[Func[Windows.Forms.DialogResult]]{[Windows.Forms.DialogResult]::Cancel})
    [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Escape))
    if ($null -ne $script:finished -or $before -cne $code.Text) {throw 'Lost dirty draft on Escape'}
    $decision.SetValue($editor,[Func[Windows.Forms.DialogResult]]{[Windows.Forms.DialogResult]::No})
    Invoke-EditorMethod $editor 'Execute' @(1)
    if ($false -ne $script:finished) {throw 'Discard failed'}
    Write-Output 'Titled diagnostics, rename hints, automatic Enter, selected argument Tab and dirty cancellation passed'
} finally { $editor.Dispose() }
