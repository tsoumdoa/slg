# Execute documented code as one block each, with a headless RhinoCore already initialized.
$ErrorActionPreference='Stop'
$guide=Get-Content "$PSScriptRoot/../docs/Functional.md" -Raw
$blocks=[regex]::Matches($guide,'(?s)```slg\s*(.*?)```')
if($blocks.Count -ne 3){throw 'Functional guide example count changed'}
$engine=[Slg.Geometry]::Library(1000)
$values=[Collections.Generic.Dictionary[string,object]]::new()
$values['width']=4000.0
$values['depth']=2500.0
$values['height']=3000.0
$values['radius']=250.0
foreach($i in 0..2){
    $script=[Slg.Script]::Compile([Slg.Editing]::Format($blocks[$i].Groups[1].Value))
    $script.CheckNames($engine.Keys)
    if($i -eq 0){
        $shape=$script.Run($values,$engine)
        if(!$shape.IsSolid){throw 'Invalid rounded extrusion'}
    } else {
        $result=$script.RunOutputs($null,$engine)
        if($i -eq 1 -and ($result['flights'].Length -ne 4 -or $result['levels'][-1] -ne 13000)){throw 'Landing guide failed'}
        if($i -eq 2 -and (($result['counts'] -join ',') -ne '2,1' -or ($result['areas'] -join ',') -ne '360000,100000')){throw 'Grouping guide failed'}
    }
}
Write-Output 'Functional guide extrusion, landings and grouped profile area checks passed.'
