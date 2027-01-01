# Run from a fresh PowerShell 7 process. -Native requires an initialized Rhino kernel.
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
catch { if (!$_.Exception.ToString().Contains('Expected explode(')) { throw } }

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
    if ($Native -and $scriptBlock.Run($null,$library) -ne $true) { throw $check }
}
Write-Output 'Mesh face diagnostics, empty selection and pipeline compilation passed'
if (!$Native) { return }

try { [void][Slg.Script]::Compile($prefix + 'm.normal').Run($null,$library); throw 'Accepted multi-face normal' }
catch { if (!$_.Exception.ToString().Contains('.face_normals')) { throw } }
$original = [Slg.Script]::Compile($build).Run($null,$library)
try {
    for ($i=0; $i -lt $original.Vertices.Count; $i++) {
        [void]$original.VertexColors.Add([Drawing.Color]::FromArgb(20+$i,40,60))
        [void]$original.TextureCoordinates.Add([single]($i / 8), [single]0)
    }
    $pieces = $library['explode'].Invoke([object[]]@($original))
    if (!$pieces[0].Vertices.UseDoublePrecisionVertices -or $pieces[0].VertexColors[0].R -ne 21 -or
        $pieces[0].TextureCoordinates[0].X -ne 0.125 -or $pieces[1].VertexColors[1].R -ne 26) {
        throw 'Lost precision, color or UV on extraction'
    }
    [void]$pieces[0].Vertices.SetVertex(0,[Rhino.Geometry.Point3d]::new(100,0,0))
    if ($original.Vertices.Point3dAt(1).X -ne 3) { throw 'Extracted face changed source' }
} finally {
    foreach ($piece in $pieces) { $piece.Dispose() }
    $original.Dispose()
}
Write-Output 'Native mesh face area, orientation, filtering, bounds, vertex channels and independence passed'
