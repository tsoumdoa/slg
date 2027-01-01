# Standard checks require only managed RhinoCommon. Enable -Native only in
# a process where Rhino's native geometry runtime has been initialized.
param([string]$Rhino = 'C:/Program Files/Rhino 8', [switch]$Native)
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1000)

function Assert-ProfileValue([string]$source, [double[]]$expected) {
    $script = [Slg.Script]::Compile($source)
    if ($script.InputNames($library.Keys).Count) { throw "Unexpected inputs in $source" }
    $values = @($script.Run($null, $library))
    if ($values.Count -ne $expected.Count) { throw "Unexpected result count in $source" }
    for ($i = 0; $i -lt $values.Count; $i++) {
        if ($values[$i] -isnot [double] -or ![double]::IsFinite($values[$i]) -or
            [Math]::Abs($values[$i] - $expected[$i]) -gt 1e-7) {
            throw "$source at $i returned $($values[$i]), expected $($expected[$i])"
        }
    }
}

function Assert-ProfileError([string]$source, [string]$expected) {
    try { [void][Slg.Script]::Compile($source).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($expected)) { throw }
        return
    }
    throw "Expected an error in $source"
}

Assert-ProfileValue 'line(origin, point(1m,0)) |> split_curve(0.25).length' @(250,750)
Assert-ProfileValue 'p = split_curve(line(origin,point(10,0)),[0.2,0.7]); flatten(p.length)' @(2,8,7,3)
Assert-ProfileValue 'l = line(origin,point([2,4,6],0)); flatten(split_curve(l,[0.5,0.25]).length)' @(1,1,1,3,1.5,4.5)
Assert-ProfileValue 'join_curves([]) |> len()' 0
Assert-ProfileValue 'tree([[],[]]) |> join_curves() |> len() |> flatten()' @(0,0)
Assert-ProfileError 'split_curve(circle(1),1)' 'more than 0 and less than 1'
Assert-ProfileError 'split_curve(circle(1),0)' 'more than 0 and less than 1'
Assert-ProfileError 'offset(rec(1,2),0)' 'nonzero'
Assert-ProfileError 'offset(rec(1,2),1,:Z)' 'offset(profile'
Assert-ProfileError 'fillet(rec(2,4),1.1)' 'Use at most 1.'
Assert-ProfileError 'fillet(rec(1,2),-2)' 'radius must be positive'
Assert-ProfileError 'join_curves([1])' 'curves: Curve[]'
Assert-ProfileError 'join_curves([],0)' 'tolerance'
Write-Output 'Profile line splits, broadcasting, empty branches and diagnostics passed'

if ($Native) {
    Assert-ProfileValue 'c = polyline([origin,point(100,0),point(100,900)]); [c.mid.x,c.mid.y]' @(100,400)
    Assert-ProfileValue 'circle(10) |> split_curve(0.25).length' @((5 * [Math]::PI),(15 * [Math]::PI))
    Assert-ProfileValue 'l = line(origin,point(10,0)); first(offset(l,2,world_xy)).start.y |> abs()' 2
    Assert-ProfileValue 'p = point(10,0); join_curves([line(origin,p), line(p,point(10,10))]).length' 20
    Assert-ProfileValue 'fillet(rec(10,10),1).length' (32 + 2 * [Math]::PI)
    Write-Output 'Native circle split, offset, join and fillet passed'
}
