# -Native needs Rhino's geometry runtime initialized in the calling process.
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

function Assert-MeshFailure([string]$Source, [string]$Expected) {
    try { [void][Slg.Script]::Compile($Source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($Expected)) { throw }
        return
    }
    throw "Expected failure for $Source"
}

Assert-MeshFailure 'mesh(origin, [0,1,2])' 'list of mesh vertices'
Assert-MeshFailure 'mesh([origin, :X, :Y], [0,1,2])' 'valid mesh vertices'
Assert-MeshFailure 'mesh(rec(1,1).corners, [[0,1,2],[0,2,4]])' 'face 1 needs integer indices from 0 to 3'
Assert-MeshFailure 'mesh(rec(1,1).corners, [[0,1,-1]])' 'integer indices'
Assert-MeshFailure 'mesh(rec(1,1).corners, [0,1,2.5])' 'integer indices'
Assert-MeshFailure 'mesh(rec(1,1).corners, [0,1,2,2])' 'repeats vertex'
Assert-MeshFailure 'mesh(rec(1,1).corners, [0,1])' 'three or four'
Assert-MeshFailure 'mesh(point([0,1,2],0), [0,1,2])' 'degenerate'
Assert-MeshFailure 'mesh(rec(1,1).corners, [0,1,3,2])' 'degenerate'
Assert-MeshFailure 'set_vertex(origin, 0, origin)' 'zero-based vertex index'
Assert-MeshFailure 'triangulate(42)' 'triangulate(mesh)'
Assert-MeshFailure 'flip_mesh(42)' 'flip_mesh(mesh)'
Assert-MeshFailure 'origin.normals' 'mesh for .normals'
Assert-MeshFailure 'origin.face_normals' 'mesh for .face_normals'
$empty = [Slg.Script]::Compile('mesh([], [[0,1,2]])').Run($null, $library)
if ($empty -isnot [object[]] -or $empty.Length) { throw 'Empty input must not produce geometry' }
Write-Output 'Mesh point, index, winding, degeneracy, signature and empty input checks passed'
if (!$Native) { Write-Output 'Native mesh construction and editing skipped'; return }

$quad = 'm = mesh(rec(2,3).corners, [[0,1,2,3]]); '
$checks = @(
    'len(m.faces) == 1 and len(m.vertices) == 4',
    'len(m.normals) == 4 and first(m.face_normals).z == 1',
    'len(triangulate(m).faces) == 2 and len(m.faces) == 1',
    'first(flip_mesh(m).face_normals).z == -1 and first(m.face_normals).z == 1',
    'first(set_vertex(m, 0, point(0,0,1)).vertices).z == 1 and first(m.vertices).z == 0',
    'len(mesh(m.vertices, m.faces).faces) == 1',
    'len(mesh(m.vertices, [[0,1,2],[0,2,3]]).faces) == 2'
)
foreach ($check in $checks) {
    $answer = [Slg.Script]::Compile($quad + $check).Run($null, $library)
    if ($answer -isnot [bool] -or !$answer) { throw $check }
}
Assert-MeshFailure ($quad + 'set_vertex(m, 4, origin)') 'zero-based vertex index'
Assert-MeshFailure ($quad + 'set_vertex(m, 1, origin)') 'face 0 is degenerate'
$tris = 'm = mesh(rec(4,3).corners, [[0,1,2],[0,2,3]]); '
Assert-MeshFailure ($tris + 'set_vertex(m, 2, point(2,0))') 'face 0 is degenerate'
Assert-MeshFailure ($tris + 'set_vertex(m, 2, point(0,2))') 'face 1 is degenerate'
$flatCorner = 'm = mesh(rec(4,3).corners, [0,1,2,3]); triangulate(set_vertex(m,2,point(5,0)))'
Assert-MeshFailure $flatCorner 'is degenerate'
Write-Output 'Native mesh construction, normals, immutable edits and reconstruction passed'
