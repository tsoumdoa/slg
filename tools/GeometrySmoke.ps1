# Run in a fresh PowerShell 7 process after a Release build. No Rhino process required.
param([string]$Rhino = "C:/Program Files/Rhino 8")
$ErrorActionPreference = "Stop"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$library = [Slg.Geometry]::Library(1)

function Assert-SlgNumbers([string]$Code, [double[]]$Expected) {
    $actual = @([Slg.Script]::Compile($Code).Run($null, $library))
    if ($actual.Count -ne $Expected.Count) { throw "Wrong number of results for $Code" }
    for ($i = 0; $i -lt $actual.Count; $i++) {
        if ($actual[$i] -isnot [double] -or ![double]::IsFinite($actual[$i]) -or
            [Math]::Abs($actual[$i] - $Expected[$i]) -gt 1e-9) {
            throw "$Code returned $($actual[$i]) at index $i, expected $($Expected[$i])"
        }
    }
}

function Assert-SlgFailure([string]$Code, [string]$Contains) {
    $program = [Slg.Script]::Compile($Code)
    try { [void]$program.Run($null, $library) }
    catch {
        if (!$_.Exception.ToString().Contains($Contains)) { throw }
        return
    }
    throw "Expected failure for $Code"
}

# Normalized parameters are not arc-length fractions. Each rectangle edge has equal domain.
Assert-SlgNumbers 'r = rec(8, 2); r.corners.x' @(0, 8, 8, 0)
Assert-SlgNumbers 'r = rec(8, 2); r |> point_at([0, 0.25, 0.5, 0.75, 1]).x' @(0, 8, 8, 0, 0)
Assert-SlgNumbers 'r = rec(point(1, 2), 8, 2); r |> point_at(0.375).y' 3
Assert-SlgNumbers 'r = rec(8, 2); s = move(r, z * 5); [r.center.z, s.center.z, s.corners.z |> sum()]' @(0, 5, 20)
Assert-SlgNumbers 'circle(point(4, 0), 3) |> point_at([0, 0.5, 1]).x' @(7, 1, 7)
Assert-SlgNumbers 'circle([1, 2, 3]).diameter' @(2, 4, 6)
Assert-SlgNumbers 'line(origin, point(3, 4)).direction.length' 5
Assert-SlgNumbers 'line(origin, point(3, 4)) |> trim(0.2, 0.6).length' 2
Assert-SlgNumbers 'line(origin, point(3, 4)) |> trim(0, 1) |> point_at(0.5).y' 2
Assert-SlgNumbers 'line(origin, point(10, 0)) |> trim([0, 0.2, 0.4], [0.1, 1]).length' @(1, 8, 6)
Assert-SlgFailure 'line(origin, point(3, 4)) |> trim(1, 1)' 'from must be less than to, and both between 0 and 1'
Assert-SlgFailure 'line(origin, point(3, 4)) |> trim(-0.01, 1)' 'from must be less than to, and both between 0 and 1'
Assert-SlgFailure 'line(origin, point(3, 4)) |> trim(0.5, 1.01)' 'from must be less than to, and both between 0 and 1'
Assert-SlgFailure 'rec(3, 4) |> point_at(2)' 't must be between 0 and 1'
Assert-SlgFailure 'origin |> point_at(0.4)' 'point_at(curve: Curve, t)'
Assert-SlgFailure 'origin.diameter' '.diameter'
Assert-SlgFailure 'circle(1e308 * 10)' 'finite number'
Assert-SlgFailure 'point(1e308 * 10, 0)' 'finite number'
Write-Output "SLG geometry member, sampling, trim and diagnostic checks passed."
