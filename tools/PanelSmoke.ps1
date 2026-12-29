# Additional GH hit-testing and layout regressions, in the same process as the host checks.
. "$PSScriptRoot/HostSmoke.ps1"

$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    foreach ($count in 1, 3, 8) {
        $block = New-SlgBlock
        $results = (1..$count | ForEach-Object { "value$($_): $_" }) -join ", "
        Set-SlgCode "// Test`n`n// Details`nout { $results }"
        $attr = $block.Attributes
        $attr.Pivot = [Drawing.PointF]::new(102.5, 157.75)
        $attr.PerformLayout()
        $bounds = $attr.Bounds
        $down = New-SlgMouse ($bounds.Right - 5) ($bounds.Bottom - 4)
        $shrink = New-SlgMouse ($bounds.Left - 800) ($bounds.Top - 800)
        Assert-Slg ($attr.RespondToMouseDown($canvas, $down) -eq 'Capture') "Missed resize corner"
        [void]$attr.RespondToMouseMove($canvas, $shrink)
        [void]$attr.RespondToMouseUp($canvas, $shrink)
        $attr.PerformLayout()
        $small = $attr.Bounds
        Assert-Slg ([Math]::Abs($small.Left - $bounds.Left) -lt 1 -and
            [Math]::Abs($small.Top - $bounds.Top) -lt 1) "Clamping moved the top-left corner"
        $resizeBox = [Drawing.RectangleF]::new(($small.Right - 12), ($small.Bottom - 12), 12, 12)
        foreach ($output in $block.Params.Output) {
            Assert-Slg (!$resizeBox.IntersectsWith($output.Attributes.Bounds)) "Port intercepts resize"
            Assert-Slg ($output.Attributes.OutputGrip.Y -lt $resizeBox.Top - 4) "Output too close to handle"
        }
        foreach ($step in 1, 2) {
            $toggle = New-SlgMouse ($attr.Bounds.Right - 12) ($attr.Bounds.Top + 11)
            [void]$attr.RespondToMouseDown($canvas, $toggle)
            $attr.PerformLayout()
        }
        Assert-Slg ($small.Size -eq $attr.Bounds.Size) "Unfolding discarded custom size"
    }
} finally { $canvas.Dispose() }
Write-Output "Panel resize clamping, port clearance and unfold checks passed"

$block = New-SlgBlock
Set-SlgCode 'circle(5)'
$block.Attributes.PerformLayout()
$originalHeight = $block.Attributes.Bounds.Height
$block.GetType().GetMethod('ToggleGeometry',36).Invoke($block,@())
$block.Attributes.PerformLayout()
Assert-Slg ($block.Attributes.Bounds.Height -gt $originalHeight + 100) "No preview space"
$copy = New-SlgBlock
Read-SlgBlock $copy (Save-SlgBlock)
$copy.Attributes.PerformLayout()
Assert-Slg ($copy.Attributes.Bounds.Size -eq $block.Attributes.Bounds.Size) "Preview setting changed on reload"
Write-Output 'Panel preview layout and persistence passed'
