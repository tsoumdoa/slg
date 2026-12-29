# Run in a fresh PowerShell 7 process after a Release build.
param([string]$Rhino = 'C:/Program Files/Rhino 8')
$ErrorActionPreference = 'Stop'
$bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
foreach ($file in "$Rhino/System/RhinoCommon.dll", "$bin/Slg.Core.dll", "$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
$lib = [Slg.Geometry]::Library(1000)
$preview = [Slg.Geometry].Assembly.GetType('Slg.GeometryPreview', $true)
function New-Thumbnail([string]$source) {
    $values = [Slg.Script]::Compile($source).RunOutputs($null, $lib)
    return $preview.GetMethod('Create').Invoke($null, (,$values))
}
function Test-Thumbnail([string]$source) {
    $thumb = New-Thumbnail $source
    if (!$thumb) { throw "Missing thumbnail for $source" }
    $image = [Drawing.Bitmap]::new(200,120)
    $g = [Drawing.Graphics]::FromImage($image)
    try {
        $g.TranslateTransform(2,3)
        $g.SetClip([Drawing.Rectangle]::new(0,0,175,115))
        $clip = $g.ClipBounds
        $thumb.Draw($g, [Drawing.RectangleF]::new(10,10,180,100))
        if ($g.Transform.OffsetX -ne 2 -or $g.Transform.OffsetY -ne 3 -or !$g.ClipBounds.Equals($clip)) {
            throw 'Preview changed the canvas graphics state'
        }
        if ($image.GetPixel(11,30).A -or $image.GetPixel(180,50).A -or $image.GetPixel(30,115).A) {
            throw 'Preview drew outside its rectangle or inherited clip'
        }
        $ink = 0
        for ($x = 12; $x -lt 177; $x+=2) {
            for ($y = 13; $y -lt 113; $y+=2) {
                if ($image.GetPixel($x,$y).R -gt 60) { $ink++ }
            }
        }
        if (!$ink) { throw "Blank thumbnail for $source" }
    } finally { $g.Dispose(); $image.Dispose() }
}
if (New-Thumbnail 'out { n: 5, labels: ["one", "two"], empty: [] }') { throw 'Non-geometry preview' }
foreach ($source in 'origin', 'line(origin,point(1,2))', 'vector(1,2,3)', 'world_xy', 'box(1,2,3)',
    'arc(1,90deg)', 'ellipse(1,2)', 'circle(1)', 'rec(3,1)', 'sphere(3)', 'cylinder(2,1)',
    'tree([[point(1,2)],[],[point(3,4)]])', 'point(1000000000000 + range(10),0)') {
    Test-Thumbnail $source
}
foreach ($name in 'pedestals','attractor','splice','local-axes','canopies','terraces') {
    Test-Thumbnail ([IO.File]::ReadAllText("$PSScriptRoot/../examples/$name.slg"))
}
Test-Thumbnail 'out { ids: range(2048), shape: origin }'
Test-Thumbnail 'out { ids: range(8000), shape: circle(5) }'
$many = New-Thumbnail 'circle(range(1,5000))'
if (!$preview.GetField('truncated',36).GetValue($many)) { throw 'No sample limit' }
$numPoints = 0
foreach ($row in $preview.GetField('paths',36).GetValue($many)) { $numPoints += $row.Item2.Length }
if ($numPoints -lt 100 -or $numPoints -gt 4096) { throw "Invalid geometry budget $numPoints" }
Write-Output 'Geometry snapshots passed analytic shapes, trees, six examples, clipping and sample limits'
