# Headless topology integration. Use real GH trees, wrappers and SLG components.
# Replace only the final native mesh allocation with an observable result.
param([string]$Rhino = 'C:/Program Files/Rhino 8')
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SolverSmoke.ps1" -Rhino $Rhino
$readTree = [Slg.BlockComponent].GetMethod('ReadData',40)
$route = [Slg.Geometry].Assembly.GetType('Slg.MeshInput').GetMethod('Route',40)
$describe = [Func[object[],object[],object]]{
    param($points, $faces)
    if ($points.Count -ne 4 -or $points[0] -isnot [Rhino.Geometry.Point3d]) { throw 'Lost vertices' }
    $rows = foreach ($row in $faces) {
        if ($row -isnot [object[]] -or $row[0] -isnot [double]) { throw 'Lost face grouping' }
        $row -join ''
    }
    return "$($points[0].Z)/$($rows -join ',')"
}
function Invoke-TopologyRoute($vertexTree, $faceTree) {
    $v = $readTree.Invoke($null, (,$vertexTree))
    $f = $readTree.Invoke($null, (,$faceTree))
    return $route.Invoke($null, @($v,$f,$describe))
}

# A single list of points plus two face-index lists crosses two wires.
$source = New-SolverBlock 'out { pts: rec(1, 1).corners, ids: [[0,1,2],[2,3,0]] }'
$sink = New-SolverBlock 'out { p: points, f: rows }'
$sink.Params.Input[0].AddSource($source.Params.Output[0])
$sink.Params.Input[1].AddSource($source.Params.Output[1])
Invoke-Solver $source | Out-Null
$values = Invoke-Solver $sink
if (($values[1].Paths -join ',') -ne '{0},{1}' -or
    (Invoke-TopologyRoute $values[0] $values[1]) -ne '0/012,230') { throw 'Face lists changed across wires' }

# Grasshopper can also supply native triangle/quad wrappers. A triangle repeats C as D.
$typed = [Grasshopper.Kernel.Data.GH_Structure[Grasshopper.Kernel.Types.IGH_Goo]]::new()
$zero = [Grasshopper.Kernel.Data.GH_Path]::new(0)
$triangle = [Rhino.Geometry.MeshFace]::new(0,1,2)
$quad = [Rhino.Geometry.MeshFace]::new(0,1,2,3)
[void]$typed.Append([Grasshopper.Kernel.Types.GH_MeshFace]::new($triangle),$zero)
if ((Invoke-TopologyRoute $values[0] $typed) -ne '0/012') { throw 'Lost native triangle' }
[void]$typed.Append([Grasshopper.Kernel.Types.GH_MeshFace]::new($quad),$zero)
if ((Invoke-TopologyRoute $values[0] $typed) -ne '0/012,0123') { throw 'Lost native quad' }
$single = Invoke-Solver (New-SolverBlock 'out { pts: [rec(1,1).corners], ids: [[[0,1,2],[2,3,0]]] }')
if ((Invoke-TopologyRoute $single[0] $single[1]) -ne '0/012,230') { throw 'Lost single parent path' }

# Equal paths identify independent meshes. Additional child paths identify faces.
$multiple = Invoke-Solver (New-SolverBlock @"
v = rec(1,1).corners
out {
  pts: [v, move(v,:Z,5)],
  aligned: [[0,1,2],[0,1,2,3]],
  nested: [[[0,1,2],[2,3,0]],[[0,1,2,3]]],
  wrong: [[[0,1,2]],[[0,1,2]],[[0,1,2]]]
}
"@)
foreach ($i in 1,2) {
    $outcome = Invoke-TopologyRoute $multiple[0] $multiple[$i]
    $firstFace = if ($i -eq 1) { '0/012' } else { '0/012,230' }
    if (($outcome.Branches.Keys -join ',') -ne '0,1' -or
        $outcome.Branches['0'][0] -ne $firstFace -or $outcome.Branches['1'][0] -ne '5/0123') {
        throw "Vertex/face branch alignment failed for output $i"
    }
}
try {
    [void](Invoke-TopologyRoute $multiple[0] $multiple[3])
    throw 'Accepted an orphan face path'
} catch {
    if (!$_.Exception.ToString().Contains('Tree path mismatch')) { throw }
}

# Each parent can produce a different depth on the face wire. Empty branches
# keep their original paths, while single faces can be flat or nested.
$mixed = Invoke-Solver (New-SolverBlock @"
v = rec(1,1).corners
out {
  pts: [v,[]],
  ids: [[[0,1,2],[2,3,0]],[]],
  flat: [[0,1,2],[[0,1,2],[2,3,0]]],
  orphan: [[0,1,2],[[0,1,2]],[]]
}
"@)
$outcome = Invoke-TopologyRoute $mixed[0] $mixed[1]
if (($outcome.Branches.Keys -join ',') -ne '0,1' -or $outcome.Branches['0'][0] -ne '0/012,230' -or
    $outcome.Branches['1'].Length -ne 0) { throw 'Lost empty sibling mesh branch' }
$outcome = Invoke-TopologyRoute $multiple[0] $mixed[2]
if (($outcome.Branches.Keys -join ',') -ne '0,1' -or $outcome.Branches['0'][0] -ne '0/012' -or
    $outcome.Branches['1'][0] -ne '5/012,230') { throw 'Mixed flat and nested mesh paths failed' }
try {
    [void](Invoke-TopologyRoute $multiple[0] $mixed[3])
    throw 'Accepted an orphan face path in a mixed-depth tree'
} catch {
    if (!$_.Exception.ToString().Contains('Tree path mismatch')) { throw }
}
$ambiguous = $typed.GetType()::new()
[void]$ambiguous.AppendRange($values[1].Branches[0], $zero)
[void]$ambiguous.AppendRange($values[1].Branches[1], $zero.AppendElement(0))
[void]$ambiguous.AppendRange($values[1].Branches[0], [Grasshopper.Kernel.Data.GH_Path]::new(1))
try {
    [void](Invoke-TopologyRoute $multiple[0] $ambiguous)
    throw 'Accepted both direct and nested mesh faces for one vertex path'
} catch {
    if (!$_.Exception.ToString().Contains('Use one layout per mesh')) { throw }
}
# Sparse parents have the same final index. Group by the entire path and
# retain numeric face order (2 precedes 10) even when append order differs.
$pointsTree = $typed.GetType()::new()
$indicesTree = $typed.GetType()::new()
foreach ($prefix in 3,7) {
    $path = [Grasshopper.Kernel.Data.GH_Path]::new([int[]]@($prefix,4))
    [void]$pointsTree.AppendRange($multiple[0].Branches[[int]($prefix -eq 7)],$path)
    [void]$indicesTree.AppendRange($values[1].Branches[1],$path.AppendElement(10))
    [void]$indicesTree.AppendRange($values[1].Branches[0],$path.AppendElement(2))
}
$outcome = Invoke-TopologyRoute $pointsTree $indicesTree
if (($outcome.Branches.Keys -join ',') -ne '3;4,7;4' -or
    $outcome.Branches['3;4'][0] -ne '0/012,230' -or $outcome.Branches['7;4'][0] -ne '5/012,230') {
    throw 'Lost sparse mesh parent paths or face ordering'
}
Write-Output 'Mesh topology passed GH wrappers, mixed-depth face lists, empty siblings, exact parent paths and mismatch checks'
