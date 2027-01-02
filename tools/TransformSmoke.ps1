# Run in PowerShell 7 after a Release build, with Rhino 8 installed.
param([string]$Rhino = "C:/Program Files/Rhino 8")
$ErrorActionPreference = "Stop"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
$gh = "$Rhino/Plug-ins/Grasshopper"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$gh/GH_IO.dll", "$gh/Grasshopper.dll",
         "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1)
function Test-Transform([string]$code, [string]$expected) {
    $value = [Slg.Script]::Compile($code).Run($null, $library)
    if (($value -join ',') -cne $expected) { throw "Mismatch for $code, got $value" }
}
function Test-Rejected([string]$code, [string]$message) {
    try { [void][Slg.Script]::Compile($code).Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($message)) { throw }
        return
    }
    throw "Invalid input accepted: $code"
}
$ops = 'a = translation(vector(2, 0)); b = scaling(point(1, 0), 3); '
Test-Transform ($ops + 'p = point(2,0); [transform(p, compose(a,b)).x, transform(p, compose(b,a)).x, p.x]') '10,6,2'
Test-Transform ($ops + 'vector(3,0) |> transform(compose(a,b)).x') '9'
Test-Transform ($ops + 'l = line(origin, point(1,0)); [transform(l, b).length, l.length]') '3,1'
Test-Transform ($ops + 'world_xy |> transform(a).origin.x') '2'
Test-Transform 'rgb([0,40,255],2,3).red' '0,40,255'
Test-Transform 'c = rgb(10,20,30,40); [c.red,c.green,c.blue,c.alpha,rgb(0,0,0).alpha]' '10,20,30,40,255'
Test-Transform '[rgb(0,1,2,1.5).alpha,rgb(254.6,0,0).red]' '2,255'
Test-Rejected 'rgb(-1,2,3)' 'red must be between 0 and 255'
Test-Rejected 'rgb(2,256,3)' 'green must be between 0 and 255'
Test-Rejected 'scaling(origin,0)' 'positive'
foreach ($pair in @{'rgb(10,20,30,40)'='GH_Colour';'translation(x)'='GH_Transform'}.GetEnumerator()) {
    $value = [Slg.Script]::Compile($pair.Key).Run($null, $library)
    $goo = [Grasshopper.Kernel.GH_Convert]::ToGoo($value)
    if ($goo.GetType().Name -ne $pair.Value -or !$goo.ScriptVariable().Equals($value)) { throw "Round-trip failed for $($pair.Key)" }
}
Write-Output 'Transform composition, vector, plane, line, RGB, invalid input and GH type round-trips passed.'
