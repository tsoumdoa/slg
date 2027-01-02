# Run with PowerShell 7 after a Release build. Uses only managed RhinoCommon operations.
param([string]$Rhino = "C:/Program Files/Rhino 8")
$ErrorActionPreference = "Stop"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1)

function Test-SlgVector([string]$Code, [double[]]$Expected) {
    $actual = @([Slg.Script]::Compile($Code).Run($null, $library))
    if ($actual.Count -ne $Expected.Count) { throw "Wrong result count for $Code" }
    for ($i = 0; $i -lt $Expected.Count; $i++) {
        if ($actual[$i] -isnot [double] -or ![double]::IsFinite($actual[$i]) -or
            [Math]::Abs($actual[$i] - $Expected[$i]) -gt 1e-10) {
            throw "$Code returned $($actual[$i]) at $i, expected $($Expected[$i])"
        }
    }
}

function Test-SlgVectorFailure([string]$Code, [string]$Message) {
    $scriptBlock = [Slg.Script]::Compile($Code)
    try { [void]$scriptBlock.Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($Message)) { throw }
        return
    }
    throw "Expected failure for $Code"
}

Test-SlgVector 'a = point(3, 4); b = point(6, 8, 12); [distance(a, b), vector(a, b).z, vector(a).length, point(vector(b)).y]' @(13, 12, 5, 8)
Test-SlgVector 'v = vector(3, 4); [unit(v).x, amplitude(v, -10).y, v.length]' @(0.6, -8, 5)
Test-SlgVector 'x |> cross(y) |> dot(z)' 1
Test-SlgVector 'y |> cross(x) |> dot(z)' -1
Test-SlgVector 'v = project_vector(vector(2, 3, 4), -y * 5); [v.x, v.y, v.z]' @(0, 3, 0)
Test-SlgVector 'angle(x, [x, y, -x])' @(0, ([Math]::PI / 2), [Math]::PI)
Test-SlgVector 'unit(vector([1e-300, 1e308], 0)).x' @(1, 1)
Test-SlgVector 'lerp(-1, 3, [0, 0.5, 1, 2])' @(-1, 1, 3, 7)
Test-SlgVector 'origin |> lerp(point(8, 0), 0.25).x' 2
Test-SlgVector 'lerp(x, y, 0.75).y' 0.75
Test-SlgVector 'distance(point([0,1,2], 0), point([3,5], 0))' @(3, 4, 3)
Test-SlgVector 'point(tree([[1,2],[],[3]]), 0) |> distance(origin) |> flatten()' @(1, 2, 3)
Test-SlgVectorFailure 'unit(vector(0, 0))' 'nonzero'
Test-SlgVectorFailure 'angle(x, y * 0)' 'nonzero'
Test-SlgVectorFailure 'project_vector(z, z * 0)' 'nonzero'
Test-SlgVector 'lerp(x, origin, 0.5).x' 0.5
Test-SlgVectorFailure 'lerp(x, 2, 0.5)' 'lerp(a: Point, b: Point, t)'
Test-SlgVectorFailure 'vector(origin, 1)' 'vector('
Test-SlgVectorFailure 'distance(x, 1)' 'distance('
Write-Output 'Point and vector overloads, directions, interpolation and matching passed'
