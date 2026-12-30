function New-ExampleArchive($name, $count) {
    $archive = [GH_IO.Serialization.GH_Archive]::new()
    $definition = $archive.CreateTopLevelNode('Definition')
    $definition.SetVersion('plugin_version', 1, 0, 7)
    $header = $definition.CreateChunk('DocumentHeader')
    $header.SetGuid('DocumentID', [guid]::NewGuid())
    $header.SetString('Preview', 'Shaded')
    $properties = $definition.CreateChunk('DefinitionProperties')
    $properties.SetString('Name', "$name.gh")
    $description = if ($name -eq 'parent-match') { 'The Panel shows the scaled values by path.' }
        else { 'Double-click a block to edit. Geometry parameters preview the result in Rhino. Use Zoom Extents.' }
    $properties.SetString('Description', $description)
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

# Keep previews on ordinary GH parameters, so a user can hide any one result.
# The numeric tree example uses a Panel to show values and addresses instead.
$exampleOutputs = @{
    helix='fins','diffuser','base'
    canopies='pads','posts','discs'
    terraces='beds','plants'
    braces='braces','low','high'
    frame='outline','axis'
    'local-axes'='local_frame','global_frame','along_normal'
    'conditional-grid'='outlines'
    'mixed-filter'='kept'
    attractor='guide','cables','pads'
    splice='bottom','top','joints'
    pedestals='bases','tops','stems'
    'parent-match'='values'
    landings='flights'
    workshop='rails'
    'slider-faces'='kept'
    'mesh-faces'='kept'
}

function Add-ExampleViewers($objects, $name, $blocks) {
    $targets = @($exampleOutputs[$name])
    if (!$targets.Count) { throw "Missing viewer selection for $name" }
    $index = $objects.GetInt32('ObjectCount') - $targets.Count
    $written = 0
    $occupied = [Collections.Generic.List[Drawing.RectangleF]]::new()
    foreach ($block in $blocks) { $occupied.Add($block.Attributes.Bounds) }
    foreach ($block in $blocks) {
        foreach ($port in $block.Params.Output) {
            if ($port.NickName -cnotin $targets) { continue }
            if ($name -eq 'parent-match') {
                $viewer = [Grasshopper.Kernel.Special.GH_Panel]::new()
                $viewer.CreateAttributes()
                $x = $block.Attributes.Bounds.Right + 70
                $y = $block.Attributes.Bounds.Top
                $viewer.Attributes.Pivot = [Drawing.PointF]::new($x,$y)
                $viewer.Attributes.Bounds = [Drawing.RectangleF]::new($x,$y,180,240)
                $viewer.Attributes.PerformLayout()
            } else {
                $viewer = $block.GetType().GetMethod('CreateViewer',36).Invoke($block,@($port,$occupied))
            }
            $viewer.AddSource($port)
            $occupied.Add($viewer.Attributes.Bounds)
            $entry = $objects.CreateChunk('Object', $index + $written)
            $entry.SetGuid('GUID', $viewer.ComponentGuid)
            $entry.SetString('Name', $viewer.Name)
            if (!$viewer.Write($entry.CreateChunk('Container'))) { throw "Viewer write $name" }
            $written++
        }
    }
    if ($written -ne $targets.Count) { throw "Wrong viewer count for $name ($written)" }
}

function Test-ExampleViewers($objects, $name, $start) {
    $targets = @($exampleOutputs[$name])
    if ($objects.GetInt32('ObjectCount') -ne $start + $targets.Count) { throw "Object count for $name" }
    for ($i=0; $i -lt $targets.Count; $i++) {
        $entry = $objects.FindChunk('Object',$start + $i)
        $viewer = if ($name -eq 'parent-match') { [Grasshopper.Kernel.Special.GH_Panel]::new() }
            else { [Grasshopper.Kernel.Parameters.Param_Geometry]::new() }
        $viewer.CreateAttributes()
        if ($viewer.ComponentGuid -ne $entry.GetGuid('GUID') -or !$viewer.Read($entry.FindChunk('Container')) -or
            $viewer.SourceCount -ne 1 -or !$viewer.Sources[0].ProxyGuid -or
            ($name -ne 'parent-match' -and $viewer.Hidden)) { throw "Viewer reload $name index $i" }
    }
}
