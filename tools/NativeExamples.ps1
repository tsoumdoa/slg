# Replay the actual archived objects under RhinoCore without installing SLG
# into the user's component server. Resolve archived proxy GUIDs explicitly.
param([Parameter(Mandatory)][string]$Definitions)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ExampleArchive.ps1"
foreach ($name in $exampleOutputs.Keys | Sort-Object) {
    $doc = [Grasshopper.Kernel.GH_Document]::new()
    try {
        $archive = [GH_IO.Serialization.GH_Archive]::new()
        if (!$archive.ReadFromFile("$Definitions/$name.gh")) { throw "Read $name" }
        $objects = $archive.GetRootNode.FindChunk('Definition').FindChunk('DefinitionObjects')
        $ports = @{}
        $viewers = @()
        $blocks = @()
        for ($i=0; $i -lt $objects.GetInt32('ObjectCount'); $i++) {
            $entry = $objects.FindChunk('Object',$i)
            $part = switch ($entry.GetString('Name')) {
                'Number Slider' { [Grasshopper.Kernel.Special.GH_NumberSlider]::new() }
                'Panel' { [Grasshopper.Kernel.Special.GH_Panel]::new() }
                'Geometry' { [Grasshopper.Kernel.Parameters.Param_Geometry]::new() }
                default { [Slg.BlockComponent]::new() }
            }
            $part.CreateAttributes()
            if ($part.ComponentGuid -ne $entry.GetGuid('GUID') -or !$part.Read($entry.FindChunk('Container'))) {
                throw "Object $i did not deserialize in $name"
            }
            [void]$doc.AddObject($part,$false)
            if ($part -is [Slg.BlockComponent]) {
                $blocks += $part
                $inputs = $part.Params.Input
                foreach ($output in $part.Params.Output) { $ports[$output.InstanceGuid]=$output }
            } else {
                $ports[$part.InstanceGuid]=$part
                $inputs = @($part)
                if ($part.SourceCount -gt 0) { $viewers += $part }
            }
            foreach ($inputPort in $inputs) {
                if (!$inputPort.SourceCount) { continue }
                if ($inputPort.SourceCount -ne 1) { throw "Unexpected source count in $name" }
                $upstream = $ports[$inputPort.Sources[0].ProxyGuid]
                if (!$upstream) { throw "Missing archived wire in $name" }
                $inputPort.RemoveAllSources()
                $inputPort.AddSource($upstream)
            }
        }
        $doc.Enabled=$true
        $doc.NewSolution($true)
        foreach ($part in $blocks + $viewers) {
            $errors = $part.RuntimeMessages([Grasshopper.Kernel.GH_RuntimeMessageLevel]::Error)
            if ($errors.Count) { throw "$name $($part.NickName) failed $errors" }
        }
        $targets = @($exampleOutputs[$name])
        if ($viewers.Count -ne $targets.Count) { throw "Incorrect viewer count for $name" }
        foreach ($viewer in $viewers) {
            $socket = $viewer.Sources[0].NickName
            if ($socket -cnotin $targets -or !$viewer.VolatileDataCount) { throw "Missing $name result on $socket" }
            if ($name -ne 'parent-match' -and ($viewer.Hidden -or !$viewer.ClippingBox.IsValid)) {
                throw "No preview bounds on $name $socket"
            }
        }
        Write-Output "$name solved with $($viewers.Count) populated viewer(s)"
        if ($env:SLG_BENCH_SLIDERS -eq '1' -and $name -in 'slider-faces','helix') {
            # Exercise the full document, including GH conversion and downstream
            # recipients. Change one slider at a time and leave the rest intact.
            $sweeps = if ($name -eq 'helix') { @{twist=120} } else { @{height=3000;minArea=3} }
            foreach ($key in $sweeps.Keys) {
                $slider = $doc.Objects | Where-Object NickName -CEQ $key
                if ($slider -isnot [Grasshopper.Kernel.Special.GH_NumberSlider]) { throw "Missing $key" }
                $initial = $slider.CurrentValue
                $times = [double[]]::new(9)
                for ($batch=-1; $batch -lt 9; $batch++) {
                    $timer = [Diagnostics.Stopwatch]::StartNew()
                    for ($tick=0; $tick -lt 12; $tick++) {
                        $slider.SetSliderValue([decimal]($sweeps[$key]+$tick%2))
                        $slider.ExpireSolution($false)
                        $doc.NewSolution($false)
                    }
                    $timer.Stop()
                    if ($batch -ge 0) { $times[$batch]=$timer.Elapsed.TotalMilliseconds/12 }
                    foreach ($block in $blocks) {
                        if ($block.RuntimeMessages([Grasshopper.Kernel.GH_RuntimeMessageLevel]::Error).Count) {
                            throw "Failed solve on $key"
                        }
                    }
                    if (!$viewers[0].VolatileDataCount) { throw "No preview data for $key" }
                }
                [Array]::Sort($times)
                Write-Output ("Slider {0}/{1} median {2:F3} ms per document solve" -f $name,$key,$times[4])
                $slider.SetSliderValue($initial)
                $slider.ExpireSolution($true)
            }
        }
    } finally { $doc.Dispose() }
}
