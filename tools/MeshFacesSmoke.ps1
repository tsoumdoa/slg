# Run from a fresh PowerShell 7 process. Only bounds needs Rhino's kernel: -Native checks it too.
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
$empty = [Slg.Script]::Compile('[] |> explode() |> filter(f -> f.normal.z > 0) |> bounds()').Run($null, $library)
if ($empty -isnot [object[]] -or $empty.Length) { throw 'Expected empty face selection' }
try { [void][Slg.Script]::Compile('explode([1])').Run($null, $library); throw 'Accepted a scalar' }
catch { if (!$_.Exception.ToString().Contains('explode(mesh: Mesh)')) { throw } }

# Quad area 6, reversed triangle area 1. Index order is deliberately non-sequential.
$build = 'mesh([origin,point(3,0),point(3,2),point(0,2),point(5,0),point(7,0),point(5,1)], [[1,2,3,0],[4,6,5]])'
$prefix = "m = $build; parts = m |> explode(); "
$checks = @(
    'len(parts) == 2 and len(first(m.faces)) == 4 and len(last(m.faces)) == 3',
    'len(first(parts).vertices) == 4 and len(last(parts).vertices) == 3 and len(m.vertices) == 7',
    'first(parts).normal.z == 1 and last(parts).normal.z == -1',
    's = parts |> sort_by(f -> f.area); abs(first(s).area - 1) < 0.0001 and abs(last(s).area - 6) < 0.0001',
    'kept = parts |> filter(f -> f.area > 2 and dot(f.normal, :Z) > 0.9); len(kept) == 1 and bounds_all(kept).width == 3',
    'len(bounds(parts)) == 2 and bounds_all(parts).width == 7',
    'flip_mesh(first(parts)).normal.z == -1 and first(parts).normal.z == 1',
    'len(filter(parts, f -> f.area > 10)) == 0'
)
foreach ($check in $checks) {
    $scriptBlock = [Slg.Script]::Compile($prefix + $check)
    if ($scriptBlock.InputNames($library.Keys).Count) { throw "Unexpected input in $check" }
    if (($Native -or $check -notmatch 'bounds') -and $scriptBlock.Run($null,$library) -ne $true) { throw $check }
}
try { [void][Slg.Script]::Compile($prefix + 'm.normal').Run($null,$library); throw 'Accepted multi-face normal' }
catch { if (!$_.Exception.ToString().Contains('.face_normals')) { throw } }
Write-Output 'Mesh face diagnostics, area, orientation, and filtering passed'
