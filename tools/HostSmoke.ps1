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
