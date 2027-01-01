# These tests exercise analytic Rhino structs without loading a Rhino document.
param([string]$Rhino = 'C:/Program Files/Rhino 8')
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1)

function Assert-CurveValue([string]$Source, [double[]]$Expected) {
    $values = @([Slg.Script]::Compile($Source).Run($null, $library))
    if ($values.Count -ne $Expected.Count) { throw "Unexpected item count for $Source" }
    for ($i = 0; $i -lt $Expected.Count; $i++) {
        if ($values[$i] -isnot [double] -or ![double]::IsFinite($values[$i]) -or
            [Math]::Abs($values[$i] - $Expected[$i]) -gt 1e-9) { throw "Wrong result at item $i for $Source" }
    }
}

function Assert-CurveFailure([string]$Source, [string]$Expected) {
    try { [void][Slg.Script]::Compile($Source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($Expected)) { throw }
        return
    }
    throw "Expected a diagnostic for $Source"
}

Assert-CurveValue 'l = line(origin, point(4,0)); [reverse_curve(l).start.x, l.start.x, l.end.x]' @(4,0,4)
Assert-CurveValue 'arc(2,90deg) |> point_at([0,0.5,1]).x' @(2,([Math]::Sqrt(2)),0)
Assert-CurveValue 'e = ellipse(point(4,0),3,2); [e.start.x, e.end.x, point_at(e,0.75).y]' @(7,7,-2)
Assert-CurveValue 'r = rec(point(2,3),6,7); [r.start.y, r.end.y]' @(3,3)
Assert-CurveValue 'circle([1,2,3]).start.x' @(1,2,3)
Assert-CurveValue 'bounds(arc(2,270deg)).depth' 4
Assert-CurveValue 'bounds(arc(2,90deg)).width' 2
Assert-CurveValue 'bounds(ellipse(world_yz,3,2)).height' 4
Assert-CurveValue 'bounds(line(origin, point(-2,-3))).depth' 3
Assert-CurveValue 'bounds(rec(2,3)).height' 0
Assert-CurveValue 'bounds(circle(4)).depth' 8
Assert-CurveValue 'bounds(cylinder(2,4)).height' 4
Assert-CurveValue 'bounds(box(2,3,4)).height' 4
Assert-CurveValue 'bounds(sphere(2)).height' 4
Assert-CurveValue 'bounds(point(2,3)).center.y' 3
$closed = [Slg.Script]::Compile('[arc(2,90deg),arc(2,360deg),ellipse(2,1),line(origin,point(1,1))].closed').Run($null, $library)
if (($closed -join ',') -ne 'False,True,True,False') { throw 'Incorrect closed properties' }
Assert-CurveFailure 'surface_at(origin,0.2,0.5)' 'single-face Brep'
Assert-CurveFailure 'normal_at(origin,-1,0.5)' 'between 0 and 1'
Assert-CurveFailure 'reverse_curve(origin)' 'reverse_curve(curve: Curve)'
Assert-CurveFailure 'bounds(42)' 'bounds(geometry: Geometry'
Write-Output 'Curve endpoints, sampling, reversal, bounds, closure and validation passed'
