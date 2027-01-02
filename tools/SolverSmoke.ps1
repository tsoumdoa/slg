# Run in a fresh PowerShell 7 session after a Release build. This is a component
# integration test with a data-access double, not a Rhino document or scheduler.
param([string]$Rhino = "C:/Program Files/Rhino 8")
$ErrorActionPreference = "Stop"
$gh = "$Rhino/Plug-ins/Grasshopper"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
$refs = "$Rhino/System/RhinoCommon.dll", "$gh/GH_IO.dll", "$gh/Grasshopper.dll"
foreach ($file in $refs + @("$Rhino/System/Eto.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha")) {
    [void][Reflection.Assembly]::LoadFrom($file)
}
Add-Type -Path "$PSScriptRoot/SolverAccess.cs" -ReferencedAssemblies ($refs + (Get-ChildItem "$PSHOME/ref/*.dll").FullName)

function New-SolverBlock([string]$source) {
    $block = [Slg.BlockComponent]::new()
    $block.CreateAttributes()
    [void]$block.GetType().GetMethod('ApplySource',36).Invoke($block,@($source))
    return $block
}
function Invoke-Solver($block, [string]$module = "", [string]$expectedError = "") {
    $block.ClearRuntimeMessages()
    $access = [SolverAccess]::new($block, $module)
    [void]$block.GetType().GetMethod('SolveAtScale',36).Invoke($block,@($access,1000.0))
    $errors = $block.RuntimeMessages([Grasshopper.Kernel.GH_RuntimeMessageLevel]::Error) -join " "
    if ($expectedError) {
        if (!$errors.Contains($expectedError)) { throw "Expected '$expectedError', got '$errors'" }
        if ($access.Published.Count) { throw "Failed solve published partial results" }
    } elseif ($errors) { throw $errors }
    return $access.Published
}

$piped = New-SolverBlock ([Slg.Editing]::Format("curve = arc(500mm,180deg)`nplane = world_xy |> rotate(30deg)`ncurve.mid |> out() |> plane.y |> 300 |> out()"))
$taps = Invoke-Solver $piped
$piped.Attributes.PerformLayout()
$startPt = $taps[0].Branches[0][0].Value
$endPt = $taps[1].Branches[0][0].Value
if (($piped.Params.Output.NickName -join ',') -cne 'mid,moved' -or
    [Math]::Abs($startPt.Y-500) -gt 1e-6 -or [Math]::Abs($endPt.X+150) -gt 1e-6 -or
    [Math]::Abs($startPt.DistanceTo($endPt)-300) -gt 1e-6) { throw 'Local Y output pipe' }
$types = $piped.GetType().GetField('pipeTypes',36).GetValue($piped)
if ($types['mid'] -ne 'Point' -or $types['moved'] -ne 'Point' -or
    [Math]::Abs($piped.Params.Output[1].Attributes.OutputGrip.Y - $piped.Params.Output[0].Attributes.OutputGrip.Y - 45) -gt 1) {
    throw 'Output types or row alignment'
}
Write-Output 'Intermediate and final output grips, point types and local Y offset passed'

$first = New-SolverBlock 'out { frames: rec([1m,2m], 3m), count: 2 }'
$second = New-SolverBlock 'out { centers: frames.center, areas: frames.area }'
Invoke-Solver $second -expectedError 'Missing input: frames' | Out-Null
$second.Params.Input[0].AddSource($first.Params.Output[0])
$upstream = Invoke-Solver $first
if ($upstream[1].Branches[0][0].Value -ne 2) { throw 'Scalar output mismatch' }
$results = Invoke-Solver $second
if ($results[0].Branches[0][1].Value.X -ne 1000 -or $results[1].Branches[0][0].Value -ne 3000000) {
    throw 'Connected rectangle member or model unit mismatch'
}

# A source edit must not reroute the downstream input when its output index changes.
[void]$first.GetType().GetMethod('ApplySource',36).Invoke($first,@('out { count: 1, frames: rec(4m, 2m) }'))
Invoke-Solver $first | Out-Null
$results = Invoke-Solver $second
if ($results[1].Branches[0][0].Value -ne 8000000) { throw 'Reordered wire supplied the wrong result' }

$moduleBlock = New-SolverBlock 'scale(5)'
foreach ($factor in 2,3) {
    $results = Invoke-Solver $moduleBlock "scale = n -> n * $factor"
    if ($results[0].Branches[0][0].Value -ne 5 * $factor) { throw 'Module cache was stale' }
}
Invoke-Solver (New-SolverBlock 'out { good: 1, bad: n -> n }') -expectedError "Output 'bad'" | Out-Null

$paths = New-SolverBlock 'out { values: a + b, sizes: len(a) }'
$a = [SolverAccess]::Rows(4, [double[]]@(1,2,3))
$b = [SolverAccess]::Rows(4, [double[]]@(10,20))
[void]$paths.Params.Input[0].AddVolatileDataTree($a)
[void]$paths.Params.Input[1].AddVolatileDataTree($b)
$results = Invoke-Solver $paths
if (($results[0].Paths -join ',') -cne '{2;4},{9;1}' -or $results[0].Branches[1].Count -ne 0 -or
    ($results[0].Branches[0].Value -join ',') -ne '11,22,23' -or $results[1].Branches[1][0].Value -ne 0) {
    throw 'Sparse tree, empty branch or repeat-last mismatch'
}
$paths.Params.Input[1].ClearData()
[void]$paths.Params.Input[1].AddVolatileDataTree([SolverAccess]::Rows(5, [double[]]@(1)))
Invoke-Solver $paths -expectedError '2;4' | Out-Null
Write-Output 'Solver passed connected geometry, units, missing inputs, modules, atomic outputs and sparse trees'

# The language service must be usable before solving, through named upstream
# ports and multiple intervening blocks. Opening the editor must not solve them.
function Read-SlgTypes($block) {
    return $block.GetType().GetMethod('EditorTypes',36).Invoke($block,@())
}
$upstream = New-SolverBlock 'out { a: rec(4, 2), b: circle(2) }'
$middle = New-SolverBlock 'profile |> move(z)'
$middle.Params.Input[0].AddSource($upstream.Params.Output[0])
$downstream = New-SolverBlock 'shape.center'
$downstream.Params.Input[0].AddSource($middle.Params.Output[0])
$hints = Read-SlgTypes $downstream
if ($hints['shape'] -ne 'Rectangle' -or $upstream.Params.Output[0].VolatileDataCount) { throw 'Unsolved hints' }
$choices = [Slg.Editing]::Complete('shape.', $null, $hints)
if (!($choices -match '^corners') -or ($choices -match '^radius')) { throw 'Wrong rectangle suggestions' }
$middle.Params.Input[0].RemoveSource($upstream.Params.Output[0])
$middle.Params.Input[0].AddSource($upstream.Params.Output[1])
if ((Read-SlgTypes $downstream)['shape'] -ne 'Circle') { throw 'Stale hints after rewiring' }
$middle.Params.Input[0].AddSource($upstream.Params.Output[0])
if ((Read-SlgTypes $downstream).ContainsKey('shape')) { throw 'Assumed a homogeneous wire type' }
if ((Read-SlgTypes $paths)['a'] -ne 'Tree<Number>') { throw 'Lost tree type' }
$typed = New-SolverBlock 'pts.x'
$typed.Params.Input[0].AddSource([Grasshopper.Kernel.Parameters.Param_Point]::new())
if ((Read-SlgTypes $typed)['pts'] -ne 'Point') { throw 'Missing typed GH parameter' }
$stored = New-SolverBlock 'scale * 1'
$stored.Params.Input[0].SetPersistentData([Grasshopper.Kernel.Types.GH_Number]::new(3))
if ((Read-SlgTypes $stored)['scale'] -ne 'Number') { throw 'Missing stored type' }
Write-Output 'Wire inference passed unsolved chains, rewiring, mixed types, sparse trees and stored values'

$frameSource = New-SolverBlock 'out { f: plane(origin, :Y, :Z), label: "001" }'
$frameSink = New-SolverBlock 'out { moved: plane |> plane.x |> 60mm, label: code + "A" }'
$frameSink.Params.Input[0].AddSource($frameSource.Params.Output[0])
$frameSink.Params.Input[1].AddSource($frameSource.Params.Output[1])
Invoke-Solver $frameSource | Out-Null
$results = Invoke-Solver $frameSink
if ($results[0].Branches[0][0].Value.OriginY -ne 60 -or $results[1].Branches[0][0].Value -cne '001A') {
    throw 'Lost rotated plane or numeric-looking text on direct wires'
}
$results = Invoke-Solver (New-SolverBlock 'if(true, 3, unwired)')
if ($results[0].Branches[0][0].Value -ne 3) { throw 'Inactive input was required' }
Invoke-Solver (New-SolverBlock 'if(false, 3, unwired)') -expectedError 'Missing input: unwired' | Out-Null
Write-Output 'Solver passed local-axis pipes, exact text and conditional sockets'

$testPreview = New-SolverBlock 'circle(5)'
$testPreview.GetType().GetMethod('ToggleGeometry',36).Invoke($testPreview,@())
$previewField = $testPreview.GetType().GetField('preview',36)
$siteField = $testPreview.GetType().GetField('errorSite',36)
Invoke-Solver $testPreview | Out-Null
if (!$previewField.GetValue($testPreview)) { throw 'No preview on success' }
$edit = $testPreview.GetType().GetMethod('ApplySource',36)
$edit.Invoke($testPreview,@("// test`n`tcircel(5)"))
Invoke-Solver $testPreview -expectedError "Did you mean 'circle'?" | Out-Null
$site = $siteField.GetValue($testPreview)
if ($previewField.GetValue($testPreview) -or $site.Line -ne 2 -or $site.Column -ne 5 -or $site.Length -ne 6) { throw 'Stale preview or misplaced runtime diagnostic' }
$edit.Invoke($testPreview,@('circle(10)'))
Invoke-Solver $testPreview | Out-Null
if ($siteField.GetValue($testPreview) -or !$previewField.GetValue($testPreview)) { throw 'Stale diagnostic after repair' }
Write-Output 'Panel preview and runtime error transitions passed'
