# Audit actual snippet text in the offscreen editor. All built-in templates
# must parse without extra sockets, even when a receiver has no known type.
. "$PSScriptRoot/EditorSmoke.ps1"
$library = [Slg.Geometry]::Library(1)
$editor = Invoke-EditorMethod (New-SolverBlock '1') 'CreateEditor'
try {
    $editor.TopLevel = $false
    $editor.Show()
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $list = $editor.GetType().GetField('choices',36).GetValue($editor)
    $insertion = $editor.GetType().GetField('exampleInsertion',36)
    $receivers = @('', 'seed', '5', '[2,3]', 'true', '[true,false]', 'origin', 'rec(3,2).corners', ':X',
        'world_xy', 'rec(3,2)', 'circle(2)', 'line(origin,point(2,0))', 'interval(0,3)', '"abc"', '["ab","c"]',
        'tree([[1,2],[3]])', 'box(3,2,1)', 'mesh(rec(3,2).corners,[[0,1,2,3]])', '[circle(2),circle(3)]')
    $count = 0
    $unexpected = @()
    foreach ($receiver in $receivers) {
        $prefix = if ($receiver) { "$receiver |> " } else { '' }
        $code.Text = $prefix
        $code.Select($code.TextLength,0)
        Invoke-EditorMethod $editor 'Suggest' @($true)
        if (!$list.Visible) { throw "No choices at $prefix" }
        for ($i=0; $i -lt $list.Items.Count; $i++) {
            if ($list.Items[$i] -notmatch '^\w+\(') { continue }
            $list.SelectedIndex = $i
            $sample = $insertion.GetValue($editor)
            if (!$sample) { throw "Missing sample at $prefix$($list.Items[$i])" }
            $script = [Slg.Script]::Compile($prefix + $sample)
            $inputs = $script.InputNames($library.Keys)
            if (($inputs -join ',') -cne $(if ($receiver -ceq 'seed') {'seed'} else {''})) {
                $unexpected += "$prefix$sample added $($inputs -join ',')"
            }
            $count++
        }
    }
    if ($unexpected.Count) { throw ($unexpected -join ' ; ') }
    if ($count -lt 900) { throw "Incomplete catalog, only $count templates" }
    function Test-InsertedValue($prefix, $choice, $suffix, $expected) {
        $code.Text = $prefix
        $code.Select($code.TextLength,0)
        Invoke-EditorMethod $editor 'Suggest' @($true)
        $index = $list.FindString($choice)
        if (!$list.Visible -or $index -lt 0) { throw "Missing $choice at $prefix" }
        $list.SelectedIndex = $index
        [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
        $script = [Slg.Script]::Compile($code.Text + $suffix)
        if ($script.InputNames($library.Keys).Count) { throw "Extra inputs for $($code.Text)" }
        $result = $script.Run($null,$library)
        if (($result -join ',') -cne $expected) { throw "$($code.Text)$suffix returned $result instead of $expected" }
    }
    Test-InsertedValue '5 |> ' 'rgb(' '.green' '90'
    Test-InsertedValue '5 |> ' 'point(' '.y' '2'
    Test-InsertedValue '5 |> ' 'vector(' '.y' '2'
    Test-InsertedValue '5 |> ' 'interval(' '.end' '10'
    Test-InsertedValue '5 |> ' 'lerp(' '' '8.75'
    Test-InsertedValue 'origin |> ' 'lerp(' '.x' '1'
    Test-InsertedValue ':X |> ' 'lerp(b: Vector' '.z' '0.25'
    Test-InsertedValue 'world_xy |> ' 'box(xInterval' '.height' '1'
    Test-InsertedValue 'interval(0,4) |> ' 'box(yInterval' '.width' '4'
    Test-InsertedValue '5 |> ' 'ellipse(' '.radius_y' '2'
    Test-InsertedValue '"abc" |> ' 'contains(' '' 'True'
    Test-InsertedValue 'true |> ' 'if(' '' '1'
    Test-InsertedValue '[3,4] |> ' 'longest(' '' '4,6'
    Test-InsertedValue '[3,4,5] |> ' 'strict(' '' '6,8,10'
    Test-InsertedValue 'tree([[3,4],[5]]) |> ' 'branch(' '' '3,4'
    Test-InsertedValue 'tree([[3,4],[5]]) |> ' 'parent_branch(' '' '3,4'
    Test-InsertedValue 'tree([[3,4],[5]]) |> ' 'item_at(' '' '3'
    Test-InsertedValue 'tree([[3,4],[5]]) |> ' 'match_parent(' ' |> flatten()' '13,14,25'
    function Test-Receiver($candidate, $valid, $invalid) {
        foreach ($expr in @($valid) + @('unknown')) {
            if (!([Slg.Editing]::Complete("$expr |> ") -match "^$candidate\(")) { throw "Hid valid $candidate for $expr" }
        }
        foreach ($expr in $invalid) {
            if ([Slg.Editing]::Complete("$expr |> ") -match "^$candidate\(") { throw "Allowed $candidate for $expr" }
        }
    }
    Test-Receiver 'polyline' @('rec(3,2).corners','tree([[origin,point(1,2)]])') @('origin')
    Test-Receiver 'mesh' @('rec(3,2).corners','[origin,point(1,0),point(0,1)]') @('origin')
    Test-Receiver 'loft' @('[circle(1),circle(2)]','tree([[circle(1),circle(2)]])') @('circle(1)')
    Test-Receiver 'with_paths' @('range(2)','[[0,2],[0,3]]','paths(tree([[1],[2]]))') @('5','origin','tree([[0],[1]])','["abc"]')
    Test-Receiver 'join' @('["a","b"]','[1,2]','[true,false]') @('origin','rec(3,2).corners',':Z')
    Test-Receiver 'if' @('true','1 > 0') @('[true,false]','tree([[true]])')
    Test-Receiver 'planar' @('circle(2)','[rec(3,2)]') @('line(origin,point(1,2))')
    Write-Output "$count built-in direct and piped samples have no extra inputs. Representative insertions evaluated."
} finally { $editor.Dispose() }
