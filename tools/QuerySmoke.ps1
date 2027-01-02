# Analytic checks need only the managed SDK. Use -Native in a Rhino-enabled process.
param([string]$Rhino = 'C:/Program Files/Rhino 8', [switch]$Native)
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1000)

function Assert-Query([string]$source, [double[]]$expected) {
    $actual = @([Slg.Script]::Compile($source).Run($null, $library))
    if ($actual.Count -ne $expected.Count) { throw "Unexpected count $($actual.Count) for $source" }
    for ($i = 0; $i -lt $expected.Count; $i++) {
        if ($actual[$i] -isnot [double] -or ![double]::IsFinite($actual[$i]) -or
            [Math]::Abs($expected[$i] - $actual[$i]) -gt 1e-7) { throw "Unexpected result $actual for $source" }
    }
}

function Assert-QueryFailure([string]$source, [string]$message) {
    try { [void][Slg.Script]::Compile($source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($message)) { throw }
        return
    }
    throw "Missing diagnostic for $source"
}

$a = 'a = line(origin, point(10,0)); '
Assert-Query ($a + 'a |> closest_point(point([-1,4,17],2)).x') @(0,4,10)
Assert-Query 'closest_point(world_yz, point(1,2,3)).x' 0
Assert-Query 'closest_point(rec(8,8), point(3,1)).y' 0
Assert-Query 'closest_point(circle(world_yz,2),point(6,0,2)).z' 2
Assert-Query 'closest_point(sphere(4),point(0,0,-6)).z' -4
Assert-Query ($a + 'a |> intersections(line(point(3,-2),point(3,4))).x') 3
Assert-Query ($a + 'a |> intersections(line(point(14,0),point(2,0))).x') @(2,10)
Assert-Query ($a + 'a |> intersections(line(point(10,0),point(12,0))).x') 10
Assert-Query ($a + 'intersections(a,line(point(9.995,0),point(15,0)),0.01).x') @(9.995,10)
Assert-Query ($a + 'intersections(a,line(point(0,-0.001),point(10,0.001)),0.01).x') 5
$long = 'a = line(origin,point(1000000,0)); '
Assert-Query ($long + 'intersections(a,line(point(0,-4e-9),point(1000000,4e-9)),1e-9).x') 500000
Assert-Query ($long + 'intersections(a,line(origin,point(1000000,8e-9)),1e-9).x') 0
Assert-Query ($long + 'intersections(a,line(point(0,8e-9),point(1000000,0)),1e-9).x') 1000000
Assert-Query ($a + 'len(intersections(a,line(point(11,0),point(12,0))))') 0
Assert-Query ($a + 'b = line(point(3,-2,0.02),point(3,4,0.02)); [len(intersections(a,b)),len(intersections(a,b,0.03))]') @(0,1)
Assert-Query ($a + 'divide_length(a,3).x') @(0,3,6,9,10)
Assert-Query ($a + 'divide_length(a,5).x') @(0,5,10)
Assert-Query ($a + 'divide_length(a,11).x') @(0,10)
Assert-Query 'a = line(origin,point(7,0)); len(divide_length(a,a.length / 100000))' 100001
Assert-QueryFailure 'divide_length(line(origin,point(7,0)),7 / 100001)' '100000'
Assert-Query 'c = circle(2); divide_length(c,c.length / 4).x' @(2,0,-2,0)
Assert-Query 'a = arc(2,90deg); divide_length(a,a.length / 2).y' @(0,([Math]::Sqrt(2)),2)
Assert-QueryFailure 'divide_length(circle(2), 0)' 'length must be positive'
Assert-QueryFailure 'divide_length(circle(2), 0.000001)' '100000'
Assert-QueryFailure 'intersections(circle(2),circle(3),-1)' 'tolerance must be positive'
Assert-QueryFailure 'closest_point(42,origin)' 'Expected closest_point(curve: Curve'
Write-Output 'Closest points, segment crossings, overlaps, tolerances and arc-length divisions passed'

if ($Native) {
    Assert-Query ($a + 'intersections(a,circle(point(5,0),2)).x') @(3,7)
    Assert-Query 'closest_point(ellipse(4,2),point(9,0)).x' 4
    Assert-Query 'divide_length(polyline([origin,point(3,0),point(3,4)]),2).y' @(0,0,1,3,4)
    Write-Output 'Rhino native curve intersections, closest point and division passed'
}
