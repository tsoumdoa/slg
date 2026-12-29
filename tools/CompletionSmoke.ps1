# Real offscreen editor controls. No Rhino session, clipboard or global input.
. "$PSScriptRoot/EditorSmoke.ps1"
$block = New-SolverBlock '1'
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.Show()
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.Controls | Where-Object { $_ -is [Windows.Forms.ListBox] }
    $status = $editor.GetType().GetField('status',36).GetValue($editor)
    function Test-Example($source, $choice, $example, $expected, $help, $caret = $source.Length) {
        $code.Text = $source
        $code.Select($caret,0)
        $code.ClearUndo()
        Invoke-EditorMethod $editor 'Suggest' @($true)
        if (!$list.Visible) { throw "Missing list for $source" }
        $index = $list.FindString($choice)
        if ($index -lt 0) { throw "Missing choice $choice for $source" }
        $list.SelectedIndex = $index
        if (!$status.Text.Contains($example)) { throw "Missing $example in $($status.Text)" }
        if ((Invoke-EditorMethod $editor 'ChoiceQuery') -cne $help) { throw "Wrong reference for $source" }
        if (!(Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Control -bor [Windows.Forms.Keys]::Tab))) {
            throw 'Ctrl+Tab was ignored'
        }
        if ($code.Text -cne $expected) { throw "Expected $expected, got $($code.Text)" }
        [void][Slg.Script]::Compile($code.Text)
        $code.Undo()
        if ($code.Text -cne $source) { throw "Undo did not restore $source" }
    }
    Test-Example 'rec(3m, 2m) |> fi' 'fillet(' '|> fillet(100mm)' 'rec(3m, 2m) |> fillet(100mm)' 'fillet'
    Test-Example 'circle(2) |> ex' 'extrude(' '|> extrude(:Z * 3m)' 'circle(2) |> extrude(:Z * 3m)' 'extrude'
    Test-Example 'box(2,3,4).ar' 'area ' 'item.area' 'box(2,3,4).area' 'Box members'
    Test-Example 'out { pad: re }' 'rec(width' 'rec(3m, 2m)' 'out { pad: rec(3m, 2m) }' 'rec' 13
    Test-Example 'solid_extrude(rec(2,3), :Z) |> exp' 'explode(' '|> explode()' 'solid_extrude(rec(2,3), :Z) |> explode()' 'explode'
    $faces = 'solid_extrude(rec(2,3), :Z).faces |> '
    Test-Example ($faces + 'so') 'sort_by(' 'f -> f.area' ($faces + 'sort_by(f -> f.area)') 'sort_by'
    Test-Example ($faces + 'fi') 'filter(' 'f.area >' ($faces + 'filter(f -> f.area > 1m * 1m)') 'filter'
    Test-Example 'rec' 'rec(corner' 'rec(origin, 3m, 2m)' 'rec(origin, 3m, 2m)' 'rec'
    Test-Example 'cir(42)' 'circle(radius' 'circle(2m)' 'circle(42)' 'circle' 3
    Test-Example 'cir()' 'circle(radius' 'circle(2m)' 'circle(2m)' 'circle' 3
    Test-Example 'world_xy |> mo' 'move(dx' 'move(0, 0, 2m)' 'world_xy |> move(0, 0, 2m)' 'move'
    Test-Example 'world_xy |> mo' 'move(axis' 'move(:Z, 2m)' 'world_xy |> move(:Z, 2m)' 'move'
    Write-Output 'Completion examples passed signatures, members, F1 queries, pipe contexts, preserved arguments and undo'
} finally { $editor.Dispose() }
# Verify all selectable built-in call examples also compile independently.
$call = $editor.GetType().GetMethod('CallExample',40)
$count = 0
foreach ($signature in [Slg.Editing]::Complete('')) {
    if ($signature -notmatch '^([a-z_0-9]+)\(') { continue }
    $sample = $call.Invoke($null,@($Matches[1],$signature))
    if (!$sample) { throw "No example for $signature" }
    [void][Slg.Script]::Compile($sample)
    $count++
}
Write-Output "$count overload examples compiled"
