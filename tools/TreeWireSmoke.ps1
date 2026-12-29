# Real GH input trees and archived settings with a data-access double.
. "$PSScriptRoot/SolverSmoke.ps1"
$one=New-SolverBlock '42'
$pass=New-SolverBlock 'source'
$pass.Params.Input[0].AddSource($one.Params.Output[0])
Invoke-Solver $one | Out-Null
if ((Read-SlgTypes $pass)['source'] -ne 'Number') { throw 'Default type' }
$toggle=$pass.GetType().GetMethod('ToggleTreeInput',36)
[void]$toggle.Invoke($pass,@('source'))
if ((Read-SlgTypes $pass)['source'] -ne 'Tree<Number>') { throw 'No tree hint' }
[void]$pass.GetType().GetMethod('ApplySource',36).Invoke($pass,@('pick = overload((a: Tree) -> 1, (a: Number) -> 2); pick(source)'))
if ((Invoke-Solver $pass)[0].Branches[0][0].Value -ne 1) { throw 'Single item tree lost' }
$archive=[GH_IO.Serialization.GH_Archive]::new()
if (!$archive.AppendObject($pass,'test')) { throw 'Tree write' }
$copy=New-SolverBlock '1'
if (!$archive.ExtractObject($copy,'test') -or !$copy.GetType().GetField('treeInputs',36).GetValue($copy).Contains('source')) { throw 'Tree setting lost' }
[void]$toggle.Invoke($pass,@('source'))
if ((Invoke-Solver $pass)[0].Branches[0][0].Value -ne 2) { throw 'Default conversion lost' }
$children=New-SolverBlock 'with_paths([[0,2,1],[0,2,7],[0,9,3]],[[10,20],[30,40],[50]])'
$rates=New-SolverBlock 'with_paths([[0],[0,2],[0,2,7]],[[2],[3],[5]])'
$apply=New-SolverBlock 'kids |> match_parent(rates, (v, k) -> v * k)'
$apply.Params.Input[0].AddSource($children.Params.Output[0])
$apply.Params.Input[1].AddSource($rates.Params.Output[0])
Invoke-Solver $children | Out-Null
Invoke-Solver $rates | Out-Null
$matched=(Invoke-Solver $apply)[0]
if (($matched.Paths -join ',') -ne '{0;2;1},{0;2;7},{0;9;3}' -or ($matched.Branches[0].Value -join ',') -ne '30,60' -or
    ($matched.Branches[1].Value -join ',') -ne '150,200' -or $matched.Branches[2][0].Value -ne 100) { throw 'Wrong ancestor rebase' }
Write-Output 'Tree access, singleton layout, archive and address matching passed'
