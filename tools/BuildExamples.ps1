# Run in a fresh PowerShell 7 process after a Release build, with Rhino 8 installed.
# Each script also runs on one block. In a diagram, "// --- name" exports a
# binding from the preceding section and subsequent sections wire it by name.
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$OutputDirectory = "$PSScriptRoot/../artifacts/Examples"
)
$ErrorActionPreference = 'Stop'
$gh = "$Rhino/Plug-ins/Grasshopper"
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$Rhino/System/Eto.dll", "$gh/GH_IO.dll",
         "$gh/Grasshopper.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$folder = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$library = [Slg.Geometry]::Library(1)
$apply = [Slg.BlockComponent].GetMethod('ApplySource', [Reflection.BindingFlags]'Instance,NonPublic')
$toTree = [Slg.BlockComponent].GetMethod('OutputTree', [Reflection.BindingFlags]'Static,NonPublic')
$fromTree = [Slg.BlockComponent].GetMethod('ReadData', [Reflection.BindingFlags]'Static,NonPublic')

function New-ExampleArchive($name, $count) {
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    $definition = $archive.CreateTopLevelNode('Definition')
    $definition.SetVersion('plugin_version', 1, 0, 7)
    $header = $definition.CreateChunk('DocumentHeader')
    $header.SetGuid('DocumentID', [guid]::NewGuid())
    $header.SetString('Preview', 'Shaded')
    $properties = $definition.CreateChunk('DefinitionProperties')
    $properties.SetString('Name', "$name.gh")
    $properties.SetString('Description', 'Double-click a block to edit. Zoom Extents in Rhino to view geometry.')
    $properties.SetDate('Date', [datetime]::Now)
    $properties.CreateChunk('Revisions').SetInt32('RevisionCount', 0)
    $properties.CreateChunk('Views').SetInt32('ViewCount', 0)
    $view = $properties.CreateChunk('Projection')
    $view.SetDrawingPoint('Target', [Drawing.Point]::Empty)
    $view.SetSingle('Zoom', 0.85)
    $definition.CreateChunk('RcpLayout').SetInt32('GroupCount', 0)
    $definition.CreateChunk('GHALibraries').SetInt32('Count', 0)
    $definition.CreateChunk('DefinitionObjects').SetInt32('ObjectCount', $count)
    return $archive
}

function Test-ExampleArchive($path, $sources, $expected) {
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    if (!$archive.ReadFromFile($path)) { throw "Failed to read $path" }
    $objects = $archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
    if ($objects.GetInt32('ObjectCount') -ne $sources.Count) { throw 'Block count mismatch' }

    # Resolve each archived wire's proxy GUID to a real upstream GH data tree.
    # This exercises the component's conversions without opening a Rhino document.
    $trees = @{}
    $wireCount = 0
    for ($i = 0; $i -lt $sources.Count; $i++) {
        $entry = $objects.FindChunk('Object', $i)
        $reader = $entry.FindChunk('Container')
        $block = [Slg.BlockComponent]::new()
        $block.CreateAttributes()
        if ($entry.GetGuid('GUID') -ne $block.ComponentGuid -or !$block.Read($reader) -or
            $reader.GetString('SlgSource') -cne $sources[$i]) { throw "Block $i changed on reload" }
        $values = [Collections.Generic.Dictionary[string,object]]::new()
        foreach ($port in $block.Params.Input) {
            if ($port.NickName -ceq 'lib') { continue }
            $id = $port.Sources[0].ProxyGuid
            if ($port.SourceCount -ne 1 -or !$trees.ContainsKey($id)) { throw "Broken wire to $($port.NickName)" }
            $values.Add($port.NickName, $fromTree.Invoke($null, (,$trees[$id])))
            $wireCount++
        }
        $results = [Slg.Script]::Compile($sources[$i]).RunOutputs($values, $library)
        foreach ($port in $block.Params.Output) {
            $trees[$port.InstanceGuid] = $toTree.Invoke($null, @($port.NickName, $results[$port.NickName]))
        }
    }
    if ($sources.Count -gt 1 -and $wireCount -lt 1) { throw 'No wires found' }
    # Compare the wired evaluation to the original, including all empty paths.
    foreach ($key in $expected.Keys) {
        $wanted = [Slg.Shapes]::ToTree($expected[$key]).Branches
        $actual = [Slg.Shapes]::ToTree($results[$key]).Branches
        if ($wanted.Count -ne $actual.Count) { throw "Wrong path count on $key" }
        foreach ($branch in $wanted.Keys) {
            if (!$actual.ContainsKey($branch) -or
                ![Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($wanted[$branch], $actual[$branch])) {
                throw "Output $key differs at path {$branch}"
            }
        }
    }
    Write-Output "$path verified (blocks $($sources.Count), wires $wireCount, outputs $($expected.Count))"
}

foreach ($name in 'canopies', 'terraces', 'braces', 'frame', 'local-axes', 'conditional-grid', 'mixed-filter', 'attractor', 'splice', 'pedestals') {
    $text = [IO.File]::ReadAllText("$PSScriptRoot/../examples/$name.slg")
    $expected = [Slg.Script]::Compile($text).RunOutputs($null, $library)
    # Also check design dimensions independently of the archive round trip.
    switch ($name) {
        'attractor' {
            if ($expected['cables'].Length -ne 7 -or [Math]::Abs($expected['total'] - 13.3328828746567) -gt 1e-9) {
                throw 'Attractor cable schedule changed'
            }
        }
        'pedestals' {
            $stems = $expected['stems']
            if ($stems.Length -ne 2 -or [Math]::Abs($stems[0].Direction.Z - 0.9) -gt 1e-9 -or
                [Math]::Abs($stems[1].Direction.Y - 0.3) -gt 1e-9) { throw 'Incorrect overload or default distance' }
        }
        'splice' {
            $lower = $expected['bottom'].Branches
            $upper = $expected['top'].Branches
            if ($lower.Count -ne 6 -or $upper.Count -ne 6) { throw 'Missing splice branches' }
            foreach ($i in 0..5) {
                $z = $lower["$i"][0].To.Z
                if ([Math]::Abs($z - (0.75 + $i * 0.3)) -gt 1e-9 -or
                    [Math]::Abs($upper["$i"][0].From.Z - $z - 0.03) -gt 1e-9) { throw "Incorrect joint on fin $i" }
            }
        }
    }
    $parts = $text -csplit '(?m)^// --- (\w+)\r?$'
    $sources = for ($i = 0; $i -lt $parts.Count; $i += 2) {
        $source = $parts[$i].Trim()
        if ($i + 1 -lt $parts.Count) {
            $key = $parts[$i + 1]
            $source += "`nout { ${key}: $key }"
        }
        $source
    }
    $sources = @($sources)
    $archive = New-ExampleArchive $name $sources.Count
    $objects = $archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
    $upstream = [Collections.Generic.Dictionary[string,object]]::new()
    $left = 45
    for ($i = 0; $i -lt $sources.Count; $i++) {
        $block = [Slg.BlockComponent]::new()
        $block.CreateAttributes()
        $apply.Invoke($block, @([string]$sources[$i]))
        if ($name -in 'attractor','pedestals','splice','local-axes','conditional-grid' -and $i -eq $sources.Count - 1) {
            $block.GetType().GetField('showGeometry',36).SetValue($block, $true)
            $block.Attributes.ExpireLayout()
        }
        # Show the full vertically formatted chains on first open.
        $rows = $sources[$i].TrimEnd() -split "\r?\n"
        if ($rows.Count -gt 12) {
            $columns = ($rows | ForEach-Object { $_.Length } | Measure-Object -Maximum).Maximum
            $block.GetType().GetField('codeWidth',36).SetValue($block, [single](48 + 6.6 * $columns))
            $block.GetType().GetField('codeHeight',36).SetValue($block, [single](12 + 15 * $rows.Count))
            $block.Attributes.ExpireLayout()
        }
        $block.Attributes.PerformLayout()
        $block.Attributes.Pivot = [Drawing.PointF]::new(($left - $block.Attributes.Bounds.Left), [Math]::Max(155.0, 30 + $block.Attributes.Bounds.Height / 2))
        $block.Attributes.ExpireLayout()
        $block.Attributes.PerformLayout()
        $left = $block.Attributes.Bounds.Right + 75
        foreach ($port in $block.Params.Input) {
            if ($port.NickName -cne 'lib') { $port.AddSource($upstream[$port.NickName]) }
        }
        foreach ($port in $block.Params.Output) { $upstream.Add($port.NickName, $port) }
        $entry = $objects.CreateChunk('Object', $i)
        $entry.SetGuid('GUID', $block.ComponentGuid)
        $entry.SetString('Name', $block.Name)
        if (!$block.Write($entry.CreateChunk('Container'))) { throw "Failed to serialize block $i" }
    }
    $path = Join-Path $folder "$name.gh"
    if (!$archive.WriteToFile($path, $true, $false)) { throw "Failed to write $path" }
    Test-ExampleArchive $path $sources $expected
}

# A native multiline Panel feeds a shared library to two independent consumers.
$work = "$PSScriptRoot/../examples/workshop"
$rules = [IO.File]::ReadAllText("$work/rails.lib.slg").TrimEnd()
$panel = [Grasshopper.Kernel.Special.GH_Panel]::new()
$panel.CreateAttributes()
$panel.NickName = 'Shared rail rules'
$panel.Properties.Multiline = $true
$panel.UserText = $rules
$panel.Attributes.Pivot = [Drawing.PointF]::new(35,250)
$panel.Attributes.Bounds = [Drawing.RectangleF]::new(35,250,610,225)
$panel.Attributes.PerformLayout()
$archive = New-ExampleArchive 'workshop' 4
$objects = $archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
$parts = @($panel)
$upstream = @{}
foreach ($file in '01-measure','02-schedule','03-rack') {
    $block = [Slg.BlockComponent]::new()
    $block.CreateAttributes()
    if ($parts.Count -gt 1) { $block.GetType().GetField('module',36).SetValue($block,$rules) }
    $apply.Invoke($block,@([IO.File]::ReadAllText("$work/$file.slg").TrimEnd()))
    if ($parts.Count -eq 3) { $block.GetType().GetField('showGeometry',36).SetValue($block,$true) }
    $block.Attributes.Pivot = [Drawing.PointF]::new(@(0,310,1020,1020)[$parts.Count],@(0,115,130,445)[$parts.Count])
    $block.Attributes.ExpireLayout()
    $block.Attributes.PerformLayout()
    if ($parts.Count -eq 1) {
        foreach ($port in $block.Params.Output) { $upstream[$port.NickName] = $port }
    } else {
        foreach ($port in $block.Params.Input) {
            if ($port.NickName -ceq 'lib') { $port.AddSource($panel) }
            else { $port.AddSource($upstream[$port.NickName]) }
        }
    }
    $parts += $block
}
foreach ($i in 0..3) {
    $entry = $objects.CreateChunk('Object',$i)
    $entry.SetGuid('GUID',$parts[$i].ComponentGuid)
    $entry.SetString('Name',$parts[$i].Name)
    if (!$parts[$i].Write($entry.CreateChunk('Container'))) { throw "Workshop write $i" }
}
$path = Join-Path $folder 'workshop.gh'
if (!$archive.WriteToFile($path,$true,$false)) { throw "Workshop archive write" }
$archive = [GH_IO.Serialization.GH_Archive]::new()
if (!$archive.ReadFromFile($path)) { throw 'Workshop archive read' }
$objects = $archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
$wires = @{}
foreach ($i in 0..3) {
    $reader = $objects.FindChunk('Object',$i).FindChunk('Container')
    if (!$i) {
        $panel = [Grasshopper.Kernel.Special.GH_Panel]::new()
        $panel.CreateAttributes()
        if (!$panel.Read($reader) -or !$panel.Properties.Multiline -or
            $panel.UserText.ReplaceLineEndings() -cne $rules.ReplaceLineEndings()) { throw 'Lost workshop rules' }
        continue
    }
    $block = [Slg.BlockComponent]::new()
    $block.CreateAttributes()
    if (!$block.Read($reader)) { throw "Workshop read $i" }
    $inputs = [Collections.Generic.Dictionary[string,object]]::new()
    $mod = ''
    if ($i -gt 1) {
        foreach ($port in $block.Params.Input) {
            $id = $port.Sources[0].ProxyGuid
            if ($port.SourceCount -ne 1) { throw 'Wrong workshop source count' }
            if ($port.NickName -ceq 'lib') {
                if ($id -ne $panel.InstanceGuid) { throw 'Wrong workshop module source' }
                $mod = $panel.UserText
            } else { $inputs.Add($port.NickName,$fromTree.Invoke($null,(,$wires[$id]))) }
        }
    }
    $results = [Slg.Script]::Compile($reader.GetString('SlgSource'),$mod).RunOutputs($inputs,$library)
    foreach ($port in $block.Params.Output) {
        $wires[$port.InstanceGuid] = $toTree.Invoke($null,@($port.NickName,$results[$port.NickName]))
    }
    if ($i -eq 2) { $schedule = $results }
}
if ([Math]::Abs($schedule['total'] - 3.69) -gt 1e-9 -or $results['rails'].Branches['1'].Count -ne 0 -or
    $results['tags'].Branches['0'].Count -ne 3 -or $results['tags'].Branches['2'].Count -ne 2) { throw 'Workshop result changed' }
Write-Output "$path verified (3 blocks, 1 Panel, 5 wires, 5 rails)"
