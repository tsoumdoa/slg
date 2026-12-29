. "$PSScriptRoot/SolverSmoke.ps1"
$one=New-SolverBlock '42'
$target=New-SolverBlock 'height * 2'
$param=$target.Params.Input[0]
$param.AddSource($one.Params.Output[0])
Invoke-Solver $one | Out-Null
$apply=$target.GetType().GetMethod('ApplySource',36)
[void]$target.GetType().GetMethod('ToggleTreeInput',36).Invoke($target,@('height'))
foreach ($bad in 'in { rise from absent }; rise','in { rise from height }; height + rise') {
    try { [void]$apply.Invoke($target,@($bad)); throw 'Accepted invalid rename' }
    catch { if ($_.Exception.GetBaseException() -isnot [FormatException]) { throw } }
    if ($param.NickName -cne 'height') { throw 'Partial rename' }
}
[void]$apply.Invoke($target,@('in { rise: Number from height }; rise * 2'))
if (![object]::ReferenceEquals($param,$target.Params.Input[0]) -or $param.NickName -cne 'rise' -or $param.SourceCount -ne 1) { throw 'Lost input wire' }
if ((Invoke-Solver $target)[0].Branches[0][0].Value -ne 84) { throw 'Rename lost value' }
$archive=[GH_IO.Serialization.GH_Archive]::new()
$copy=New-SolverBlock '1'
if (!$archive.AppendObject($target,'test') -or !$archive.ExtractObject($copy,'test')) { throw 'Archive failed' }
if (!$copy.GetType().GetField('treeInputs',36).GetValue($copy).Contains('rise') -or
    $copy.GetType().GetField('source',36).GetValue($copy) -cne 'in { rise: Number }; rise * 2' -or
    $copy.Params.Input[0].InstanceGuid -ne $param.InstanceGuid) { throw 'Rename lost on read' }
$hidden=[Grasshopper.Kernel.IGH_PreviewObject].GetProperty('Hidden')
$hidden.SetValue($copy,$false)
if (!$hidden.GetValue($copy)) { throw 'Preview switch enabled' }
[Grasshopper.Kernel.GH_Component].GetProperty('Hidden').SetValue($copy,$false)
if ($copy.IsPreviewCapable -or $copy.ClippingBox.IsValid -or !$hidden.GetValue($copy)) { throw 'Preview enabled via base' }
$copy.DrawViewportMeshes($null)
$copy.DrawViewportWires($null)
$lib=[Slg.Geometry]::Library(1)
$inputs=[Collections.Generic.Dictionary[string,object]]::new()
foreach ($expr in 'line(origin, point(1,0))','arc(1,90deg)','circle(2)','ellipse(world_xy,3,2)','rec(2,3)') {
    $inputs['p']=[Slg.Script]::Compile($expr).Run($null,$lib)
    $program=[Slg.Script]::Compile('in { p: Curve }; f = overload((x: Geo) -> 1, (x: Curve) -> 2, (x: Line) -> 3); [is_type(p,"Curve"), is_type(p,"Geo"), type_of(p), f(p)]')
    $v=$program.Run($inputs,$lib)
    if (!$v[0] -or !$v[1] -or $v[3] -ne $(if ($expr.StartsWith('line')) {3} else {2})) { throw "Guard on $expr returned $v" }
}
Write-Output 'Rename, tree access, archive, disabled preview and profile guards passed'
