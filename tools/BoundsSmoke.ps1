# Appends to analytic curve checks and reuses their library and assertions.
param([string]$Rhino = 'C:/Program Files/Rhino 8', [switch]$Native)
. "$PSScriptRoot/CurveSmoke.ps1" -Rhino $Rhino
Assert-CurveValue 'points = [point(-4,2),point(6,4)]; points |> bounds().width' @(0,0)
Assert-CurveValue 'points = [point(-4,2),point(6,4)]; points |> bounds_all().width' 10
Assert-CurveValue '[[point(-2,0)],[],[rec(4,3),circle(1)]] |> bounds_all().width' 6
Assert-CurveValue 'bounds_all([]) |> len()' 0
Assert-CurveValue 'bounds_all([[],[]]) |> len()' 0
Assert-CurveValue 'tree([[origin,point(1,1)],[],[circle(1)]]) |> bounds_all() |> len() |> flatten()' @(1,0,1)
Assert-CurveValue 'tree([[[origin,point(1,1)]],[[circle(2)]]]) |> bounds_all() |> branch([1,0]) |> first().width' 4
Assert-CurveValue 'p = rotate(plane(point(17,6,8)),30deg); b = rec(p,5,2) |> bounds(p); [b.width,b.depth,b.height,b.center.z]' @(5,2,0,8)
Assert-CurveValue 'p = rotate(world_xy,60deg); b = bounds_all([rec(p,5,2),circle(p,2)],p); [b.width,b.depth,b.height]' @(7,4,0)
Assert-CurveValue 'p = world_yz; bounds([box(p,3,4,5),cylinder(p,2,6),ellipse(p,3,2),arc(p,2,180deg)],p).width' @(3,4,6,4)
Assert-CurveValue 'bounds(line(origin,point(1,3)),[world_xy,world_yz]).width' @(1,3)
Assert-CurveFailure 'bounds_all([origin,1])' 'finite geometric object'
Assert-CurveFailure 'bounds_all([origin],:X)' 'plane'
Assert-CurveFailure 'bounds(origin,0)' 'plane'
Write-Output 'Bounding box reductions, explicit frames, empty branches and matching passed'
if ($Native) {
    Assert-CurveValue 's = rec(2,3) |> solid_extrude(:Z * 4); b = s.faces |> bounds_all(world_yz); [b.width,b.depth,b.height]' @(3,4,2)
    Assert-CurveValue 'm = mesh(rec(3,4).corners,[[0,1,2,3]]); m |> explode() |> bounds_all().width' 3
    Write-Output 'Native Brep and mesh face bounding boxes passed'
}
