# Exercise the real socket prompt controls without opening a desktop window.
. "$PSScriptRoot/HostSmoke.ps1"
$block=New-SlgBlock
Set-SlgCode '1'
$attr=$block.Attributes
$attr.PerformLayout()
$type=[Slg.BlockComponent]
$prompt=$type.GetNestedType('SocketPrompt',32).GetConstructors(36)[0]
$source=$type.GetField('source',36)
$command=$type.GetMethod('ChangePort',36)
$click=[Windows.Forms.Button].GetMethod('OnClick',36)
function Test-Prompt([bool]$isInput,$old,$new,$value) {
    $callback=[Action[string,string]]{
        param($n,$v)
        [void]$command.Invoke($block,@($isInput,$old,$n,$v))
    }
    $form=$prompt.Invoke(@($isInput,$old,$callback))
    try {
        $fields=@($form.Controls | Where-Object {$_ -is [Windows.Forms.TextBox]})
        $fields[0].Text=$new
        if ($null -eq $old) {
            if ($isInput) { ($form.Controls | Where-Object {$_ -is [Windows.Forms.ComboBox]}).SelectedItem=$value }
            else { $fields[1].Text=$value }
        }
        if ($null -eq $new) {
            $remove=$form.Controls | Where-Object Text -eq Remove
            $before=$source.GetValue($block)
            $click.Invoke($remove,@([EventArgs]::Empty))
            Assert-Slg ($remove.Text -eq 'Confirm' -and $before -ceq $source.GetValue($block)) 'Removal did not require confirmation'
            $click.Invoke($remove,@([EventArgs]::Empty))
        } else {
            $click.Invoke($form.AcceptButton,@([EventArgs]::Empty))
        }
        if ($form.DialogResult -ne 'OK') {throw ($form.Controls.Text -join ' ')}
    } finally {$form.Dispose()}
}
$hit=$attr.GetType().GetMethod('SocketHit',36)
$center=$attr.GetType().GetMethod('SocketCenter',36)
function Test-Hit([bool]$side,[int]$index,[bool]$remove) {
    $point=$center.Invoke($attr,@($side,$index,$remove))
    $button=$hit.Invoke($attr,@($point,[single]1.5))
    Assert-Slg ($null -ne $button -and $button.Input -eq $side -and $button.Index -eq $index -and $button.Remove -eq $remove) "Wrong button $side $index $remove"
    Assert-Slg ($null -eq $hit.Invoke($attr,@($point,[single]1))) 'Invisible button active'
    foreach ($port in ($block.Params.Input + $block.Params.Output)) {
        Assert-Slg (!$port.Attributes.Bounds.Contains($point)) 'Action would hit a socket instead'
    }
}
Test-Hit $true 0 $false
Test-Hit $false 0 $false
Test-Hit $false 1 $false
Test-Prompt $true $null 'width' 'Number'
Assert-Slg ($source.GetValue($block) -match 'width: Number') 'Missing type'
Test-Prompt $false $null 'twice' 'width * 2'
$attr.PerformLayout()
foreach ($p in $block.Params.Input[0],$block.Params.Output[1]) {
    Assert-Slg ($p.Attributes.GetType().Name -eq 'SocketLabel') 'Label cannot receive a double-click'
}
Test-Hit $true 1 $false
Test-Hit $true 0 $true
Test-Hit $false 1 $true
$c=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
$c.Size=[Drawing.Size]::new(900,600)
$menu=[Windows.Forms.ContextMenuStrip]::new()
try {
    $port=$block.Params.Input[0]
    [void]$type.GetMethod('AppendSocketItems',36).Invoke($block,@($menu,$c,$true,$port))
    $guards=$menu.Items[1].DropDownItems
    Assert-Slg (($guards | Where-Object Text -eq Number).Checked) 'Current guard not marked'
    ($guards | Where-Object Text -eq 'Any type').PerformClick()
    Assert-Slg (!$source.GetValue($block).Contains(': Number')) 'Guard not cleared'
    ($guards | Where-Object Text -eq Number).PerformClick()
    Assert-Slg ($source.GetValue($block).Contains(': Number')) 'Guard not restored'
    $menu.Items[2].PerformClick()
    Assert-Slg ($type.GetField('treeInputs',36).GetValue($block).Contains('width')) 'Tree toggle failed'
    foreach ($key in 'Escape','Enter') {
        $port.Attributes.RespondToMouseDoubleClick($c,(New-SlgMouse 0 0)) | Out-Null
        $field=$c.Controls | Where-Object { $_.GetType().Name -eq 'LabelField' }
        Assert-Slg ($field.SelectedText -ceq 'width') 'Label not selected'
        $field.Text='span'
        $field.GetType().GetMethod('ProcessCmdKey',36).Invoke($field,@([Windows.Forms.Message]::new(),[Windows.Forms.Keys]$key)) | Out-Null
        Assert-Slg ($field.IsDisposed -and (($port.NickName -ceq 'span') -eq ($key -eq 'Enter'))) "Rename $key failed"
    }
} finally { $menu.Dispose(); $c.Dispose() }
Test-Prompt $false 'twice' 'doubled'
Assert-Slg ($source.GetValue($block) -match 'doubled: span \* 2') 'Rename failed'
Test-Prompt $false 'doubled' $null
Test-Prompt $true 'span' $null
Assert-Slg ($block.Params.Input.Count -eq 1 -and $block.Params.Output.NickName -eq 'R') 'Remove failed'
Write-Output 'Socket edges, labels, typed input, expression, rename, confirmed removal passed.'
