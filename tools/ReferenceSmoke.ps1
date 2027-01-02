# Exercise the reference without opening a window or touching the clipboard.
param([string]$Rhino = 'C:/Program Files/Rhino 8',[switch]$Native)
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    if (!$Native) { [void][Reflection.Assembly]::LoadFrom($file) }
}
$lib = [Slg.Geometry]::Library(1000)
$type = [Slg.Geometry].Assembly.GetType('Slg.LanguageReference')
$form = $type.GetConstructors(36)[0].Invoke(@('move'))
try {
    $search = $type.GetField('search',36).GetValue($form)
    $names = $type.GetField('names',36).GetValue($form)
    $copy = $type.GetField('copy',36).GetValue($form)
    if ($names.SelectedItem.Name -cne 'move' -or $names.SelectedItem.Help -notmatch 'dx, dy, dz') { throw 'Lost overloads' }
    $search.Text = 'xxxx_missing'
    if ($copy.Enabled -or $names.Items.Count) { throw 'Stale example' }
    $search.Text = '.face_normals'
    if ($names.SelectedItem.Name -cne 'Mesh members') { throw 'Mesh members missing' }
    $search.Text = ''
    $entries = $names.Items
    if ($entries.Count -lt 140) { throw "Reference has only $($entries.Count) entries" }
    $kernel = @([Slg.Catalog]::Ops | Where-Object NeedsRhino | ForEach-Object Name)
    $ran = 0
    foreach ($entry in $entries) {
        if (!$entry.Example) { throw "Missing reference example for $($entry.Name)" }
        $code = [Slg.Script]::Compile($entry.Example)
        $code.CheckNames($lib.Keys)
        $inputs = $null
        if ($entry.Name -eq 'Input sockets') {
            if (($code.InputNames($lib.Keys) -join ',') -ne 'profile,height') { throw 'Input example lost its socket' }
            if ($Native) {
                $inputs = [Collections.Generic.Dictionary[string,object]]::new()
                $inputs['profile'] = [Slg.Script]::Compile('rec(2m,3m)').Run($null,$lib)
                $inputs['height'] = 1000.0
            }
        } elseif ($code.InputNames($lib.Keys).Count) { throw "Unbound input in $($entry.Name): $($entry.Example)" }
        # A declared operation knows whether its example calls the kernel.
        if (!$Native -and $entry.Name -in $kernel) { continue }
        if (!$Native -and $entry.Example -match '\b(divide|polyline|offset|join_curves|fillet|extrude|solid_extrude|loft|sweep|planar|mesh|difference|intersection|union|cap|bounds)\(') { continue }
        try { [void]$code.Run($inputs, $lib); $ran++ }
        catch { throw "$($entry.Name): $($entry.Example) - $_" }
    }
    Write-Output "Reference passed search and overload checks, compiled $($entries.Count) examples and evaluated $ran (Native=$Native)"
} finally { $form.Dispose() }
