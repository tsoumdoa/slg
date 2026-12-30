# Run in a fresh PowerShell 7 process after building Release. Reads the locally
# installed SDK and SLG assemblies. Never opens Rhino or installs a plug-in.
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$OutputPath = "$PSScriptRoot/../artifacts/Coverage.json"
)
$ErrorActionPreference = 'Stop'
$gh = "$Rhino/Plug-ins/Grasshopper"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($path in "$Rhino/System/RhinoCommon.dll", "$Rhino/System/Eto.dll", "$Rhino/System/Rhino.UI.dll",
         "$gh/GH_IO.dll", "$gh/Grasshopper.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($path)
}

$rhinoAssembly = [Rhino.Geometry.Point3d].Assembly
$ghAssembly = [Grasshopper.Kernel.IGH_Param].Assembly
$slgAssembly = [Slg.BlockComponent].Assembly
$geometry = $rhinoAssembly.GetExportedTypes() |
    Where-Object { $_.Namespace -eq 'Rhino.Geometry' -or $_.Namespace -like 'Rhino.Geometry.*' } |
    Sort-Object FullName
$goo = $ghAssembly.GetExportedTypes() | Where-Object {
    [Grasshopper.Kernel.Types.IGH_Goo].IsAssignableFrom($_) -and !$_.IsAbstract -and !$_.ContainsGenericParameters
} | Sort-Object FullName

$declared = [Reflection.BindingFlags]'Public,Static,Instance,DeclaredOnly'
$methods = $constructors = $properties = 0
$inventory = foreach ($type in $geometry) {
    $calls = @($type.GetMethods($declared) | Where-Object { !$_.IsSpecialName } |
        ForEach-Object ToString | Sort-Object)
    $ctors = @($type.GetConstructors($declared) | ForEach-Object ToString | Sort-Object)
    $props = @($type.GetProperties($declared) | ForEach-Object ToString | Sort-Object)
    $methods += $calls.Count
    $constructors += $ctors.Count
    $properties += $props.Count
    [ordered]@{ Name = $type.FullName; Constructors = $ctors; Properties = $props; Methods = $calls }
}
$static = [Reflection.BindingFlags]'NonPublic,Static'
$hint = [Slg.BlockComponent].GetNestedType('WireHints','NonPublic').GetMethod('ItemType',$static)
$wrappers = foreach ($type in $goo) {
    [ordered]@{ Name = $type.FullName; DeclaredTypeHint = $hint.Invoke($null, @($type.PSObject.BaseObject)) }
}

# Use actual runtime registrations. A single name can represent many overloads.
$library = [Slg.Geometry]::Library(1)
$runtime = [Slg.Script].Assembly.GetType('Slg.Runtime')
$instance = [Activator]::CreateInstance($runtime,@($library,$null,$null))
$globals = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$lookup = $runtime.GetMethod('TryGlobal',[Reflection.BindingFlags]'NonPublic,Instance')
try {
    foreach ($name in $runtime.GetProperty('Names',[Reflection.BindingFlags]'NonPublic,Instance').GetValue($instance)) {
        $arguments = [object[]]@($name,$null)
        if (!$lookup.Invoke($instance,$arguments)) { throw "Unresolved registration $name" }
        $globals[$name] = $arguments[1]
    }
} finally { $instance.Dispose() }
$symbols = foreach ($name in ($globals.Keys | Sort-Object -CaseSensitive)) {
    $kind = if ($name.StartsWith('.')) { 'member' }
        elseif ($name -in 'neg','and','or','not' -or $name -match '^[+*/%=!<>-]') { 'operator' }
        elseif ($globals[$name] -is [Delegate]) { 'function' } else { 'constant' }
    [pscustomobject]@{ Name = $name; Kind = $kind; Registration = $globals[$name].GetType().Name }
}

# Exercise constructors, then both sides of the actual component's conversion
# boundary. These are fresh in-memory goo values, not persisted Rhino documents.
$examples = [ordered]@{
    Number='42'; Boolean='true'; Text='"SLG"'; Color='rgb(30, 70, 90)'; Interval='interval(0, 1)'
    Point='point(1, 2)'; Vector='vector(1, 2)'; Plane='plane(origin)'; Transform='translation(z)'
    Line='line(origin, point(1, 0))'; Rectangle='rec(2, 3)'; Circle='circle(2)'
    Arc='arc(2, 90deg)'; Ellipse='ellipse(3, 2)'; Box='box(2, 3, 4)'
    Sphere='sphere(2)'; Cylinder='cylinder(2, 3)'
}
$write = [Slg.BlockComponent].GetMethod('OutputTree',$static)
$read = [Slg.BlockComponent].GetMethod('ReadData',$static)
$probes = foreach ($entry in $examples.GetEnumerator()) {
    $record = [ordered]@{ Type = $entry.Key; Source = $entry.Value; Created = $null; Wrapper = $null; Returned = $null; Result = 'unverified' }
    try {
        $value = [Slg.Script]::Compile($entry.Value).Run($null, $library)
        $record.Created = $value.GetType().Name
        $tree = $write.Invoke($null,@('R',$value))
        $record.Wrapper = $tree.Branches[0][0].GetType().Name
        $back = $read.Invoke($null,(,$tree))
        $record.Returned = $back.GetType().Name
        $record.Result = if ($value.GetType() -eq $back.GetType()) { 'same type' } else { 'changed type' }
    } catch { $record.Detail = $_.Exception.GetBaseException().Message }
    [pscustomobject]$record
}
$summary = [ordered]@{
    RhinoCommon = $rhinoAssembly.GetName().Version.ToString()
    Grasshopper = $ghAssembly.GetName().Version.ToString()
    SLG = $slgAssembly.GetName().Version.ToString()
    GeometryExportedTypes = $geometry.Count
    GeometryDeclaredConstructors = $constructors
    GeometryDeclaredProperties = $properties
    GeometryDeclaredMethods = $methods
    ConcreteGooTypes = $goo.Count
    CoreGooTypes = @($goo | Where-Object Namespace -eq 'Grasshopper.Kernel.Types').Count
    GooWithDeclaredTypeHints = @($wrappers | Where-Object DeclaredTypeHint).Count
    RegisteredFunctions = @($symbols | Where-Object Kind -eq 'function').Count
    RegisteredMembers = @($symbols | Where-Object Kind -eq 'member').Count
    RoundTripSameType = @($probes | Where-Object Result -eq 'same type').Count
    RoundTripAttempted = $probes.Count
}
$report = [ordered]@{
    Summary = $summary
    RhinoGeometry = $inventory
    GrasshopperGoo = $wrappers
    SlgSymbols = $symbols
    ConstructorProbes = $probes
}
$destination = [IO.Path]::GetFullPath($OutputPath)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $destination -Encoding utf8
[pscustomobject]$summary | Format-List
$probes | Format-Table Type, Created, Wrapper, Returned, Result
Write-Output "Wrote $destination"
