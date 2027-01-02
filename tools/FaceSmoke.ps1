# Managed diagnostics run headlessly. Use -Native inside an initialized Rhino host.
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
function Assert-FaceFailure([string]$source, [string]$expected) {
    try { [void][Slg.Script]::Compile($source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($expected)) { throw }
        return
    }
    throw "Expected failure for $source"
}
Assert-FaceFailure 'explode()' 'explode(brep: Brep)'
Assert-FaceFailure 'explode(5)' 'explode(brep: Brep)'
Assert-FaceFailure 'rec(10, 20).faces' 'Expected .faces(brep: Brep)'
Assert-FaceFailure 'origin.normal' 'Expected .normal(rectangle: Rectangle)'
Assert-FaceFailure 'normal_at(origin, 0.5, 0.5)' 'surface: Surface'
$empty = [Slg.Script]::Compile('tree([[], []]) |> explode()').Run($null, $library)
if ($empty.Branches.Count -ne 2 -or $empty.Branches['0'].Length -or $empty.Branches['1'].Length) {
    throw 'Empty face branches changed'
}
$box = 'b = rec(2, 3) |> solid_extrude(:Z * 4); '
$ring = 'r = first(planar([circle(5), circle(2)])); '
$checks = @(
    ($box + 'len(b.faces) == 6 and len(explode(b)) == 6')
    ($box + 'ordered = b.faces |> sort_by(f -> f.area); abs(first(ordered).area - 6) < 0.0001 and abs(last(ordered).area - 12) < 0.0001')
    ($box + 'len(filter(b.faces, f -> f.area > 7)) == 4')
    ($box + 'len(filter(b.faces, f -> dot(f.normal, :Z) > 0.99)) == 1 and len(filter(b.faces, f -> f.normal.z < -0.99)) == 1')
    ($box + 'all(map(b.faces, f -> dot(f.normal, normal_at(f, 0.5, 0.5)) > 0.999))')
    ($ring + 'abs(first(r.faces).area - 21 * pi) < 0.0001 and abs(r.normal.z) > 0.999')
    's = line(origin, point(1, 0)) |> extrude(:Z); abs(s.normal.y) > 0.999'
    'm = mesh(rec(1, 2).corners, [[0, 1, 2, 3]]); len(first(m.faces)) == 4'
)
foreach ($source in $checks) {
    $scriptBlock = [Slg.Script]::Compile($source)
    if ($scriptBlock.InputNames($library.Keys).Count) { throw "Unexpected input for $source" }
    if ($Native -and $scriptBlock.Run($null, $library) -ne $true) { throw "Native face failure for $source" }
}
Write-Output 'Face diagnostics, empty branches and workflow compilation passed'
if ($Native) {
    Assert-FaceFailure ($box + 'b.normal') 'Use .faces to pick one'
    Assert-FaceFailure ($ring + 'normal_at(r, 0.5, 0.5)') 'outside the trimmed face'
    Write-Output 'Native face area, sort, filter, orientation, trim and mesh checks passed'
}
