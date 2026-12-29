# Real GH canvas events after the Alt modifier gate. No simulated global keyboard input.
param([string]$Rhino = 'C:/Program Files/Rhino 8')
. "$PSScriptRoot/HostSmoke.ps1" -Rhino $Rhino
$block = New-SlgBlock
$attr = $block.Attributes
$begin = $attr.GetType().GetMethod('BeginScrub',36)
$active = $attr.GetType().GetField('scrub',36)
$sourceField = $block.GetType().GetField('source',36)
$inner = [Grasshopper.Kernel.Attributes.GH_ComponentAttributes].GetField('m_innerBounds',36)
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()

function New-ScrubEvent([int]$column, [int]$pixels) {
    $rect = $inner.GetValue($attr)
    $point = [Drawing.PointF]::new(($rect.Left + 30 + 6.6 * $column + 3), ($rect.Top + 12))
    [Grasshopper.GUI.GH_CanvasMouseEvent]::new([Drawing.Point]::new($pixels,0),$point,[Windows.Forms.MouseButtons]::Left,1,0)
}
function Test-Scrub($text, $column, [int]$pixels, $expected) {
    Set-SlgCode $text
    $attr.PerformLayout()
    $port = $block.Params.Input[0]
    $start = New-ScrubEvent $column 0
    $stop = New-ScrubEvent $column ([int]($pixels * [Math]::Max(8,[int][Math]::Round($canvas.DeviceDpi / 12.0)) / 8))
    Assert-Slg ($begin.Invoke($attr,@($canvas,$start))) "Missed literal $text"
    [void]$attr.RespondToMouseMove($canvas,$stop)
    Assert-Slg ($sourceField.GetValue($block) -ceq $text) 'Mouse move committed draft'
    Assert-Slg ($active.GetValue($attr).Result -ceq $expected) "Wrong draft $($active.GetValue($attr).Result)"
    Assert-Slg ($attr.RespondToMouseUp($canvas,$stop) -eq 'Release') 'Mouse capture not released'
    Assert-Slg ($sourceField.GetValue($block) -ceq $expected) "Wrong commit $text"
    Assert-Slg ($block.Params.Input[0] -eq $port) 'Scrubbing replaced a socket'
}

try {
    Test-Scrub "// pitch`r`n`twidth + 1.20mm" 14 16 "// pitch`r`n`twidth + 1.22mm"
    Test-Scrub '-3.00E-2rad' 1 8 '-2.99E-2rad'
    Test-Scrub '.25m' 0 -8 '.24m'
    Test-Scrub '10 - 1' 5 -16 '10 - -1'
    $literal = $attr.GetType().GetNestedType('NumericScrub',32)
    foreach ($prefix in "10`n","10`n// subtract`n") {
        $line = ($prefix -split "`n").Length - 1
        $drag = $literal.GetMethod('TryStart').Invoke($null,@(($prefix + '-1'),[int]$line,0,1,96,0))
        $drag.Update(-8)
        Assert-Slg ($drag.Result -ceq ($prefix + '-0')) 'Lost multiline binary minus'
        [void][Slg.Script]::Compile($drag.Result)
    }
    Test-Scrub 'count * 01' 8 8 'count * 02'
    Test-Scrub '0.1cm' 0 -16 '-0.1cm'
    Test-Scrub '30deg' 3 5 '30deg'
    Set-SlgCode '"45" // 123'
    $attr.PerformLayout()
    foreach($col in 1,8) {
        Assert-Slg (!$begin.Invoke($attr,@($canvas,(New-ScrubEvent $col 0)))) 'Text or comment treated as a number'
    }
    Set-SlgCode '20mm'
    $attr.PerformLayout()
    Assert-Slg ($begin.Invoke($attr,@($canvas,(New-ScrubEvent 0 0)))) 'Missed cancel hit'
    [void]$attr.RespondToMouseMove($canvas,(New-ScrubEvent 0 80))
    $escape = [Windows.Forms.KeyEventArgs]::new([Windows.Forms.Keys]::Escape)
    Assert-Slg ($attr.RespondToKeyDown($canvas,$escape) -eq 'Release') 'Escape failed'
    Assert-Slg ($null -eq $active.GetValue($attr) -and $sourceField.GetValue($block) -ceq '20mm') 'Cancel retained draft'
    Write-Output 'Numeric scrubbing passed unit, precision, signed, exponent, tab, port, text, cancellation and commit checks'
} finally { $canvas.Dispose() }
