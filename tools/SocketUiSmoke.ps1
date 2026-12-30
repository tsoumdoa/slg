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
$add=$attr.GetType().GetMethod('AddHit',36)
foreach ($inputSide in $false,$true) {
    $box=$attr.GetType().GetMethod('AddBox',36).Invoke($attr,@($inputSide))
    $p=[Drawing.PointF]::new(($box.X+16),($box.Y+10))
    Assert-Slg ($add.Invoke($attr,@($p)) -eq $inputSide) 'Wrong header action'
}
Test-Prompt $true $null 'width' 'Number'
Assert-Slg ($source.GetValue($block) -match 'width: Number') 'Missing type'
Test-Prompt $false $null 'twice' 'width * 2'
$attr.PerformLayout()
foreach ($p in $block.Params.Input[0],$block.Params.Output[1]) {
    Assert-Slg ($p.Attributes.GetType().Name -eq 'SocketLabel') 'Label cannot receive a double-click'
}
Test-Prompt $true 'width' 'span'
Test-Prompt $false 'twice' 'doubled'
Assert-Slg ($source.GetValue($block) -match 'doubled: span \* 2') 'Rename failed'
Test-Prompt $false 'doubled' $null
Test-Prompt $true 'span' $null
Assert-Slg ($block.Params.Input.Count -eq 1 -and $block.Params.Output.NickName -eq 'R') 'Remove failed'
Write-Output 'Socket header, labels, typed input, expression, rename, confirmed removal passed.'
