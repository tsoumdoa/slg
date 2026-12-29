# Run in a fresh process after building Release. Compare the real GH render
# before and after editing, excluding only header content and the caret.
. "$PSScriptRoot/HostSmoke.ps1"
$block = New-SlgBlock
Set-SlgCode ([IO.File]::ReadAllText("$PSScriptRoot/../examples/face-picker.slg"))
$flags = [Reflection.BindingFlags]'NonPublic, Instance'
$block.GetType().GetField('codeHeight',$flags).SetValue($block,[single]260)
$block.GetType().GetField('codeWidth',$flags).SetValue($block,[single]340)
$attr = $block.Attributes
$attr.Pivot = [Drawing.PointF]::new(272.25,191.75)
$attr.ExpireLayout()
$attr.PerformLayout()
$body = $attr.GetType().GetProperty('CodeBounds',$flags).GetValue($attr)
$canvas = [Grasshopper.GUI.Canvas.GH_Canvas]::new()
$canvas.Size = [Drawing.Size]::new(2600,2200)
$render = $attr.GetType().GetMethod('Render',$flags)
function Get-PanelHash([single]$zoom) {
    $box = $attr.Bounds
    $bmp = [Drawing.Bitmap]::new([int]($box.Right*$zoom+8),[int]($box.Bottom*$zoom+8))
    $g = [Drawing.Graphics]::FromImage($bmp)
    $stream = [IO.MemoryStream]::new()
    try {
        $g.Clear([Drawing.Color]::Silver)
        $g.ScaleTransform($zoom,$zoom)
        $g.SmoothingMode = 'AntiAlias'
        $g.TextRenderingHint = 'AntiAliasGridFit'
        [void]$render.Invoke($attr,@($canvas,$g,[Grasshopper.GUI.Canvas.GH_CanvasChannel]::Objects))
        $g.SmoothingMode = 'None'
        $g.FillRectangle([Drawing.Brushes]::Black,[Drawing.RectangleF]::new(($box.Left+50),($box.Top-1/$zoom),($box.Width-75+2/$zoom),(23+2/$zoom)))
        $pad = 2 + 2/$zoom
        $g.FillRectangle([Drawing.Brushes]::Black,[Drawing.RectangleF]::new(($body.Left+30-$pad),($body.Top+6-$pad),(2*$pad),(15+2*$pad)))
        $g.Flush()
        $bits = $bmp.LockBits([Drawing.Rectangle]::new(0,0,$bmp.Width,$bmp.Height),[Drawing.Imaging.ImageLockMode]::ReadOnly,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $data = [byte[]]::new($bits.Stride * $bmp.Height)
            [Runtime.InteropServices.Marshal]::Copy($bits.Scan0,$data,0,$data.Length)
            $stream.Write($data,0,$data.Length)
        } finally { $bmp.UnlockBits($bits) }
        $stream.Position = 0
        (Get-FileHash -InputStream $stream).Hash
    } finally { $stream.Dispose(); $g.Dispose(); $bmp.Dispose() }
}
try {
    foreach ($selected in $false,$true) {
        $attr.Selected = $selected
        foreach ($zoom in 0.1,0.33,0.5,0.85,1,1.125,1.5,1.99,2,2.46,2.75,3.333,4,5) {
            $canvas.Viewport.set_Zoom($false,$zoom)
            $canvas.Viewport.ComputeProjection()
            [string]$before = Get-PanelHash $zoom
            $click = New-SlgMouse ($body.Left+30) ($body.Top+10)
            [void]$attr.RespondToMouseDoubleClick($canvas,$click)
            $editor = $canvas.Controls | Where-Object { $_.GetType().Name -eq 'BlockEditor' }
            $g = $canvas.CreateGraphics()
            try { Assert-Slg ($editor.Region.IsEmpty($g)) "Native editor obscured the canvas at $zoom" } finally { $g.Dispose() }
            Assert-Slg ((Get-PanelHash $zoom) -eq $before) "Pixels shifted on entry at $zoom selected=$selected"
            $editor.Finish.Invoke($false)
            Assert-Slg ((Get-PanelHash $zoom) -eq $before) "Pixels shifted on exit at $zoom selected=$selected"
        }
    }
    Write-Output 'Panel pixels matched at 14 zooms, selected and unselected, on entry and exit.'
} finally { $canvas.Dispose() }
