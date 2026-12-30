# Called by NativeWorker after Grasshopper has loaded. Rebuild actual meshes
# through separate vertex and face wires, including overlapping mesh paths.
$ErrorActionPreference='Stop'
$apply=[Slg.BlockComponent].GetMethod('ApplySource',36)
function Test-MeshReconstruction([string]$source,[string]$paths,[string]$areas) {
    $doc=[Grasshopper.Kernel.GH_Document]::new()
    try {
        $sender=[Slg.BlockComponent]::new()
        $sender.CreateAttributes()
        [void]$apply.Invoke($sender,@($source))
        [void]$doc.AddObject($sender,$false)
        $readers=foreach ($code in 'mesh(v,f).area','in { v: Tree, f: Tree }; mesh(v,f).area') {
            $reader=[Slg.BlockComponent]::new()
            $reader.CreateAttributes()
            [void]$apply.Invoke($reader,@($code))
            [void]$doc.AddObject($reader,$false)
            foreach ($i in 0,1) { $reader.Params.Input[$i].AddSource($sender.Params.Output[$i]) }
            $reader
        }
        $doc.Enabled=$true
        $doc.NewSolution($true)
        foreach ($block in @($sender)+$readers) {
            $errors=$block.RuntimeMessages([Grasshopper.Kernel.GH_RuntimeMessageLevel]::Error)
            if ($errors.Count) { throw "Mesh reconstruction failed: $errors" }
        }
        foreach ($reader in $readers) {
            $tree=$reader.Params.Output[0].VolatileData
            $result=$tree.AllData($false) | ForEach-Object { [Math]::Round($_.Value,6) }
            if (($tree.Paths -join ',') -cne $paths -or ($result -join ',') -cne $areas) {
                throw "Expected $paths with areas $areas, got $($tree.Paths -join ',') with $result"
            }
        }
    } finally { $doc.Dispose() }
}
Test-MeshReconstruction @'
m = mesh(rec(4,3).corners,[0,1,2,3])
t = with_paths([[0],[0,0]],[[m],[m]])
out { v: t.vertices, f: t.faces }
'@ '{0;0},{0;0;0}' '12,12'

# Distinct triangles and quads prevent an accidental swap from passing. The
# first two meshes each have a face path that is the next mesh's vertex path.
Test-MeshReconstruction @'
a = mesh(rec(4,3).corners,[[0,1,2],[0,2,3]])
b = mesh(rec(3,2).corners,[0,1,2])
c = mesh(rec(5,4).corners,[0,1,2,3])
t = with_paths([[2,7],[2,7,0],[2,7,0,0],[9]],[[a],[b],[c],[]])
out { v: t.vertices, f: t.faces }
'@ '{2;7;0},{2;7;0;0},{2;7;0;0;0},{9}' '12,3,20'
Write-Output 'Overlapping mesh paths passed inferred and declared tree wires, nested faces and empty siblings.'
