# Real RichEdit keyboard dispatch, without opening a desktop window.
. "$PSScriptRoot/EditorSmoke.ps1"
foreach ($inline in $true,$false) {
    $editor=Invoke-EditorMethod (New-SolverBlock '1') 'CreateEditor'
    try {
        $editor.TopLevel=$false
        if ($inline) { Invoke-EditorMethod $editor 'PrepareInline' }
        $editor.Show()
        $box=$editor.Controls | Where-Object {$_ -is [Windows.Forms.RichTextBox]}
        $editor.ActiveControl=$box
        $list=$editor.GetType().GetField('choices',36).GetValue($editor)
        $command=$box.GetType().GetMethod('ProcessCmdKey',36)
        function Send-EditorKey([Windows.Forms.Keys]$key) {
            $msg=[Windows.Forms.Message]::new()
            if(!$command.Invoke($box,@($msg,$key))){throw "Key $key passed through to host"}
        }
        function Assert-Slot($value) {
            if($box.SelectedText -cne $value){throw "Wanted [$value] selected, saw [$($box.SelectedText)] in $($box.Text)"}
        }
        function Start-Example($prefix, $choice='', $caret=$prefix.Length) {
            $box.Text=$prefix
            $box.Select($caret,0)
            $box.ClearUndo()
            Invoke-EditorMethod $editor 'Suggest' @($false)
            if(!$list.Visible){throw "Missing suggestions for $prefix"}
            if($choice){$list.SelectedIndex=$list.FindString($choice)}
            if($list.SelectedIndex -lt 0){throw "Missing selection for $prefix $choice"}
            Send-EditorKey Enter
        }
        # Deliver characters without key-up. Enter can arrive while C is still down.
        function Type-Characters([string]$text) {
            foreach ($c in $text.ToCharArray()) {
                $m = [Windows.Forms.Message]::Create($box.Handle,0x102,[IntPtr][int]$c,[IntPtr]::Zero)
                $box.GetType().GetMethod('WndProc',36).Invoke($box,@($m))
            }
        }
        $box.Text='curve.mid '
        $box.Select($box.TextLength,0)
        Type-Characters '|o'
        Send-EditorKey Tab
        Assert-Slot 'mid'
        Type-Characters 'start'
        Send-EditorKey Tab
        Type-Characters ' |> plane.y |> 300 |> out'
        Send-EditorKey Tab
        Assert-Slot 'moved'
        Send-EditorKey Tab
        if ($box.Text -cne 'curve.mid |> out(start) |> plane.y |> 300 |> out(moved)' -or
            $box.SelectionStart -ne $box.TextLength) { throw "Output completion failed: $($box.Text)" }
        Start-Example 'width |> out'
        Assert-Slot 'width'
        Send-EditorKey Tab
        $box.Text=''
        Type-Characters 'rec'
        if(!$list.Visible){throw 'No popup before key release'}
        Send-EditorKey Enter
        Assert-Slot '3m'
        Type-Characters 'sq'
        Send-EditorKey Enter
        Assert-Slot '25'
        Type-Characters '16'
        Send-EditorKey Tab
        Send-EditorKey Tab
        Assert-Slot '2m'
        if($box.Text -cne 'rec(sqrt(16), 2m)'){throw 'Nested snippet changed its outer call'}
        Start-Example 'circ' 'circle(center:'
        $box.Select($box.Text.IndexOf('2m'),2)
        Type-Characters '5'
        Send-EditorKey Tab
        if ($box.Text -cne 'circle(origin, 5)' -or $box.SelectionStart -ne $box.TextLength){throw 'Clicked field lost its tab stop'}
        Start-Example 'rec'
        Assert-Slot '3m'
        $box.SelectedText='width'
        Invoke-EditorMethod $editor 'Suggest' @($false)
        Send-EditorKey Tab
        Assert-Slot '2m'
        $box.SelectedText='depth * 1mm'
        Send-EditorKey 'Shift, Tab'
        Assert-Slot 'width'
        $box.SelectedText='w'
        Send-EditorKey Tab
        Assert-Slot 'depth * 1mm'
        Send-EditorKey Tab
        if($box.Text -cne 'rec(w, depth * 1mm)' -or $box.SelectionStart -ne $box.TextLength){throw 'Tab stop after a resized field'}
        Start-Example 'ou { shape: 1 }' 'out' 2
        if ($box.Text -cne 'out { shape: 1 }') {throw 'Completion duplicated an output block'}
        $outputs = "out // sizes`n  // in mm`n  { width: 10 }"
        Start-Example $outputs 'out' 2
        if ($box.Text -cne $outputs) {throw 'Completion duplicated a commented output block'}
        Start-Example 'ou' 'out'
        Assert-Slot 'result'
        $box.SelectedText='width'
        Send-EditorKey Tab
        Assert-Slot '1'
        Start-Example 'ov' 'overload('
        Assert-Slot '(p: Point) -> p.z'
        Send-EditorKey Tab
        Assert-Slot '(p: Plane) -> p.origin.z'
        Start-Example 'bo' 'box(base:'
        Assert-Slot 'world_xy'
        Send-EditorKey Tab
        if(!$box.SelectionLength){throw 'Missing second box field'}
        $box.Undo()
        if($box.Text -cne 'bo'){throw 'Undo did not remove the whole snippet'}
        Start-Example 'values = cac' 'cache'
        Assert-Slot 'range(10)'
        Start-Example 'range(4) |> max_b' 'max_by('
        Assert-Slot 'n -> n'
        Start-Example 'gri' 'grid('
        Assert-Slot '3'
        Send-EditorKey Tab
        Assert-Slot '4'
        Send-EditorKey Tab
        Assert-Slot '(r, c) -> point(c, r)'
        Start-Example 'range(4) |> sca' 'scan('
        Assert-Slot '0'
        Send-EditorKey Tab
        Assert-Slot '(total, n) -> total + n'
        Send-EditorKey Enter
        if($box.SelectionStart -ne $box.TextLength -or $box.Text -cne 'range(4) |> scan(0, (total, n) -> total + n)'){throw 'Second Enter changed the callback'}
        Start-Example 'out { shape: cir(42) }' 'circle(radius' 16
        if($box.Text -cne 'out { shape: circle(42) }'){throw "Existing args changed: $($box.Text)"}
        Start-Example 'rec'
        $hint=$editor.GetType().GetProperty('HeaderHint',36)
        $box.Select($box.Text.IndexOf('2m'),0)
        if ($hint.GetValue($editor) -notlike '2/2*') {throw 'Snippet hint did not follow the caret'}
        $box.Select(0,0)
        if ($hint.GetValue($editor) -match 'Tab next') {throw 'Snippet hint persisted outside the call'}
        if(Invoke-EditorMethod $editor 'NavigateSnippet' @([Windows.Forms.Keys]::Tab)){throw 'Navigation escaped the snippet'}
        $slots=$editor.GetType().GetMethod('ArgumentSlots',40).Invoke($null,@('f("a,b", [1,2], (a,b) -> g(a,b), {x, y})',0))
        if($slots.Count -ne 4){throw "Incorrect field count $($slots.Count)"}
        foreach ($suffix in 'origin |>', 'origin.') {
            Start-Example 'rec'
            Type-Characters $suffix
            if (!$list.Visible -or $list.SelectedIndex -ne -1) { throw "Expected unselected popup for $suffix" }
            Send-EditorKey 'Control, Tab'
            if ($box.Text -cne "rec($suffix, 2m)") { throw "Ctrl+Tab inserted an unselected choice for $suffix" }
            Send-EditorKey Enter
            $indent = if ($suffix.EndsWith('>')) { '  ' } else { '' }
            if ($box.Text -cne "rec($suffix`n$indent, 2m)") { throw "Popup newline lost inside $suffix" }
            Send-EditorKey Tab
            Assert-Slot '2m'
        }
        # Run takes precedence over both a highlighted proposal and an active field.
        $editor.Finish = [Action[bool]]{ param($apply) $script:ran = $apply }
        foreach ($key in 'Control, Enter', 'Shift, Enter') {
            $script:ran = $null
            Start-Example 'rec'
            Type-Characters '1+cir'
            if (!$list.Visible -or $list.SelectedIndex -lt 0) { throw "Missing highlighted choice before $key" }
            Send-EditorKey $key
            if (!$script:ran -or $list.Visible -or $box.Text -cne 'rec(1 + cir, 2m)') { throw "$key did not format and run the draft" }
            $script:ran = $null
            $box.Text = '1 +'
            Send-EditorKey $key
            if ($null -ne $script:ran -or $box.Text -cne '1 +') { throw "$key applied an invalid draft" }
        }
    } finally { $editor.Dispose() }
}
Write-Output 'Inline and dialog snippet insertion, edited field tracking, reverse Tab, callbacks, existing arguments and undo passed.'
