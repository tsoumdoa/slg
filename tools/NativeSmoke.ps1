# Optional integration test. Requires licensed Rhino 8 for Windows, PowerShell 7
# and a Release build. Only the short-lived worker loads RhinoCore.
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [ValidateRange(1, 600)][int]$TimeoutSeconds = 120,
    [ValidateSet('NativeWorker.ps1', 'NativeOperations.ps1')][string]$Checks = 'NativeWorker.ps1',
    [string]$Definitions
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7 on Windows.' }
$install = (Resolve-Path -LiteralPath $Rhino).Path
foreach ($file in "$install/System/netcore/RhinoCommon.dll", "$install/System/RhinoCore.dll",
    "$PSScriptRoot/../Grasshopper/bin/Release/net8.0/Slg.Grasshopper.gha") {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing $file" }
}

$start = [Diagnostics.ProcessStartInfo]::new("$PSHOME/pwsh.exe")
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($arg in '-NoProfile', '-NonInteractive', '-STA', '-File', "$PSScriptRoot/$Checks", '-Rhino', $install) {
    $start.ArgumentList.Add($arg)
}
if ($Definitions) {
    $start.ArgumentList.Add('-Definitions')
    $start.ArgumentList.Add((Resolve-Path $Definitions).Path)
}
$worker = [Diagnostics.Process]::Start($start)
try {
    $stdout = $worker.StandardOutput.ReadToEndAsync()
    $stderr = $worker.StandardError.ReadToEndAsync()
    $timeout = !$worker.WaitForExit($TimeoutSeconds * 1000)
    if ($timeout -and !$worker.HasExited) { $worker.Kill() }
    $worker.WaitForExit()
    if (!$stdout.Wait(5000) -or !$stderr.Wait(5000)) { throw 'Native worker output did not close.' }
    $log = $stdout.Result.Trim()
    Write-Output $log
    if ($stderr.Result) { Write-Warning $stderr.Result.Trim() }
    if ($timeout) { throw "Native checks incomplete. Worker timed out after $TimeoutSeconds seconds." }
    if ($worker.ExitCode -ne 0 -or !$log.EndsWith('SLG native checks completed.')) {
        throw "Native checks incomplete. Worker exit code $($worker.ExitCode)."
    }
} finally {
    if (!$worker.HasExited) { $worker.Kill() }
    $worker.Dispose()
}
