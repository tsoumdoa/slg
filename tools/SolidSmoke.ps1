# By default run only managed checks. -Native requires an initialized Rhino runtime.
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$Bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0",
    [switch]$Native
)
$ErrorActionPreference = 'Stop'
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$Bin/Slg.Core.dll", "$Bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1000)

function Assert-SolidFailure([string]$Source, [string]$Expected) {
    try { [void][Slg.Script]::Compile($Source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($Expected)) { throw }
        return
    }
    throw "Expected failure for $Source"
}

Assert-SolidFailure 'solid_extrude(circle(3), vector(0,0))' 'must not be zero'
Assert-SolidFailure 'solid_extrude(line(origin, point(1,0)), :Z)' 'closed planar profile'
Assert-SolidFailure 'arc(3,180deg) |> solid_extrude(:X)' 'closed planar profile'
Assert-SolidFailure 'solid_extrude(rec(1,2), :Z, 0)' 'tolerance'
Assert-SolidFailure 'cap(point(1,2))' 'surface: Brep'
Assert-SolidFailure 'cap(box(1,1,1), -1)' 'tolerance'
foreach ($op in 'union','intersection','difference') {
    Assert-SolidFailure "box(5,5,5) |> $op(circle(1))" 'a: Brep'
    Assert-SolidFailure "$op(sphere(2), cylinder(3,4), -1)" 'tolerance'
    Assert-SolidFailure "$op(box(5,5,5), sphere(2), 1, 2)" 'a: Brep'
}
$volumes = [Slg.Script]::Compile('box([1,2],3,4).volume').Run($null, $library)
if (($volumes -join ',') -ne '12,24') { throw 'Analytic volume regression' }
Write-Output 'Solid signatures, invalid profiles, tolerance checks and analytic volumes passed'
if (!$Native) { Write-Output 'Native solid construction and Boolean checks skipped'; return }

function Assert-SolidVolume([string]$Source, [double]$Expected) {
    $value = [Slg.Script]::Compile($Source).Run($null, $library)
    if ($value -isnot [double] -or ![double]::IsFinite($value) -or [Math]::Abs($value - $Expected) -gt 1e-4) {
        throw "Volume of $Source should be $Expected, received $value"
    }
}

Assert-SolidFailure 'solid_extrude(rec(2,3), :X)' 'out of the profile plane'
Assert-SolidVolume 'rec(2,3) |> solid_extrude(vector(1,0,-4)).volume' 24
Assert-SolidVolume 'circle(2) |> extrude(:Z * 4) |> cap().volume' (16 * [Math]::PI)
$pair = 'a = box(2,2,2); b = box(point(1,1,1),2,2,2); '
Assert-SolidVolume ($pair + 'sum(union(a,b).volume)') 15
Assert-SolidVolume ($pair + 'sum(intersection(a,b).volume)') 1
Assert-SolidVolume ($pair + 'sum(difference(a,b).volume)') 7
Assert-SolidVolume 'rec(2,3) |> extrude(:Z * 4) |> cap() |> explode() |> len()' 6
Assert-SolidVolume 'union([box(2,2,2), box(point(1,0),2,2,2), box(point(9,0),2,2,2)]) |> len()' 2
Assert-SolidVolume 'sum(union([box(2,2,2), box(point(1,0),2,2,2), box(point(9,0),2,2,2)]).volume)' 20
# Solids far apart never reach the Boolean kernel.
Assert-SolidVolume 'sum(difference(box(2,2,2), box(point(9,0),2,2,2)).volume)' 8
Assert-SolidVolume 'len(intersection(box(2,2,2), box(point(9,0),2,2,2)))' 0
Assert-SolidVolume 'cone(3, 4).volume' (12 * [Math]::PI)
Assert-SolidVolume 'cone(point(0,0,5), 3, 4).center.z' 6
Assert-SolidVolume 'torus(3, 1).volume' (6 * [Math]::PI * [Math]::PI)
Assert-SolidVolume 'extrude(line(origin,point(3,0)), :Z * 2) |> thicken(0.5).volume' 3
Assert-SolidVolume 'extrude(line(origin,point(3,0)), :Z * 2) |> thicken(-0.5).volume' 3
Assert-SolidVolume 'if(fillet_edges(box(4,4,4), 0.5).volume < 64, 1, 0)' 1
Assert-SolidVolume 'if(pipe(arc(3,180deg), 0.5).solid, 1, 0)' 1
Assert-SolidVolume 'if(pipe(circle(3), 0.5).solid, 1, 0)' 1
Assert-SolidVolume 'split_brep(box(4,2,3), plane(point(1,0), :X)) |> cap() |> map(s -> s.volume) |> sum()' 24
Assert-SolidVolume 'split_brep(box(4,2,3), plane(point(9,0), :X)) |> len()' 1
Assert-SolidVolume 'sum(section(box(4,2,3), plane(point(0,0,1), :Z)).length)' 12
Assert-SolidVolume 'len(section(box(4,2,3), plane(point(0,0,9), :Z)))' 0
# Levels at 0.5, 1.5 and 2.5 would be wrong. They lie at multiples of the spacing.
Assert-SolidVolume 'contours(box(point(0,0,0.5),4,2,3), 1) |> map(c -> c.start.z) |> sum()' 6
Assert-SolidVolume 's = solid_extrude(rec(4,3), :Z); [contains(s,point(1,1,0.5)), contains(s,point(5,1,0.5))] |> map(b -> if(b,1,0)) |> sum()' 1
Assert-SolidVolume 'distance(point(9,1,0.5), solid_extrude(rec(4,3), :Z))' 5
Assert-SolidVolume 'len(solid_extrude(rec(4,3), :Z).edges)' 12
Assert-SolidVolume 'if(to_mesh(solid_extrude(rec(4,3), :Z), 1).closed, 1, 0)' 1
Write-Output 'Native solids, capping, volumes and Boolean checks passed'
