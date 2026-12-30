# Use the real GH attribute routes, including a move handled before GH's
# generic invalidation pass. No top-level window, keyboard or clipboard.
. "$PSScriptRoot/HostSmoke.ps1"
$block=New-SlgBlock
Set-SlgCode "in { width: Number, depth: Number }`nout { profile: rec(width,depth), area: width*depth }"
$attr=$block.Attributes
$attr.Pivot=[Drawing.PointF]::new(360,200)
$attr.ExpireLayout()
$attr.PerformLayout()
$initial=$attr.Bounds
$hit=$attr.GetType().GetMethod('SocketHit',36)
$center=$attr.GetType().GetMethod('SocketCenter',36)
$hover=$attr.GetType().GetField('hoveredSocket',36)
$c=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
$c.Size=[Drawing.Size]::new(960,700)
$c.Viewport.set_Zoom($false,1.5)
$c.Viewport.ComputeProjection()
function Move-Socket([Drawing.PointF]$p) {
    $e=[Grasshopper.GUI.GH_CanvasMouseEvent]::new([Drawing.Point]::Empty,$p,[Windows.Forms.MouseButtons]::None,0,0)
    [void]$attr.RespondToMouseMove($c,$e)
    return $hover.GetValue($attr)
}
try {
    foreach ($side in $true,$false) {
        foreach ($slot in 0..2) {
            foreach ($existing in $false,$true) {
                if ($existing -and $slot -eq 2) {continue}
                $p=$center.Invoke($attr,@($side,$slot,$existing))
                $button=$hit.Invoke($attr,@($p,[single]1.5))
                Assert-Slg ($null -ne $button -and $button.Input -eq $side -and $button.Index -eq $slot -and $button.Existing -eq $existing) "Wrong target $side $slot $existing"
                Assert-Slg ($null -eq $hit.Invoke($attr,@($p,[single]1))) 'Hidden button active'
                Assert-Slg ((Move-Socket $p) -eq $button) 'Hover does not match hit'
                Assert-Slg ($null -eq (Move-Socket $attr.Pivot)) 'Stale hover on code'
                foreach ($port in ($block.Params.Input + $block.Params.Output)) {
                    Assert-Slg (!$port.Attributes.Bounds.Contains($p)) 'Action captured a label'
                }
            }
        }
    }
    foreach ($port in $block.Params.Input) {
        Assert-Slg ($null -eq (Move-Socket $port.Attributes.InputGrip)) 'Wire grip captured by button'
    }
    Assert-Slg ($initial -eq $attr.Bounds) 'Hover shifted the block'
    Write-Output 'Hover insertion, editing, wire separation, zoom and fixed bounds passed.'
} finally { $c.Dispose() }
