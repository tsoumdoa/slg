# Exercise a real GH panel with offscreen inline controls.
. "$PSScriptRoot/HostSmoke.ps1"
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    $block = New-SlgBlock
    Set-SlgCode '42'
    $attr = $block.Attributes
    $attr.Pivot = [Drawing.PointF]::new(240,180)
    $attr.PerformLayout()
    $before = $attr.Bounds
    $pivot = $attr.Pivot
    $source = "width = 1000`ndepth = 1250`nheight = 600`nrec(width, depth) |> move(:Z * height)"
    foreach ($commit in $false,$true) {
        $body = $attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
        [void]$attr.RespondToMouseDoubleClick($canvas,(New-SlgMouse ($body.Left+30) ($body.Top+10)))
        $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
        Assert-Slg ($attr.Bounds -eq $before) 'Opening the editor changed bounds'
        $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
        $code.Text = ('x' * 180 + "`n") * 25
        $grown = $attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
        Assert-Slg ($grown.Width -le 676 -and $grown.Height -eq 192) 'Draft exceeded its 96-column or 12-row limit'
        $code.Text = '42'
        Assert-Slg ($attr.Bounds -eq $before) 'Returning to the clean draft left extra space'
        $code.Text = $source
        Assert-Slg ($attr.Bounds.Width -gt $before.Width -and $attr.Bounds.Height -gt $before.Height) 'Draft did not grow'
        Assert-Slg ($attr.Pivot -eq $pivot -and $attr.Bounds.Location -eq $before.Location) 'Draft moved the panel'
        $editor.Finish.Invoke($commit)
        $attr.PerformLayout()
        if (!$commit) {
            Assert-Slg ($attr.Bounds -eq $before -and $attr.Pivot -eq $pivot) 'Cancel changed geometry'
        } else {
            Assert-Slg ($attr.Bounds.Location -eq $before.Location -and $attr.Bounds.Height -gt $before.Height) 'Run moved the panel'
        }
    }

    $block = New-SlgBlock
    Set-SlgCode 'out { a: 1, b: 2, c: 3, d: 4, e: 5 }'
    $attr = $block.Attributes
    $attr.PerformLayout()
    [void]$attr.RespondToMouseDown($canvas,(New-SlgMouse ($attr.Bounds.Right-10) ($attr.Bounds.Top+10)))
    $attr.PerformLayout()
    $folded = $attr.Bounds
    $body = $attr.GetType().GetProperty('CodeBounds',36).GetValue($attr)
    [void]$attr.RespondToMouseDoubleClick($canvas,(New-SlgMouse ($body.Left+30) ($body.Top+$body.Height/2)))
    $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
    $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
    $code.Text = $source
    Assert-Slg ($attr.Bounds -eq $folded) 'Folded panel grew during edit'
    Assert-Slg ($attr.GetType().GetProperty('VisibleRows',36).GetValue($attr) -eq 1) 'Folded panel scrolls past hidden rows'
    $editor.Finish.Invoke($false)
    Write-Output 'Draft growth, Run anchor, Cancel restore and folded editing passed'
} finally { $canvas.Dispose() }
