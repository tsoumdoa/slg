# Private worker. Run NativeSmoke.ps1 to enforce the initialization timeout.
param([Parameter(Mandatory)][string]$Rhino,[string]$Definitions)
$ErrorActionPreference = 'Stop'
$sys = "$Rhino/System"
$env:PATH = "$sys;$env:PATH"
[void][Reflection.Assembly]::LoadFrom("$sys/netcore/RhinoCommon.dll")
Write-Output 'Initializing headless RhinoCore...'
$core = [Rhino.Runtime.InProcess.RhinoCore]::new(
    [string[]]@('/nosplash', '/notemplate'), [Rhino.Runtime.InProcess.WindowStyle]::NoWindow)
try {
    foreach ($name in 'Profile', 'Query', 'Surface', 'Solid', 'Mesh', 'Face', 'MeshFaces', 'Bounds') {
        Write-Output "Running ${name}Smoke -Native"
        & "$PSScriptRoot/${name}Smoke.ps1" -Rhino $Rhino -Native
    }
    & "$PSScriptRoot/SliderExamples.ps1" -Rhino $Rhino -Native
    & "$PSScriptRoot/NativeMeshReconstruction.ps1"
    & "$PSScriptRoot/MenuSmoke.ps1" -Rhino $Rhino -Native
    & "$PSScriptRoot/ReferenceSmoke.ps1" -Rhino $Rhino -Native
    & "$PSScriptRoot/NativeCatalog.ps1"
    & "$PSScriptRoot/NativeGuide.ps1"
    & "$PSScriptRoot/NativeDraft.ps1"
    & "$PSScriptRoot/NativePorts.ps1"
    & "$PSScriptRoot/NativeWireInputs.ps1"
    & "$PSScriptRoot/NativeInspector.ps1"
    if ($Definitions) { & "$PSScriptRoot/NativeExamples.ps1" -Definitions $Definitions }
} finally {
    $core.Dispose()
}
Write-Output 'SLG native checks completed.'
