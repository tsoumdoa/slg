# Offscreen command dispatch with native RichEdit and suggestions.
. "$PSScriptRoot/EditorSmoke.ps1"
$block = New-SolverBlock 'radius + distance'
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.Show()
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.Controls | Where-Object { $_ -is [Windows.Forms.ListBox] }
    function Open-Suggestions([string]$text, [bool]$force = $false) {
        $code.Text = $text
        $code.Select($code.TextLength, 0)
        Invoke-EditorMethod $editor 'Suggest' @($force)
        if (!$list.Visible) { throw "No suggestions for $text" }
    }
    function Press-Command([Windows.Forms.Keys]$key) {
        Invoke-EditorMethod $editor 'HandleCommand' @($key)
    }
    foreach ($text in 'values |> ','circle(1).') {
        Open-Suggestions $text
        $handled = Press-Command Enter
        $pipe = $text -ceq 'values |> '
        $expected = if ($pipe) { $text + "`n  " } else { $text }
        if ($handled -ne $pipe -or $list.Visible -or $code.Text -cne $expected) {
            throw "Automatic suggestion consumed Enter in $text"
        }
    }
    Open-Suggestions 'rec'
    if (!(Press-Command Enter) -or $code.Text -cne 'rec(3m, 2m)' -or $code.SelectedText -cne '3m') {
        throw 'Enter did not insert the selected recipe'
    }
    Open-Suggestions 'rec'
    if (!(Press-Command Down) -or !(Press-Command Enter) -or !$code.Text.StartsWith('rec(')) {
        throw 'Down then Enter did not accept a suggestion'
    }
    Open-Suggestions 'cir'
    if (!(Press-Command ([Windows.Forms.Keys]::Control -bor [Windows.Forms.Keys]::Tab)) -or !$code.Text.StartsWith('circle(')) {
        throw 'Ctrl+Tab did not insert the example'
    }
    $prefix = "double = x -> x * 2`n"
    foreach ($op in 'map','flat_map','group_by','pairwise','filter','sort_by','partition','indices','branches','map_index',
        'filter_index','map_branches','filter_branches','repath','longest','shortest','cycle','strict','match_parent','fold','scan') {
        $seed = if ([Slg.Call]::IsCallback($op, 2)) { 'point(1, 2), ' } else { '' }
        foreach ($start in @("[1,2] |> $op($seed", "$op([1,2], $seed")) {
            Open-Suggestions ($prefix + $start + 'dou')
            if (!(Press-Command Tab) -or $code.Text -cne ($prefix + $start + 'double')) {
                throw "Callback got parentheses in $($code.Text)"
            }
            [void][Slg.Script]::Compile($code.Text + ')')
        }
    }
    foreach ($start in @('pairwise(["a,(", "b"], ', 'pts |> pairwise(', "map(points, // )`n ", 'overload(')) {
        Open-Suggestions ($start + 'lin') $true
        $list.SelectedIndex = $list.FindString('line(')
        if (!(Press-Command Enter) -or $code.Text -cne ($start + 'line')) {
            throw "Expected a function reference in $($code.Text)"
        }
    }
    foreach ($start in 'map(', 'map(items, p -> ', 'items |> fold(', 'map(items, nested(') {
        Open-Suggestions ($start + 'cir')
        if (!(Press-Command Tab) -or $code.Text -cne ($start + 'circle()')) {
            throw "Non-callback completion lost parentheses in $($code.Text)"
        }
    }
    Write-Output 'Automatic Enter, deliberate acceptance and bare callback completions passed.'
} finally { $editor.Dispose() }
