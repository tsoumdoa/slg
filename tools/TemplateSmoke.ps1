# Generate templates from the actual displayed signatures. No native keyboard input.
. "$PSScriptRoot/EditorSmoke.ps1"
$method = [Slg.BlockComponent].Assembly.GetType('Slg.BlockEditor').GetMethod('SignatureSnippet',40)
$lib = 'scale = (value, factor: Number) -> value * factor; add = (n: Number, amount: Number = 7) -> n + amount; through = (n: Number, f: Function) -> f(n)'
$module = [Slg.Editing+ModuleInfo]::new($lib)
function Test-Template([string]$prefix, [string]$name, [string]$want) {
    $actual = @([Slg.Editing]::Complete($prefix, $null, $null, $module) | Where-Object { $_.StartsWith($name + '(') })
    if ($actual.Count -ne 1) { throw "No unique signature for $prefix ($name) $actual" }
    $sample = $method.Invoke($null,@($name,[string]$actual[0]))
    if ($sample -cne $want) { throw "Got $sample for $actual, expected $want" }
    [void][Slg.Script]::Compile($sample,$lib)
    return $sample
}
$plain = Test-Template 'sca' 'scale' 'scale(value, 2)'
$piped = Test-Template '3 |> sca' 'scale' 'scale(2)'
$optional = Test-Template '3 |> ad' 'add' 'add()'
$callback = Test-Template '3 |> thr' 'through' 'through(item -> item)'
$local = Test-Template 'shift = (p: Point, axis: Vector, distance: Number = 5) -> move(p, axis, distance); shi' 'shift' 'shift(origin, :Z)'
$shadow = Test-Template 'scale = (enabled: Boolean, label: Text) -> enabled; sca' 'scale' 'scale(true, "text")'
if ([Slg.Script]::Compile("value = 3; $plain",$lib).Run() -ne 6 -or
    [Slg.Script]::Compile("3 |> $piped",$lib).Run() -ne 6 -or
    [Slg.Script]::Compile("3 |> $optional",$lib).Run() -ne 10 -or
    [Slg.Script]::Compile("3 |> $callback",$lib).Run() -ne 3) { throw 'Bad runtime template result' }
foreach ($bad in 'value → Point','scale(x','other(x)','scale(3bad)') {
    if ($null -ne $method.Invoke($null,@('scale',$bad))) { throw "Accepted malformed signature $bad" }
}
$count = 0
foreach ($prefix in '', 'items |> ') {
    foreach ($sig in [Slg.Editing]::Complete($prefix)) {
        if ($sig -notmatch '^([a-z_0-9]+)\(') { continue }
        $sample = $method.Invoke($null,@($Matches[1],$sig))
        if (!$sample) { throw "No fallback template for $sig" }
        [void][Slg.Script]::Compile($prefix + $sample)
        $count++
    }
}
if ($count -lt 200) { throw 'Missing standard signatures' }
$block = New-SolverBlock 'scale(3, 2)'
[void](Invoke-Solver $block $lib)
$editor = Invoke-EditorMethod $block 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.Show()
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.GetType().GetField('choices',36).GetValue($editor)
    function Insert-Template($prefix, $expected, $selected) {
        $code.Text = $prefix
        $code.Select($code.TextLength,0)
        $code.ClearUndo()
        Invoke-EditorMethod $editor 'Suggest' @($true)
        if (!$list.Visible -or $list.FindString('scale(') -lt 0) { throw "No scale signature at $prefix" }
        $list.SelectedIndex = $list.FindString('scale(')
        [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
        if ($code.Text -cne $expected -or $code.SelectedText -cne $selected) { throw "Wrong template [$($code.Text)] selected [$($code.SelectedText)]" }
        $code.Undo()
        if ($code.Text -cne $prefix) { throw 'Template undo failed' }
    }
    Insert-Template 'sca' 'scale(value, 2)' 'value'
    Insert-Template '3 |> sca' '3 |> scale(2)' '2'
    Insert-Template 'map(items, sca' 'map(items, scale' ''
    $head = 'scale = (axis: Vector, factor: Number) -> axis * factor; '
    Insert-Template ($head + 'sca') ($head + 'scale(:Z, 2)') ':Z'
} finally { $editor.Dispose() }
Write-Output "Local and module templates, pipes, defaults and $count built-in signatures passed"
