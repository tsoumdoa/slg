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
        Start-Example 'bo' 'box(base:'
        Assert-Slot 'world_xy'
        Send-EditorKey Tab
        if(!$box.SelectionLength){throw 'Missing second box field'}
        $box.Undo()
        if($box.Text -cne 'bo'){throw 'Undo did not remove the whole snippet'}
        Start-Example 'range(4) |> sca' 'scan('
        Assert-Slot '0'
        Send-EditorKey Tab
        Assert-Slot '(total, n) -> total + n'
        Send-EditorKey Enter
        if($box.SelectionStart -ne $box.TextLength -or $box.Text -cne 'range(4) |> scan(0, (total, n) -> total + n)'){throw 'Second Enter changed the callback'}
        Start-Example 'out { shape: cir(42) }' 'circle(radius' 16
        if($box.Text -cne 'out { shape: circle(42) }'){throw "Existing args changed: $($box.Text)"}
        Start-Example 'rec'
        $box.Select(0,0)
        if(Invoke-EditorMethod $editor 'NavigateSnippet' @([Windows.Forms.Keys]::Tab)){throw 'Navigation escaped the snippet'}
        $slots=$editor.GetType().GetMethod('ArgumentSlots',40).Invoke($null,@('f("a,b", [1,2], (a,b) -> g(a,b), {x, y})',0))
        if($slots.Count -ne 4){throw "Incorrect field count $($slots.Count)"}
    } finally { $editor.Dispose() }
}
Write-Output 'Inline and dialog snippet insertion, edited field tracking, reverse Tab, callbacks, existing arguments and undo passed.'
