# Run in a fresh PowerShell 7 process after building Release. No Rhino UI.
param([string]$Rhino = "C:/Program Files/Rhino 8")
$ErrorActionPreference = "Stop"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1)

function Test-ShapeValues([string]$source, [double[]]$expected) {
    $actual = @([Slg.Script]::Compile($source).Run($null, $library))
    if ($actual.Count -ne $expected.Count) { throw "Unexpected count for $source" }
    for ($i = 0; $i -lt $expected.Count; $i++) {
        if ($actual[$i] -isnot [double] -or ![double]::IsFinite($actual[$i]) -or
            [Math]::Abs($actual[$i] - $expected[$i]) -gt 1e-8) {
            throw "$source returned $($actual[$i]), expected $($expected[$i]) at index $i"
        }
    }
}

Test-ShapeValues 'p = world_yz; r = p |> rec(2, 4); [r.center.x, r.center.y, r.center.z]' @(0,1,2)
Test-ShapeValues 'p = world_yz; c = p |> circle(2); [c.plane.z.x, c.radius]' @(1,2)
Test-ShapeValues 'a = arc(2,90deg); [a.radius, a.length, a.end.y, a.diameter]' @(2,([Math]::PI),2,4)
Test-ShapeValues 'a = arc(origin, 2,90deg); b = move(a,x,4); [a.center.x,b.center.x]' @(0,4)
Test-ShapeValues 'e = ellipse(3,2); [e.radius_x, e.radius_y, e.area / pi, move(e,z,4).center.z]' @(3,2,6,4)
Test-ShapeValues 's = sphere(point(1,2,3),3); [s.area/pi,s.volume/pi,s.diameter,move(s,x,4).center.x,s.center.x]' @(36,36,6,5,1)
Test-ShapeValues 'b = box(2,3,4); [b.width,b.depth,b.height,b.area,b.volume,b.center.z,sum(b.corners.z)]' @(2,3,4,52,24,2,16)
Test-ShapeValues 'i = interval(-2,2); box(world_xy,i,i,i).volume' 64
Test-ShapeValues 'b = box(2,3,4); [move(b,1,2,3).center.z,b.center.z]' @(5,2)
Test-ShapeValues 'd = interval(4,2); [d.start,d.end,d.min,d.max,d.mid,d.length]' @(4,2,2,4,3,-2)
Test-ShapeValues 'c = circle(2) |> cylinder(5); [c.area/pi,c.volume/pi,c.center.z,c.height,c.axis.z]' @(28,20,2.5,5,1)
Test-ShapeValues 'c = cylinder(world_yz,2,4); [move(c,x,4).center.x,c.center.x]' @(6,2)
$inputs = [Collections.Generic.Dictionary[string,object]]::new()
$inputs.Add('tube', [Rhino.Geometry.Cylinder]::new([Rhino.Geometry.Circle]::new(2.0)))
if ([Slg.Script]::Compile('tube.radius').Run($inputs,$library) -ne 2) { throw 'Infinite cylinder radius lost' }
foreach ($property in 'area','volume','height','center') {
    try { [void][Slg.Script]::Compile("tube.$property").Run($inputs,$library) }
    catch { if ($_.Exception.ToString().Contains('Give it a height')) { continue }; throw }
    throw "Accepted .$property on an infinite cylinder"
}
Test-ShapeValues 'box([1,2,3], [4,5], 1).volume' @(4,10,15)
foreach ($bad in 'box(1,0,1)', 'arc(2,361deg)', 'sphere(-2)', 'ellipse(0,2)', 'cylinder(1,0)',
                  'interval(1,1e308 * 2)', 'box(interval(1,0),interval(1,2),interval(1,2))') {
    try { [void][Slg.Script]::Compile($bad).Run($null, $library) }
    catch { if ($_.Exception.ToString() -match 'Expected|must be positive|must increase|finite number') { continue }; throw }
    throw "Accepted invalid input $bad"
}
Write-Output 'SLG shape checks passed for rotated planes, intervals, arcs, ellipses, spheres, cylinders and boxes.'
