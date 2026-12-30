# Real GH sliders, ports and archives. Only -Native runs kernel-dependent expressions.
param([string]$Rhino='C:/Program Files/Rhino 8',
      [string]$OutputDirectory="$PSScriptRoot/../artifacts/Examples", [switch]$Native)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ExampleArchive.ps1"
$folder=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$gh="$Rhino/Plug-ins/Grasshopper"
$bin="$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll","$Rhino/System/Eto.dll","$gh/GH_IO.dll",
    "$gh/Grasshopper.dll","$bin/Slg.Core.dll","$bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
function New-Control($name,$low,$high,$value,$digits,$x,$y) {
    $s=[Grasshopper.Kernel.Special.GH_NumberSlider]::new()
    $s.CreateAttributes()
    $s.NickName=$name
    $s.Slider.DecimalPlaces=$digits
    $s.Slider.Maximum=$high
    $s.Slider.Minimum=$low
    $s.SetSliderValue($value)
    $s.Attributes.Pivot=[Drawing.PointF]::new($x,$y)
    $s.Attributes.PerformLayout()
    return $s
}
function New-CodePanel($name,$left,$y) {
    $c=[Slg.BlockComponent]::new()
    $c.CreateAttributes()
    $code=[IO.File]::ReadAllText("$PSScriptRoot/../examples/$name.slg").TrimEnd()
    [void]$c.GetType().GetMethod('ApplySource',36).Invoke($c,@($code))
    if ($name -eq 'helix') {
        $c.GetType().GetField('codeWidth',36).SetValue($c,[single]420)
        $c.GetType().GetField('codeHeight',36).SetValue($c,[single]290)
        $c.Attributes.ExpireLayout()
    }
    if ($name -eq 'face-picker') {
        $c.GetType().GetField('codeWidth',36).SetValue($c,[single]340)
        $c.GetType().GetField('codeHeight',36).SetValue($c,[single]260)
        $c.Attributes.ExpireLayout()
    }
    $c.Attributes.PerformLayout()
    $c.Attributes.Pivot=[Drawing.PointF]::new(($left-$c.Attributes.Bounds.Left),$y)
    $c.Attributes.ExpireLayout()
    $c.Attributes.PerformLayout()
    return $c
}
function Get-SelectionBranch($outputs) {
    $branch=@{}
    foreach ($entry in $outputs.GetEnumerator()) {
        $tree=$entry.Value
        if ($tree -isnot [Slg.Tree] -or ($tree.Branches.Keys -join ',') -cne '0') {
            throw "Expected one branch at {0} for $($entry.Key)"
        }
        $branch[$entry.Key]=$tree.Branches['0']
    }
    return $branch
}
function Write-Helix {
    $controls=@(
        New-Control layers 8 48 28 0 28 125
        New-Control twist -270 270 155 0 28 178
        New-Control waist 0 54 35 0 28 231
    )
    $lamp=New-CodePanel helix 245 205
    $values=[Collections.Generic.Dictionary[string,object]]::new()
    for ($i=0;$i -lt $controls.Count;$i++) {
        $slider=$controls[$i]
        $port=$lamp.Params.Input[$i]
        if ($port.NickName -cne $slider.NickName) { throw 'Helix input order changed' }
        $port.AddSource($slider)
        $values.Add($slider.NickName,[double]$slider.CurrentValue)
    }
    $parts=$controls+@($lamp)
    $archive=New-ExampleArchive helix ($parts.Count+3)
    $list=$archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
    for ($i=0;$i -lt $parts.Count;$i++) {
        $part=$parts[$i]
        $entry=$list.CreateChunk('Object',$i)
        $entry.SetGuid('GUID',$part.ComponentGuid)
        $entry.SetString('Name',$part.Name)
        if (!$part.Write($entry.CreateChunk('Container'))) { throw "Write Helix object $i" }
    }
    Add-ExampleViewers $list helix @($lamp)
    $path=Join-Path $folder 'helix.gh'
    if (!$archive.WriteToFile($path,$true,$false)) { throw 'Write Helix' }
    $read=[GH_IO.Serialization.GH_Archive]::new()
    if (!$read.ReadFromFile($path)) { throw 'Read Helix' }
    $list=$read.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
    Test-ExampleViewers $list helix $parts.Count
    $reader=$list.FindChunk('Object',3).FindChunk('Container')
    $script=[Slg.Script]::Compile($reader.GetString('SlgSource'))
    $lib=[Slg.Geometry]::Library(1000)
    foreach ($angle in 155,43,-270) {
        $values['twist']=[double]$angle
        $out=$script.RunOutputs($values,$lib)
        $top=$out['fins'][-1]
        if ($out['fins'].Length -ne 28 -or $top.Plane.Origin.Z -ne 346 -or
            [Math]::Abs($top.Plane.XAxis.X-[Math]::Cos($angle*[Math]::PI/180)) -gt 1e-9 -or
            $out['diffuser'].Radius -ne 36 -or $out['base'].Radius -ne 86) { throw "Helix failed at $angle degrees" }
    }
    Write-Output "$path verified (3 sliders, 28 fins, 3 viewers)"
}
Write-Helix
foreach ($mode in 'mesh','solid') {
    $meshMode=$mode -eq 'mesh'
    $name=if ($meshMode) { 'mesh-faces' } else { 'slider-faces' }
    $controls=@(
        New-Control width 2000 8000 4000 0 35 92
        if ($meshMode) {
            New-Control depth 1500 5000 3000 0 35 145
            New-Control rise 0 4000 1000 0 35 198
        } else {
            New-Control depth 1500 5000 2500 0 35 126
            New-Control radius 0 700 250 0 35 160
            New-Control height 500 6000 3000 0 35 194
        }
        New-Control minArea 0 40 5 2 580 315
        New-Control minZ -1 1 0.9 2 580 355
    )
    $shapeBlock=if ($meshMode) { New-CodePanel slider-mesh 255 145 }
    else { New-CodePanel slider-profile 255 145 }
    $picker=New-CodePanel face-picker 850 235
    $sources=@{geometry=$shapeBlock.Params.Output[-1]}
    foreach ($s in $controls) { $sources[$s.NickName]=$s }
    foreach ($panel in $shapeBlock,$picker) {
        foreach ($port in $panel.Params.Input) {
            if ($port.NickName -cne 'lib') { $port.AddSource($sources[$port.NickName]) }
        }
    }
    $objects=$controls+@($shapeBlock,$picker)
    $archive=New-ExampleArchive $name ($objects.Count+1)
    $list=$archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
    for ($i=0;$i -lt $objects.Count;$i++) {
        $part=$objects[$i]
        $entry=$list.CreateChunk('Object',$i)
        $entry.SetGuid('GUID',$part.ComponentGuid)
        $entry.SetString('Name',$part.Name)
        if (!$part.Write($entry.CreateChunk('Container'))) { throw "Write $i" }
    }
    Add-ExampleViewers $list $name @($picker)
    $path=Join-Path $folder "$name.gh"
    if (!$archive.WriteToFile($path,$true,$false)) { throw 'Write example' }
    $archive=[GH_IO.Serialization.GH_Archive]::new()
    if (!$archive.ReadFromFile($path)) { throw 'Read example' }
    $list=$archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
    $values=[Collections.Generic.Dictionary[string,object]]::new()
    Test-ExampleViewers $list $name $objects.Count
    $programs=@()
    for ($i=0;$i -lt $objects.Count;$i++) {
        $part=[Activator]::CreateInstance($objects[$i].GetType())
        $part.CreateAttributes()
        $reader=$list.FindChunk('Object',$i).FindChunk('Container')
        if (!$part.Read($reader) -or $part.InstanceGuid -ne $objects[$i].InstanceGuid) { throw "Read $i" }
        if ($part -is [Slg.BlockComponent]) {
            $programs += [Slg.Script]::Compile($reader.GetString('SlgSource'))
            foreach ($port in $part.Params.Input) {
                if ($port.NickName -ceq 'lib') { continue }
                if ($port.SourceCount -ne 1 -or $port.Sources[0].ProxyGuid -ne $sources[$port.NickName].InstanceGuid) {
                    throw "Wire mismatch on $($port.NickName)"
                }
            }
        } else {
            if ($part.CurrentValue -ne $controls[$i].CurrentValue) { throw 'Slider changed' }
            $values.Add($part.NickName,[double]$part.CurrentValue)
        }
    }
    $lib=[Slg.Geometry]::Library(1000)
    $expected=if ($meshMode) { '4000,3000,1000,5,0.9' } else { '4000,2500,250,3000,5,0.9' }
    if (($values.Values -join ',') -ne $expected) { throw "Slider defaults $($values.Values -join ',')" }
    Write-Output "$path verified ($($controls.Count) sliders, 2 blocks, 1 viewer, $($controls.Count+2) wires, kernel execution requires -Native)"
    if ($meshMode) {
        $points=$programs[0]
        $source=[IO.File]::ReadAllText("$PSScriptRoot/../examples/slider-mesh.slg")
        $box=[Slg.Script]::Compile($source.Replace('mesh(pts, ids)','bounds_all(pts)')).Run($values,$lib)
        if ($box.X.Length -ne 4000 -or $box.Y.Length -ne 3000 -or $box.Z.Length -ne 1000) { throw 'Mesh extents changed' }
        if ($Native) {
            $values['geometry']=$points.RunOutputs($values,$lib)['R']
            $selected=Get-SelectionBranch ($programs[1].RunOutputs($values,$lib))
            if ($selected['kept'].Length -ne 1 -or [Math]::Abs($selected['areas'][0]-6) -gt 0.001) { throw 'Mesh selection changed' }
            $values['minZ']=0.8
            $both=Get-SelectionBranch ($programs[1].RunOutputs($values,$lib))
            if ($both['kept'].Length -ne 2 -or $both['combined'][0].Z.Length -ne 1000) { throw 'Mesh group box changed' }
            $values['geometry']=[Slg.Script]::Compile('with_paths([[0,0],[3,7]], [[geometry],[geometry,geometry]])').Run($values,$lib)
            $sparse=$programs[1].RunOutputs($values,$lib)
            if (($sparse['areas'].Branches.Keys -join ',') -cne '0;0;0,3;7;0,3;7;1') { throw 'Lost source mesh paths' }
            foreach ($row in $sparse['areas'].Branches.Values) {
                if ($row.Length -ne 2 -or [Math]::Abs($row[0]-6) -gt 0.001 -or $row[1] -le $row[0]) {
                    throw 'Expected two area-ranked faces per mesh'
                }
            }
        }
        continue
    }
    $outline=[Slg.Script]::Compile('rec(width * 1mm, depth * 1mm)').Run($values,$lib)
    if ($outline.Area -ne 10000000) { throw 'Dimensions changed' }
    # Run the same selection program on analytic box faces in a fresh process.
    $values['geometry']=[Slg.Script]::Compile('box(4m, 2.5m, 3m)').Run($null,$lib)
    $selected=Get-SelectionBranch ($programs[1].RunOutputs($values,$lib))
    if ($selected['kept'].Length -ne 1 -or $selected['areas'][0] -ne 10 -or
        $selected['smallest'][0].Area -ne 7500000 -or $selected['largest'][0].Area -ne 12000000 -or
        $selected['combined'][0].Center.Z -ne 3000) { throw 'Unexpected box selection' }
    $values['minZ']=-1.0
    $all=Get-SelectionBranch ($programs[1].RunOutputs($values,$lib))
    if ($all['boxes'].Length -ne 6 -or $all['combined'][0].Z.Length -ne 3000) { throw 'Lost box faces' }
    $values['minArea']=20.0
    $none=Get-SelectionBranch ($programs[1].RunOutputs($values,$lib))
    if ($none['combined'].Length -ne 0) { throw 'Expected an empty selection' }
    $values['minArea']=5.0
    $values['minZ']=0.9
    Write-Output 'Analytic face selector passed area ranking, normal, group and empty bounds'
    if ($Native) {
        foreach ($r in 0.0,250.0) {
            $values['radius']=$r
            $values['geometry']=$programs[0].RunOutputs($values,$lib)['solid']
            $selected=Get-SelectionBranch ($programs[1].RunOutputs($values,$lib))
            $area=10-(4-[Math]::PI)*$r*$r/1000000
            if ($selected['kept'].Length -ne 1 -or [Math]::Abs($selected['areas'][0]-$area) -gt 0.001) {
                throw "Unexpected top face for radius $r"
            }
        }
    }
}
