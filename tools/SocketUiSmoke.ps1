# Offscreen real GH canvas and real child controls, no system mouse or keyboard.
. "$PSScriptRoot/HostSmoke.ps1"
$block=New-SlgBlock
Set-SlgCode '1'
$attr=$block.Attributes
$attr.Pivot=[Drawing.PointF]::new(340,230)
$type=[Slg.BlockComponent]
$source=$type.GetField('source',36)
$center=$attr.GetType().GetMethod('SocketCenter',36)
$c=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
$c.Size=[Drawing.Size]::new(1100,760)
$c.Viewport.set_Zoom($false,1.5)
$c.Viewport.ComputeProjection()
[void]$c.Handle
function Field($obj,$key) { $obj.GetType().GetField($key,36).GetValue($obj) }
function Invoke-Ui($obj,$key,[object[]]$params=@()) { $obj.GetType().GetMethod($key,36).Invoke($obj,$params) }
function Pump { [Windows.Forms.Application]::DoEvents() }
function Open-Socket([bool]$side,[int]$slot,[bool]$existing) {
    $attr.PerformLayout()
    $p=$center.Invoke($attr,@($side,$slot,$existing))
    $box=$attr.Bounds
    $response=$attr.RespondToMouseDown($c,(New-SlgMouse $p.X $p.Y))
    Pump
    $ui=@($c.Controls | Where-Object { $_.GetType().Name -eq 'SocketInspector' })
    Assert-Slg ($response -eq 'Handled' -and $ui.Count -eq 1 -and $attr.Bounds -eq $box) "Open failed for $side $slot $existing"
    Assert-Slg ($c.ClientRectangle.Contains($ui[0].Bounds)) 'Inspector outside canvas'
    return $ui[0]
}
function Submit-Socket($ui) {
    Invoke-Ui $ui 'Submit'
    Pump
    if (!$ui.IsDisposed) {throw "Did not close: $($ui.GetType().GetProperty('Note',36).GetValue($ui))"}
}
try {
    $ui=Open-Socket $true 0 $false
    $scale=$c.DeviceDpi/96
    Assert-Slg ($ui.Width -le 233*$scale -and $ui.Height -le 170*$scale) "Oversize inspector $($ui.Size)"
    $name=Field $ui NameField
    $name.Text='lib'
    Invoke-Ui $ui Submit
    Assert-Slg (!$ui.IsDisposed -and $source.GetValue($block) -eq '1') 'Reserved name accepted'
    $name.Text='width'
    $guards=Field $ui Guards
    $c.Height=380
    $left=$ui.Left
    Invoke-Ui $guards Toggle
    Assert-Slg ($ui.Left -eq $left) 'Type picker jumped sideways'
    Assert-Slg ($c.ClientRectangle.Contains($ui.Bounds)) 'Guard choices off screen'
    [void](Invoke-Ui $guards HandleKey @([Windows.Forms.Keys]::End))
    Assert-Slg ((Field $guards scroll) -gt 0) 'Last type not revealed'
    $c.Height=760
    Invoke-Ui $guards Pick @('Number')
    Assert-Slg (!(Invoke-Ui $ui DismissFromOutside)) 'Lost draft'
    [void]$type.GetMethod('EditFromKeyboard',36).Invoke($block,@($c))
    Assert-Slg ($null -eq (Field $block inline) -and !$ui.IsDisposed) 'Inline editor stole socket draft'
    Submit-Socket $ui
    $port=$block.Params.Input[0]
    Assert-Slg ($source.GetValue($block) -match 'width: Number') 'Missing type'
    $ui=Open-Socket $false 1 $false
    (Field $ui NameField).Text='twice'
    (Field $ui ExpressionField).Text='width * 2'
    Submit-Socket $ui
    $ui=Open-Socket $true 0 $true
    (Field $ui NameField).Text='span'
    (Field $ui Tree).Checked=$true
    Invoke-Ui (Field $ui Guards) Pick @('Any')
    Submit-Socket $ui
    Assert-Slg ($source.GetValue($block) -match 'twice: span \* 2' -and !$source.GetValue($block).Contains('Number') -and
        (Field $block treeInputs).Contains('span') -and $block.Params.Input[0] -eq $port) 'Combined edit failed'
    foreach ($side in $false,$true) {
        $ui=Open-Socket $side ([int](!$side)) $true
        $before=$source.GetValue($block)
        $remove=Field $ui Remove
        $remove.PerformClick()
        Assert-Slg ($before -ceq $source.GetValue($block) -and $ui.GetType().GetProperty('Confirming',36).GetValue($ui)) 'Missing confirmation'
        $remove.PerformClick()
        Pump
        Assert-Slg $ui.IsDisposed 'Remove did not close'
    }
    Assert-Slg ($block.Params.Input.Count -eq 1 -and $block.Params.Output.NickName -eq 'R') 'Remove failed'
    $outside=$c.GetType().GetMethod('OnMouseDown',36)
    foreach ($i in 1..50) {
        $ui=Open-Socket $false 0 $true
        $event=[Windows.Forms.MouseEventArgs]::new('Left',1,8,8,0)
        $outside.Invoke($c,@($event))
        Pump
        Assert-Slg $ui.IsDisposed 'Outside dismissal retained inspector'
    }
    Write-Output 'Canvas inspector passed validation, guard edit, rename, Tree access, removal and 50 outside clicks.'
} finally { $c.Dispose() }
