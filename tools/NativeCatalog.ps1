# Called only by NativeWorker with RhinoCore and Grasshopper already loaded.
$ErrorActionPreference = 'Stop'
$lib = [Slg.Geometry]::Library(1000)
$call = [Slg.BlockComponent].Assembly.GetType('Slg.BlockEditor').GetMethod('CallExample',40)
$failures = @()
$count = 0
foreach ($signature in [Slg.Editing]::Complete('')) {
    if ($signature -notmatch '^([a-z_0-9]+)\(') { continue }
    $sample = $call.Invoke($null,@($Matches[1],$signature))
    try {
        $script = [Slg.Script]::Compile($sample)
        $script.CheckNames($lib.Keys)
        [void]$script.Run($null,$lib)
        $count++
    } catch { $failures += "$signature -- $sample -- $($_.Exception.GetBaseException().Message)" }
}
if ($failures.Count) { $failures | Write-Output; throw "$($failures.Count) native completion examples failed" }
Write-Output "$count completion snippets evaluated in RhinoCore."
