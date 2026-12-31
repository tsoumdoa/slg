# Run in PowerShell 7 after a Release build. Exercises RhinoCommon structs
# headlessly, with no Rhino window, document or global installation.
param([string]$Rhino = 'C:/Program Files/Rhino 8')
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1000)

function Test-PlaneResult([string]$source, [double[]]$expected) {
    $scriptBlock = [Slg.Script]::Compile($source)
    if ($scriptBlock.InputNames($library.Keys).Count) { throw "Unexpected inputs in $source" }
    $values = @($scriptBlock.Run($null, $library))
    if ($values.Count -ne $expected.Count) { throw "Unexpected result count in $source" }
    for ($i = 0; $i -lt $values.Count; $i++) {
        if ($values[$i] -isnot [double] -or ![double]::IsFinite($values[$i]) -or
            [Math]::Abs($values[$i] - $expected[$i]) -gt 1e-9) {
            throw "$source at $i returned $($values[$i]), expected $($expected[$i])"
        }
    }
}

function Test-PlaneError([string]$source, [string]$part) {
    $program = [Slg.Script]::Compile($source)
    try { [void]$program.Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($part)) { throw }
        return
    }
    throw "Expected an error for $source"
}

# The frame is rotated. Its X points up and its Z points along world Y.
Test-PlaneResult @'
p = plane(point(1, 2, 3), z * 5, x + z)
a = p |> p.x |> 60mm
b = p |> :Y |> 60mm
c = p |> move(60mm)
[p.origin.z, a.origin.z, a.origin.y, b.origin.y, b.origin.z, c.origin.y, c.origin.z]
'@ @(3, 63, 2, 62, 3, 62, 3)

Test-PlaneResult @'
plane = plane(origin) |> rotate(90deg)
a = plane |> plane.x |> 60
b = plane |> :Z |> 60
[a.origin.x, a.origin.y, a.origin.z, b.origin.x, b.origin.y, b.origin.z]
'@ @(0,60,0,0,0,60)
Test-PlaneResult 'q = plane(origin) |> rotate(90deg); t = q |> q.x |> 60 |> :Z |> 10; [t.origin.x, t.origin.y, t.origin.z]' @(0,60,10)
Test-PlaneResult 'q = plane(origin, x); t = q |> local_point(1,2,3); [t.x,t.y,t.z]' @(3,1,2)
Test-PlaneResult 'p = plane(origin, vector(1,2,3)); [p.x.length,p.y.length,p.z.length,dot(p.x,p.z),dot(cross(p.x,p.y),p.z)]' @(1,1,1,0,1)
Test-PlaneResult 'p = plane(point(1,2,3)) |> rotate(90deg,:Y); [p.x.z,p.z.x,p.origin.z]' @(-1,1,3)
Test-PlaneResult 'a = decompose_plane(world_zx); [at(a,0).x,at(a,1).z,at(a,2).x,at(a,3).y]' @(0,1,1,1)
Test-PlaneResult 'q = world_yz |> local_point(3,5); [q.x,q.y,q.z]' @(0,3,5)
Test-PlaneResult 'origin |> move(vector(0,0,8), -1m).z' -1000
Test-PlaneResult 'v = vector(0,4,0); l = origin |> line(v,-300); [l.mid.y,l.end.y,l.length]' @(-150,-300,300)
Test-PlaneResult 'p = world_xy |> move(1,2,3); [p.origin.x,p.origin.y,p.origin.z]' @(1,2,3)
Test-PlaneResult 'world_xy |> move(:X, [2,4,8]).origin.x' @(2,4,8)
Test-PlaneResult 'origin |> move(vector(1,2,3)).y' 2
Test-PlaneResult 'circle(1) |> move(x, 3).center.x' 3
Test-PlaneResult 'move(line(origin,point(2,3)), :Z, 4).end.z' 4
Test-PlaneError 'plane(origin, x, -x)' 'parallel'
Test-PlaneError 'plane(origin, vector(0,0))' 'nonzero'
Test-PlaneError 'move(origin, 20)' 'move(geometry'
Test-PlaneError 'move(origin, vector(0,0), 1)' 'nonzero'
Test-PlaneError 'rotate(world_xy, 1e308 * 10)' 'finite rotation'
Write-Output 'Plane frames, local/world shifts, overloads, rotations and invalid directions passed.'
