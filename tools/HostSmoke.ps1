# Run in a fresh PowerShell 7 process after a Release build. No Rhino window or installation changes.
param([string]$Rhino = "C:/Program Files/Rhino 8", [string]$LegacyArchive = "$PSScriptRoot/../Tests/Fixtures/v0.1-width.xml")
$ErrorActionPreference = "Stop"
$gh = "$Rhino/Plug-ins/Grasshopper"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$Rhino/System/Eto.dll", "$gh/GH_IO.dll",
         "$gh/Grasshopper.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
function Assert-Slg($condition, $message) { if (!$condition) { throw $message } }
function New-SlgBlock {
    $block = [Slg.BlockComponent]::new()
    $block.CreateAttributes()
    return $block
}
$block = New-SlgBlock
$apply = $block.GetType().GetMethod("ApplySource", [Reflection.BindingFlags]"Instance,NonPublic")
function Set-SlgCode([string]$text) { $apply.Invoke($block, @($text)) }
function Save-SlgBlock {
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    Assert-Slg ($archive.AppendObject($block, "Block")) "Write failed"
    return $archive.Serialize_Xml()
}
function Read-SlgBlock($target, $xml) {
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    Assert-Slg ($archive.Deserialize_Xml($xml)) "Bad XML"
    Assert-Slg ($archive.ExtractObject($target, "Block")) "Read failed"
}

Assert-Slg ($block.Params.Input.Count -eq 1) "Starter should only have lib"
Read-SlgBlock (New-SlgBlock) (Save-SlgBlock)
$lib = $block.Params.Input[0]
Set-SlgCode 'out { area: width * height, total: width + height }'
$width = $block.Params.Input[0]
$area = $block.Params.Output[0]
$up = [Grasshopper.Kernel.Parameters.Param_Number]::new()
$down = [Grasshopper.Kernel.Parameters.Param_GenericObject]::new()
$width.AddSource($up)
$down.AddSource($area)
Set-SlgCode 'out { total: height + width, area: width * height }'
Assert-Slg ($width -eq $block.Params.Input[1] -and $area -eq $block.Params.Output[1]) "Reorder replaced a port"
Assert-Slg ($width.Sources[0] -eq $up -and $down.Sources[0] -eq $area) "Lost a wire"
$before = Save-SlgBlock
try { Set-SlgCode 'out { bad: 1, bad: 2 }'; throw "Invalid edit succeeded" }
catch { if ($_.Exception.ToString() -notmatch "Duplicate output") { throw } }
Assert-Slg ((Save-SlgBlock) -eq $before) "Invalid edit mutated component"
Set-SlgCode 'offset'
Assert-Slg ($block.Params.Input.NickName -join ',' -ceq 'offset,width,lib') "Unused input handling"
Assert-Slg ($block.Params.Output.NickName -join ',' -ceq 'R,area') "Unused output handling"
Assert-Slg ($lib -eq $block.Params.Input[-1]) "Replaced lib"
$copy = New-SlgBlock
Read-SlgBlock $copy (Save-SlgBlock)
Assert-Slg ($copy.Params.Input[1].InstanceGuid -eq $width.InstanceGuid) "Lost input GUID"
Assert-Slg ($copy.Params.Output[1].InstanceGuid -eq $area.InstanceGuid) "Lost output GUID"
Assert-Slg (!$copy.Params.Input[0].MutableNickName) "Automatic port is renameable"
Read-SlgBlock $block $before
Assert-Slg ($block.Params.Output[1] -eq $area -and $down.Sources[0] -eq $area) "Snapshot restore broke recipient"
Assert-Slg ($width.Sources[0].ProxyGuid -eq $up.InstanceGuid) "Snapshot lost upstream ID"
$block.Attributes.PerformLayout()
Assert-Slg ($block.Attributes.Bounds.Width -gt 100) "Code preview layout failed"
Write-Output "Grasshopper component, wires, layout and GH_IO snapshots passed"

$block = New-SlgBlock
Set-SlgCode "// Panel`nout { first: 10, second: 20, third: 30 }"
$block.Attributes.PerformLayout()
$full = $block.Attributes.Bounds
$target = [Drawing.PointF]::new(($full.Right - 12), ($full.Top + 11))
$click = [Grasshopper.GUI.GH_CanvasMouseEvent]::new([Drawing.Point]::Empty, $target, [Windows.Forms.MouseButtons]::Left, 1, 0)
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    [void]$block.Attributes.RespondToMouseDown($canvas, $click)
    $block.Attributes.PerformLayout()
    Assert-Slg ($block.Attributes.Bounds.Width -lt $full.Width) "Panel did not collapse"
    $copy = New-SlgBlock
    Read-SlgBlock $copy (Save-SlgBlock)
    $copy.Attributes.PerformLayout()
    Assert-Slg ($copy.Attributes.Bounds.Width -eq $block.Attributes.Bounds.Width) "Lost compact state"
    Assert-Slg ($copy.Params.Output.Count -eq 3) "Lost collapsed outputs"
    Write-Output "Panel collapse and saved layout passed"
} finally { $canvas.Dispose() }

$block = New-SlgBlock
Set-SlgCode 'radius'
$radius = $block.Params.Input[0]
$radius.SetPersistentData([Grasshopper.Kernel.Types.GH_Number]::new(5.0))
Set-SlgCode '42'
Assert-Slg ($block.Params.Input[0] -eq $radius -and $radius.PersistentDataCount -eq 1) "Stored input dropped"
$block.GetType().GetField("module", [Reflection.BindingFlags]"Instance,NonPublic").SetValue($block, 'radius = 2')
try { Set-SlgCode 'radius'; throw "Module collision accepted" }
catch { if ($_.Exception.ToString() -notmatch "conflicts with lib") { throw } }
Write-Output "Persistent input and module collision checks passed"

if ($LegacyArchive) {
    $block = New-SlgBlock
    Read-SlgBlock $block (Get-Content -LiteralPath $LegacyArchive -Raw)
    $width = $block.Params.Input[0]
    Assert-Slg ($width.NickName -ceq 'width' -and $block.Params.Input.Count -eq 4) "Legacy inputs"
    $width.AddSource($up)
    Set-SlgCode 'width * 2'
    Assert-Slg ($block.Params.Input.Count -eq 2 -and $block.Params.Input[0] -eq $width -and $width.Sources[0] -eq $up) "Legacy migration"
    Write-Output "v0.1 archive migration passed"
}

$library = [Slg.Geometry]::Library(1000)
$code = Get-Content "$PSScriptRoot/../examples/stations.slg" -Raw
$scriptBlock = [Slg.Script]::Compile($code)
Assert-Slg (($scriptBlock.InputNames($library.Keys) -join ',') -ceq 'spacing,elevation') "Geometry inputs"
$data = [Collections.Generic.Dictionary[string,object]]::new()
$data['spacing'] = 200.0
$data['elevation'] = 50.0
$result = $scriptBlock.RunOutputs($data, $library)
Assert-Slg ($result['count'] -eq 4 -and $result['points'][3].X -eq 600 -and $result['points'][0].Z -eq 50) "Geometry outputs"
Write-Output "RhinoCommon station example passed"

$convert = [Slg.BlockComponent].GetMethod('OutputTree', [Reflection.BindingFlags]"Static,NonPublic")
$points = $convert.Invoke($null, @('points', $result['points']))
Assert-Slg ($points.DataCount -eq 4 -and $points.Branches[0][0] -is [Grasshopper.Kernel.Types.GH_Point]) "Point conversion"
$rows = [Slg.Script]::Compile("out { rows: [[1,2], [], [3]] }").RunOutputs()
$tree = $convert.Invoke($null, @('rows', $rows['rows']))
Assert-Slg ($tree.PathCount -eq 3 -and $tree.Branches[1].Count -eq 0) "Empty branch lost"
Write-Output "GH point and empty branch conversions passed"

$frame = [Slg.Script]::Compile([IO.File]::ReadAllText("$PSScriptRoot/../examples/frame.slg"))
$geo = $frame.RunOutputs($null, [Slg.Geometry]::Library(1))
Assert-Slg ($convert.Invoke($null,@('outline',$geo['outline'])).Branches[0][0] -is [Grasshopper.Kernel.Types.GH_Rectangle]) "Rectangle conversion"
Assert-Slg ($geo['area'] -eq 24 -and $geo['tip'].Z -eq 1.6) "Rectangle and line trim"
Assert-Slg ($geo['outline'].Center.Z -eq 2) "Move before center"
try {
    [Slg.Script]::Compile("line(origin, point(1,0))`n  |> trim(0.8, 0.2)").Run($null, $library)
    throw "Invalid trim accepted"
} catch { if ($_.Exception.ToString() -notmatch "Line 2, column 6: trim") { throw } }

$block = New-SlgBlock
Set-SlgCode "out { width: 2, depth: 4 }"
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    $attr = $block.Attributes
    $attr.PerformLayout()
    $before = $attr.Bounds
    function New-SlgMouse($x, $y) {
        [Grasshopper.GUI.GH_CanvasMouseEvent]::new([Drawing.Point]::Empty,
            [Drawing.PointF]::new($x, $y), [Windows.Forms.MouseButtons]::Left, 1, 0)
    }
    $start = New-SlgMouse ($before.Right-5) ($before.Bottom-4)
    $end = New-SlgMouse ($before.Right+65) ($before.Bottom+46)
    Assert-Slg ($attr.RespondToMouseDown($canvas,$start) -eq 'Capture') "Resize capture"
    [void]$attr.RespondToMouseMove($canvas,$end)
    Assert-Slg ($attr.RespondToMouseUp($canvas,$end) -eq 'Release') "Resize release"
    $attr.PerformLayout()
    Assert-Slg ($attr.Bounds.Location -eq $before.Location -and $attr.Bounds.Width -eq ($before.Width + 70)) "Resize anchor"
    $copy = New-SlgBlock
    Read-SlgBlock $copy (Save-SlgBlock)
    $copy.Attributes.PerformLayout()
    Assert-Slg ($copy.Attributes.Bounds.Size -eq $attr.Bounds.Size) "Resize persistence"
    $saved = Save-SlgBlock
    $click = New-SlgMouse ($before.Left+50) ($before.Top+30)
    [void]$attr.RespondToMouseDoubleClick($canvas,$click)
    $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
    Assert-Slg ($editor.Parent -eq $canvas) "Editor missing from canvas"
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $canvas.Viewport.set_Zoom($false, 2)
    $canvas.Viewport.ComputeProjection()
    $startPivot = $attr.Pivot
    $code.Select(1, 4)
    foreach ($dx in 40, -60, 0) {
        $attr.Pivot = [Drawing.PointF]::new(($startPivot.X+$dx), ($startPivot.Y+$dx))
        $attr.ExpireLayout()
        $attr.PerformLayout()
        $box = $attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
        $corner = [Drawing.Point]::Round($canvas.Viewport.ProjectPoint($box.Location))
        $end = [Drawing.Point]::Round($canvas.Viewport.ProjectPoint([Drawing.PointF]::new($box.Right,$box.Bottom)))
        Assert-Slg ($editor.Top -eq $corner.Y -and $editor.Left -eq $corner.X -and $editor.Bottom -eq $end.Y) "Detached inline editor"
        Assert-Slg (!$editor.Region.IsVisible(0,0) -and !$editor.Region.IsVisible(44,20) -and !$editor.Region.IsVisible(62,20)) "Editor covered the canvas frame or divider"
        Assert-Slg ($code.SelectionLength -eq 4) "Moving lost selection"
        foreach ($b in $editor.Controls | Where-Object { $_ -is [Windows.Forms.Button] }) {
            Assert-Slg (!$b.Visible -and $b.Height -eq 0) "Inline editor must have no toolbar"
        }
        $bmp = [Drawing.Bitmap]::new($editor.Width,$editor.Height)
        try { $editor.DrawToBitmap($bmp,$editor.ClientRectangle) } finally { $bmp.Dispose() }
    }
    # Exercise the same parent preview route that forwards typing to Rhino.
    $parent = [Windows.Forms.Form]::new()
    $parent.KeyPreview = $true
    $parent.Controls.Add($canvas)
    $script:escaped = 0
    $parent.add_KeyDown({ $script:escaped++ })
    $process = [Windows.Forms.Control].GetMethod('ProcessKeyMessage',36)
    foreach ($key in [Windows.Forms.Keys]::A,[Windows.Forms.Keys]::D7,[Windows.Forms.Keys]::Delete) {
        $msg = [Windows.Forms.Message]::Create($code.Handle,0x100,[IntPtr][int]$key,[IntPtr]0)
        [void]$process.Invoke($code,@($msg))
    }
    Assert-Slg ($script:escaped -eq 0) "Editor forwarded typing to host"
    $probe = [Windows.Forms.TextBox]::new()
    $parent.Controls.Add($probe)
    [void]$process.Invoke($probe,@($msg))
    Assert-Slg ($script:escaped -eq 1) "Preview test failed to detect ordinary forwarded key"
    $parent.Controls.Remove($canvas)
    $parent.Dispose()
    $code.Text = "bad("
    $editor.GetType().GetMethod('ApplyCode',36).Invoke($editor,@())
    Assert-Slg (!$editor.IsDisposed) "Invalid code closed the editor"
    $editor.Finish.Invoke($false)
    Assert-Slg ((Save-SlgBlock) -eq $saved -and $editor.IsDisposed) "Cancel modified the block"
    [void]$attr.RespondToMouseDoubleClick($canvas,$click)
    $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $code.Text = "origin |> rec(3,2) |> move(z)"
    $editor.GetType().GetMethod('ApplyCode',36).Invoke($editor,@())
    Assert-Slg ($editor.IsDisposed -and $block.Params.Output.Count -eq 1) "Apply did not update ports"
    $src = $block.GetType().GetField('source',36).GetValue($block)
    Assert-Slg ($src -ceq "origin`n  |> rec(3, 2)`n  |> move(z)") "Apply did not format"
    Set-SlgCode "// My caption`na = 1`nb = 2`na + b"
    $attr.PerformLayout()
    [void]$attr.RespondToMouseDoubleClick($canvas,$click)
    $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    Assert-Slg ($code.Text.StartsWith('a = 1')) "Title must stay in the header"
    $offset = $code.GetPositionFromCharIndex($code.GetFirstCharIndexFromLine(2)).Y - $code.GetPositionFromCharIndex(0).Y
    Assert-Slg ($offset -eq 60) "Expected two 30px rows at 200%, got $offset"
    $code.Text = "a = 3`nb = 2`na + b"
    $editor.GetType().GetMethod('ApplyCode',36).Invoke($editor,@())
    Assert-Slg ($block.GetType().GetField('source',36).GetValue($block).StartsWith("// My caption`na = 3")) "Run lost the caption"
} finally { $canvas.Dispose() }
Write-Output "Geometry, resize, inline editing, cancel and auto-format passed"
