# Default checks run in plain PowerShell. Use -Native only in a Rhino-enabled process.
param([string]$Rhino = 'C:/Program Files/Rhino 8', [switch]$Native,
      [string]$Bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0")
$ErrorActionPreference = 'Stop'
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1)
function Assert-SurfaceFailure([string]$Source, [string]$Expected) {
    try { [void][Slg.Script]::Compile($Source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($Expected)) { throw }
        return
    }
    throw "Expected a diagnostic for $Source"
}
Assert-SurfaceFailure 'loft([circle(2)])' 'two sections'
Assert-SurfaceFailure 'loft([circle(2),circle(3)], true)' 'three sections'
Assert-SurfaceFailure 'loft([circle(2),circle(3)], 1)' 'Boolean'
Assert-SurfaceFailure 'loft([[],circle(1)])' 'two sections'
Assert-SurfaceFailure 'planar(line(origin,point(0,1)))' 'closed'
Assert-SurfaceFailure 'planar(rec(3,4),0)' 'tolerance must be positive'
Assert-SurfaceFailure 'sweep(origin, circle(1))' 'rail: Curve'
Assert-SurfaceFailure 'sweep(line(origin,point(0,1)), circle(1), -1)' 'tolerance must be positive'
Assert-SurfaceFailure 'sweep(tree([[],[]]), tree([[],[],[]]))' 'path mismatch'
Assert-SurfaceFailure 'subdivide_uv(origin,1,3)' 'surface: Surface'
Assert-SurfaceFailure 'subdivide_uv(origin,1.1,3)' 'whole number'
$empty = [Slg.Script]::Compile('loft(tree([[],[]]))').Run($null, $library)
if ($empty.Branches.Count -ne 2 -or $empty.Branches['0'].Length -or $empty.Branches['1'].Length) {
    throw 'Empty profile paths changed'
}
Write-Output 'Surface argument checks, profile grouping and empty branches passed'

$checks = @(
    'abs(extrude(rec(2,3),:Z * 2).area - 20) < 0.00001'
    'abs(extrude(polyline([origin,point(2,0),point(2,3)]),:Z * 2).area - 10) < 0.00001'
    'p = fillet(rec(2,3),0.2); abs(extrude(p,:Z * 2).area - 2 * p.length) < 0.00001'
    'abs(first(planar(rec(3,4))).area - 12) < 0.00001'
    'abs(sum(planar([rec(4,4),rec(point(1,1),1,1)]).area) - 15) < 0.00001'
    'a = line(origin,point(0,3)); abs(sum(loft([a,move(a,:X,4)]).area) - 12) < 0.00001'
    'r = line(origin,point(4,0)); abs(sum(sweep(r,line(origin,point(0,3))).area) - 12) < 0.00001'
    # Two rails, rows that decide u, and evaluation on surfaces that face the same way as their normals.
    'a = line(origin,point(0,0,5)); b = move(a,:X,4); abs(sum(sweep(a,b,line(origin,point(4,0))).area) - 20) < 0.00001'
    's = surface([[origin,point(0,1),point(0,2)],[point(5,0),point(5,1),point(5,2)]]); distance(surface_at(s,1,0),point(5,0)) < 0.00001 and abs(s.area - 10) < 0.00001'
    'abs(surface([origin,point(4,0),point(0,3)]).area - 6) < 0.00001'
    'abs(ruled(line(origin,point(4,0)),line(point(0,3),point(4,3))).area - 12) < 0.00001'
    'abs(revolve(line(point(2,0),point(2,0,3)),line(origin,point(0,0,1)),90deg).area - 3 * pi) < 0.0001'
    's = surface([origin,point(4,0),point(4,2),point(0,2)]); uv = surface_uv(s,point(1,1,7)); distance(surface_at(s,first(uv),last(uv)),point(1,1)) < 0.00001'
    's = surface([origin,point(4,0),point(4,2),point(0,2)]); f = surface_frame(s,0.5,0.5); dot(f.z,normal_at(s,0.5,0.5)) > 0.999 and distance(f.origin,point(2,1)) < 0.00001'
    's = surface([origin,point(4,0),point(4,2),point(0,2)]); abs(sum(isocurve(s,"u",0.5).length) + sum(isocurve(s,"v",0.5).length) - 6) < 0.00001'
    'r = first(planar([rec(4,4),rec(point(1,1),2,2)])); len(isocurve(r,"u",0.5)) == 2 and abs(sum(isocurve(r,"v",0.5).length) - 2) < 0.00001'
    'rows = divide_surface(surface([origin,point(4,0),point(4,2),point(0,2)]),4,2); len(rows) == 5 and len(first(rows)) == 3 and abs(sum(surface(rows).area) - 8) < 0.00001'
    's = extrude(line(origin,point(3,0)), :Z * 4); panels = subdivide_uv(s,2,3); len(panels) == 2 and len(first(panels)) == 3 and abs(sum(flatten(panels.area)) - 12) < 0.00001'
)
foreach ($check in $checks) { [void][Slg.Script]::Compile($check) }
if ($Native) {
    foreach ($check in $checks) {
        if ([Slg.Script]::Compile($check).Run($null,$library) -ne $true) { throw "Surface check failed: $check" }
    }
    Assert-SurfaceFailure 'subdivide_uv(first(planar(circle(3))),2,2)' 'untrimmed'
    Assert-SurfaceFailure 'subdivide_uv(extrude(line(origin,point(3,0)),:Z),101,100)' '10000 panels'
    Write-Output 'Native loft, sweep, planar holes and UV areas passed'

    # GH_Surface wraps both SLG surfaces and single-face Breps. Test the
    # actual wire, including its editor hints and the trimmed region's hole.
    $gh = "$Rhino/Plug-ins/Grasshopper"
    foreach ($file in "$Rhino/System/Eto.dll", "$gh/GH_IO.dll", "$gh/Grasshopper.dll") {
        [void][Reflection.Assembly]::LoadFrom($file)
    }
    $doc = [Grasshopper.Kernel.GH_Document]::new()
    try {
        $source = [Slg.BlockComponent]::new()
        $sink = [Slg.BlockComponent]::new()
        $apply = [Slg.BlockComponent].GetMethod('ApplySource',36)
        foreach ($block in $source,$sink) { $block.CreateAttributes() }
        [void]$apply.Invoke($source,@(@'
wall = extrude(rec(2,3),:Z * 2)
panel = first(flatten(subdivide_uv(extrude(line(origin,point(3,0)),:Z * 2),2,2)))
ring = first(planar([rec(4,4),rec(point(1,1),1,1)]))
out { wall: wall, panel: panel, ring: ring }
'@))
        [void]$apply.Invoke($sink,@(@'
in { wall: Surface, panel: Surface, ring: Brep }
abs(wall.area - 20) < 0.00001 and abs(panel.area - 1.5) < 0.00001 and abs(ring.area - 15) < 0.00001
'@))
        foreach ($block in $source,$sink) { [void]$doc.AddObject($block,$false) }
        foreach ($i in 0..2) { $sink.Params.Input[$i].AddSource($source.Params.Output[$i]) }
        $doc.Enabled = $true
        $doc.NewSolution($true)
        foreach ($block in $source,$sink) {
            $errors = $block.RuntimeMessages([Grasshopper.Kernel.GH_RuntimeMessageLevel]::Error)
            if ($errors.Count) { throw "Surface wire failed: $errors" }
        }
        $hints = [Slg.BlockComponent].GetMethod('EditorTypes',36).Invoke($sink,@())
        if ($hints['wall'] -ne 'Surface' -or $hints['panel'] -ne 'Surface' -or $hints['ring'] -ne 'Brep') {
            throw 'Surface wire editor hints disagree with runtime values'
        }
        if ($sink.Params.Output[0].VolatileData.get_FirstItem($true).Value -ne $true) {
            throw 'Area changed on direct surface or Brep wires'
        }
        Write-Output 'Native surface and trimmed Brep wires, areas and editor hints passed'
    } finally { $doc.Dispose() }
}
