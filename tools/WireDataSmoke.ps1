# Real GH data trees and generic sockets with the headless solver adapter.
. "$PSScriptRoot/SolverSmoke.ps1"
Add-Type -ReferencedAssemblies ($refs + (Get-ChildItem "$PSHOME/ref/*.dll").FullName) -TypeDefinition @'
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
public static class WireData {
    public static GH_Structure<IGH_Goo> Rows(int[] indices, object[] values) {
        var tree = new GH_Structure<IGH_Goo>();
        var path = new GH_Path(indices);
        tree.EnsurePath(path);
        foreach (var item in values) {
            IGH_Goo goo = item switch {
                null => null, IGH_Goo g => g, string s => new GH_String(s),
                int n => new GH_Integer(n), _ => new GH_Number((double)item)
            };
            tree.Append(goo, path);
        }
        return tree;
    }
}
'@
function New-WireBlock([string]$source, [object[]]$values, [int[]]$indices = @(0)) {
    $block = New-SolverBlock $source
    [void]$block.Params.Input[0].AddVolatileDataTree([WireData]::Rows($indices, $values))
    return $block
}
function Assert-WireValue($block, $expected, [string]$hint) {
    $name = $block.Params.Input[0].NickName
    if ($hint -and (Read-SlgTypes $block)[$name] -cne $hint) { throw "Expected $name hint $hint" }
    $result = (Invoke-Solver $block)[0].Branches[0][0].Value
    if ($result -cne $expected -or $result.GetType() -ne $expected.GetType()) {
        throw "Expected '$expected' ($($expected.GetType())) for $name, got '$result' ($($result.GetType()))"
    }
}

Assert-WireValue (New-WireBlock 'in { code: Text }; code + "-A"' @('007')) '007-A' 'Text'
Assert-WireValue (New-WireBlock "// Title`n // Help`n  in{code: Text}`ncode" @('007')) '007' 'Text'
Assert-WireValue (New-WireBlock 'in { code: Text }; code' @('1e3')) '1e3' 'Text'
Assert-WireValue (New-WireBlock 'in { code: Text }; code' @([Grasshopper.Kernel.Types.GH_ObjectWrapper]::new('012'))) '012' 'Text'
Assert-WireValue (New-WireBlock 'in { n: Number }; n + 1' @('007')) 8.0 'Number'
Assert-WireValue (New-WireBlock 'n + 1' @('1e3')) 1001.0 'Number'
foreach ($label in 'NaN','Infinity','-Infinity','1e9999','1,5') {
    Assert-WireValue (New-WireBlock 'v' @($label)) $label 'Text'
}
$codes = New-WireBlock 'in { codes: Text }; codes |> map(c -> upper(c))' @('01','roof','1e3') @(2,7)
if ((Read-SlgTypes $codes)['codes'] -cne 'Tree<Text>') { throw 'Typed tree hint lost text' }
$tree = (Invoke-Solver $codes)[0]
if ($tree.Paths[0].ToString() -ne '{2;7}' -or ($tree.Branches[0].Value -join ',') -cne '01,ROOF,1E3') { throw 'Text tree changed' }

Assert-WireValue (New-WireBlock 'in { v: List }; len(v)' @(4)) 1.0 'Number[]'
Assert-WireValue (New-WireBlock 'in { v: List }; at(v, 0)' @(4,5)) 4.0 'Number[]'
Assert-WireValue (New-WireBlock 'in { v: Tree }; at(branch(v, [0]), 0)' @(4)) 4.0 'Tree<Number>'
Assert-WireValue (New-WireBlock 'in { v: Tree }; len(branch(v, [0]))' @(1,2)) 2.0 'Tree<Number>'
Assert-WireValue (New-WireBlock 'in { v: List }; len(v)' @()) 0.0 ''
Assert-WireValue (New-WireBlock 'in { v: Tree }; len(branch(v, [0]))' @()) 0.0 ''
Assert-WireValue (New-WireBlock 'type_of(v)' @(4)) 'Number' 'Number'
$sparse = New-WireBlock 'in { v: List }; v' @(4) @(0,1)
Invoke-Solver $sparse -expectedError 'expects List, received Tree' | Out-Null
Invoke-Solver (New-WireBlock 'in { v: Number }; v' @('bad')) -expectedError "Input 'v'{0}[0] expects Number" | Out-Null
Invoke-Solver (New-WireBlock 'in { v: Number }; v' @(1,'bad')) -expectedError "Input 'v'{0}[1] expects Number" | Out-Null
Invoke-Solver (New-WireBlock 'in { v: Number }; v' @(1,'bad') @(2,7)) -expectedError "Input 'v'{2;7}[1] expects Number" | Out-Null

Assert-WireValue (New-WireBlock 'if(true, 1, v)' @(1,$null)) 1.0 ''
Assert-WireValue (New-WireBlock 'in { v: Number }; if(false, v, 2)' @($null)) 2.0 ''
$bad = New-WireBlock 'in { v: Number }; out { ok: 1, bad: v }' @(1,$null,3) @(2,7)
Invoke-Solver $bad -expectedError "Input 'v'{2;7}[1] is null" | Out-Null
$bad = New-WireBlock 'v' @($null)
Invoke-Solver $bad -expectedError "Input 'v'{0}[0] is null" | Out-Null
Write-Output 'Typed text, finite conversion, singleton List and Tree, empty branches and lazy null diagnostics passed'
