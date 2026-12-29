# Default checks run in plain PowerShell. Use -Native only in a Rhino-enabled process.
param([string]$Rhino = 'C:/Program Files/Rhino 8', [switch]$Native)
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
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
Assert-SurfaceFailure 'loft([[],circle(1)])' 'flat list'
Assert-SurfaceFailure 'planar(line(origin,point(0,1)))' 'closed'
Assert-SurfaceFailure 'planar(rec(3,4),0)' 'positive finite tolerance'
Assert-SurfaceFailure 'sweep(origin, circle(1))' 'curve'
Assert-SurfaceFailure 'sweep(line(origin,point(0,1)), circle(1), -1)' 'positive finite tolerance'
Assert-SurfaceFailure 'sweep(tree([[],[]]), tree([[],[],[]]))' 'path mismatch'
Assert-SurfaceFailure 'subdivide_uv(origin,1,3)' 'single-face Brep'
Assert-SurfaceFailure 'subdivide_uv(origin,1.1,3)' 'integer UV counts'
Assert-SurfaceFailure 'subdivide_uv(origin,101,100)' '10000 panels'
$empty = [Slg.Script]::Compile('loft(tree([[],[]]))').Run($null, $library)
if ($empty.Branches.Count -ne 2 -or $empty.Branches['0'].Length -or $empty.Branches['1'].Length) {
    throw 'Empty profile paths changed'
}
Write-Output 'Surface argument checks, profile grouping and empty branches passed'

$checks = @(
    'abs(first(planar(rec(3,4))).area - 12) < 0.00001'
    'abs(sum(planar([rec(4,4),rec(point(1,1),1,1)]).area) - 15) < 0.00001'
    'a = line(origin,point(0,3)); abs(sum(loft([a,move(a,:X,4)]).area) - 12) < 0.00001'
    'r = line(origin,point(4,0)); abs(sum(sweep(r,line(origin,point(0,3))).area) - 12) < 0.00001'
    's = extrude(line(origin,point(3,0)), :Z * 4); panels = subdivide_uv(s,2,3); len(panels) == 2 and len(first(panels)) == 3 and abs(sum(flatten(panels.area)) - 12) < 0.00001'
)
foreach ($check in $checks) { [void][Slg.Script]::Compile($check) }
if ($Native) {
    foreach ($check in $checks) {
        if ([Slg.Script]::Compile($check).Run($null,$library) -ne $true) { throw "Surface check failed: $check" }
    }
    Assert-SurfaceFailure 'subdivide_uv(first(planar(circle(3))),2,2)' 'untrimmed'
    Write-Output 'Native loft, sweep, planar holes and UV areas passed'
}
