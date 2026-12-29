# Exercise the real inline controls on an offscreen Grasshopper canvas.
. "$PSScriptRoot/EditorSmoke.ps1"
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
$canvas.Size = [Drawing.Size]::new(720, 480)
try {
    foreach ($zoom in 0.5, 1.0, 2.0) {
        foreach ($last in $false, $true) {
            $block = New-SolverBlock '1'
            $editor = Invoke-EditorMethod $block 'CreateEditor'
            try {
                $editor.TopLevel = $false
                $editor.FormBorderStyle = 'None'
                $editor.MinimumSize = [Drawing.Size]::Empty
                $editor.AutoScaleMode = 'None'
                Invoke-EditorMethod $editor 'PrepareInline'
                $canvas.Controls.Add($editor)
                $code = $editor.Controls | Where-Object { $_ -is [Windows.Forms.RichTextBox] }
                $list = $editor.Controls | Where-Object { $_ -is [Windows.Forms.ListBox] }
                $code.Text = if ($last) { "a = 1`nb = 2`n" } else { '' }
                $code.Select($code.TextLength, 0)
                $rows = if ($last) { 3 } else { 1 }
                $h = [int](($rows * 15 + 12) * $zoom)
                $y = if ($last) { $canvas.Height - $h - 2 } else { 2 }
                $bounds = [Drawing.Rectangle]::new(610, $y, [int](143 * $zoom), $h)
                Invoke-EditorMethod $editor 'SetGrid' @($rows, 16, [single]6, 0)
                Invoke-EditorMethod $editor 'AnchorToCode' @($bounds, $zoom)
                $editor.Show()
                Invoke-EditorMethod $editor 'Suggest' @($true)
                if (!$list.Visible -or $list.Parent -ne $canvas) { throw "Menu still clipped at $zoom" }
                $legend = $canvas.Controls | Where-Object { $_.AccessibleName -eq 'SLG suggestion shortcuts' }
                if (!$legend.Visible -or $legend.Top -ne $list.Bottom -or !$canvas.ClientRectangle.Contains($legend.Bounds)) {
                    throw "Preview escaped the menu at $zoom"
                }
                if (!$canvas.ClientRectangle.Contains($list.Bounds)) { throw "Menu escaped canvas at $zoom" }
                if ($list.ClientSize.Height -lt 6 * $list.ItemHeight) { throw "Not all six rows fit at $zoom" }
                $top = $y + (6 + ($rows - 1) * 15) * $zoom
                if ($list.Top -lt $top + 15 * $zoom -and $list.Bottom -gt $top) { throw "Menu covers caret at $zoom" }
                if ($legend.Top -lt $top + 15 * $zoom -and $legend.Bottom -gt $top) { throw "Preview covers caret at $zoom" }
                if ($editor.Bounds -ne $bounds) { throw "Opening a menu moved the editor at $zoom" }
                $editor.Left -= 20
                if ($list.Visible) { throw 'Moving the panel left the menu behind' }
                Invoke-EditorMethod $editor 'Suggest' @($true)
                $index = $list.FindString('circle(radius')
                if ($index -lt 0) { throw 'Missing circle example' }
                $list.TopIndex = $index
                $rect = $list.GetItemRectangle($index)
                $click = [Windows.Forms.MouseEventArgs]::new('Left', 1, 5, ($rect.Top + 2), 0)
                $list.GetType().GetMethod('OnMouseClick', 36).Invoke($list, @($click))
                if (!$code.Text.EndsWith('circle(2m)') -or $list.Visible) { throw 'Detached menu click failed' }
                $code.Select($code.TextLength, 0)
                Invoke-EditorMethod $editor 'Suggest' @($true)
                if (!$list.Visible) { throw 'Cannot reopen the menu after accepting an example' }
                $canvas.Width -= 1
                if ($list.Visible) { throw 'Menu remained open on canvas resize' }
                $canvas.Width += 1
                Invoke-EditorMethod $editor 'Suggest' @($true)
                $code.Text = 'rec'
                $code.Select(3, 0)
                Invoke-EditorMethod $editor 'Suggest' @($false)
                $example = $editor.GetType().GetField('exampleInsertion',36).GetValue($editor)
                if (!$example -or !$legend.Visible -or !$legend.Text.StartsWith("Enter  $example")) {
                    throw "Missing automatic preview at $zoom"
                }
                [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
                if ($code.Text -cne $example -or $legend.Visible) { throw 'Automatic Enter did not insert the preview' }
                $code.Text = 'rec'
                $code.Select(3, 0)
                Invoke-EditorMethod $editor 'Suggest' @($false)
                $before = $legend.Bounds
                [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Down))
                if ($legend.Bounds -ne $before -or $editor.Size -ne $bounds.Size) { throw 'Suggestion navigation shifted the layout' }
                [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Up))
                [void](Invoke-EditorMethod $editor 'HandleCommand' @([Windows.Forms.Keys]::Enter))
                if ($code.Text -cne $example -or $legend.Visible) { throw 'Inserted text differs from preview' }
                $code.Text = 'items |> '
                $code.Select($code.TextLength, 0)
                Invoke-EditorMethod $editor 'Suggest' @($false)
                if (!$legend.Visible -or $list.SelectedIndex -ne -1 -or !$legend.Text.StartsWith('Enter  newline')) {
                    throw 'Stale preview for empty prefix'
                }
            } finally { $editor.Dispose() }
            if (!$legend.IsDisposed -or !$list.IsDisposed -or $canvas.Controls.Contains($list)) { throw 'Canvas retained suggestion popup' }
        }
    }
    Write-Output 'Inline popup stays on canvas, clears the caret, accepts clicks and disposes at three zooms.'
} finally { $canvas.Dispose() }
