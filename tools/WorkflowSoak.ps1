# Run from a fresh pwsh process after a Release build. Does not show a top-level window.
param([int]$Seed=1,[ValidateRange(1,50000)][int]$Cases=50,[switch]$ChangeZoom)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/EditorSmoke.ps1"
$random=[Random]::new($Seed)
$canvas=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
$canvas.Size=[Drawing.Size]::new(1320,880)
$bitmap=[Drawing.Bitmap]::new(1320,880)
$graphics=[Drawing.Graphics]::FromImage($bitmap)
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$engine=[Slg.Geometry]::Library(1000)
$process=[Diagnostics.Process]::GetCurrentProcess()
$startHandles=$process.HandleCount
try {
    for ($case=0;$case -lt $Cases;$case++) {
        $n=$random.Next(3,100)
        $k=$random.Next(1,11)
        $skip=$random.Next(0,$n)
        $target=0
        for($i=$skip;$i -lt $n;$i++){ $target+=$i*$k }
        $codeText="// Sample $case`nin { data: Number }`nscale = (v: Number) -> v * $k`nkept = data |> filter(v -> v >= $skip) |> map(scale)`nout { total: sum(kept), count: len(kept) }"
        $source=New-SolverBlock "range($n)"
        $panel=New-SolverBlock $codeText
        $panel.Params.Input[0].AddSource($source.Params.Output[0])
        Invoke-Solver $source | Out-Null
        $solved=Invoke-Solver $panel
        if ($solved[0].Branches[0][0].Value -ne $target -or $solved[1].Branches[0][0].Value -ne $n-$skip) { throw 'Incorrect filter or callback' }
        $attr=$panel.Attributes
        $attr.Pivot=[Drawing.PointF]::new(330,170)
        $attr.PerformLayout()
        $zoom=$random.Next(25,301)/100.0
        $canvas.Viewport.set_Zoom($false,$zoom)
        $canvas.Viewport.ComputeProjection()
        $graphics.ResetTransform()
        $graphics.ScaleTransform($zoom,$zoom)
        $render=$attr.GetType().GetMethod('Render',$flags)
        $argsRender=@($canvas,$graphics,[Grasshopper.GUI.Canvas.GH_CanvasChannel]::Objects)
        [void]$render.Invoke($attr,$argsRender)
        $before=$attr.Bounds
        $body=$attr.GetType().GetProperty('CodeBounds',$flags).GetValue($attr)
        Invoke-EditorMethod $panel 'EditInline' @($canvas,[Drawing.PointF]::new(($body.Left+31),($body.Top+8)))
        $edit=$panel.GetType().GetField('inline',$flags).GetValue($panel)
        if(!$edit -or $attr.Bounds -ne $before){throw 'Layout changed on entry'}
        $box=$edit.Controls | Where-Object {$_ -is [Windows.Forms.RichTextBox]}
        $old=$box.Text
        $position=$random.Next(0,$box.TextLength)
        $box.Select($position,0)
        $box.SelectedText='@'
        if(!$edit.GetType().GetProperty('HasError',$flags).GetValue($edit)){throw 'Expected error marker'}
        [void]$render.Invoke($attr,$argsRender)
        if ($ChangeZoom) {
            $newZoom = $random.Next(25,501)/100.0
            $canvas.Viewport.set_Zoom($false,$newZoom)
            $canvas.Viewport.ComputeProjection()
            Invoke-EditorMethod $edit 'AnchorToCode' @($edit.Bounds,$newZoom)
        }
        $box.Undo()
        if ($box.Text -cne $old) {throw "Undo changed text at $position [$old] -> [$($box.Text)] canundo=$($box.CanUndo)"}
        Invoke-EditorMethod $edit 'FormatCode'
        $formatted=$box.Text
        Invoke-EditorMethod $edit 'FormatCode'
        if($box.Text -cne $formatted){throw 'Formatter changed its own output'}
        $accept=($case % 2 -eq 0)
        $edit.Finish.Invoke($accept)
        if(!$edit.IsDisposed -or $canvas.Controls.Contains($edit)){throw 'Leaked editor'}
        $solved=Invoke-Solver $panel
        if($solved[0].Branches[0][0].Value -ne $target){throw 'Round trip changed result'}
        $a=$random.Next(0,99)
        $c=$random.Next(0,99)
        $program="kids=with_paths([[0,$a,$c],[1,$a]], [[$n,2],[$k]])`nrates=with_paths([[0],[0,$a],[1]],[[1],[3],[5]])`nkids |> match_parent(rates,(item,rate) -> item * rate)"
        $tree=[Slg.Script]::Compile([Slg.Editing]::Format($program)).Run($null,$engine)
        if (($tree.Branches["0;$a;$c"] -join ',') -ne "$($n*3),6" -or $tree.Branches["1;$a"][0] -ne $k*5){throw 'Incorrect ancestor'}
        $panel.Params.Input[0].RemoveAllSources()
        if($case%50 -eq 49){
            [GC]::Collect()
            [GC]::WaitForPendingFinalizers()
            $process.Refresh()
            Write-Output "case=$case handles=$($process.HandleCount) managed=$([GC]::GetTotalMemory($true))"
        }
    }
    $process.Refresh()
    Write-Output "PASS seed=$Seed cases=$Cases startHandles=$startHandles endHandles=$($process.HandleCount)"
} catch {
    throw "Seed $Seed case $case n=$n k=$k skip=$skip zoom=$zoom at $($_.ScriptStackTrace) $($_.Exception.Message)"
} finally {
    $graphics.Dispose()
    $bitmap.Dispose()
    $canvas.Dispose()
    $process.Dispose()
}
