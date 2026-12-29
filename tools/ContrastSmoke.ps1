# Measure the actual offscreen canvas palette including warning/error states.
. "$PSScriptRoot/HostSmoke.ps1"
function Get-SlgLuminance([Drawing.Color]$color) {
    $sum=0.0
    $weights=@(0.2126,0.7152,0.0722)
    $channels=@($color.R,$color.G,$color.B)
    for ($i=0;$i -lt 3;$i++) {
        $v=$channels[$i]/255.0
        if ($v -le 0.04045) { $v=$v/12.92 }
        else { $v=[Math]::Pow(($v+0.055)/1.055,2.4) }
        $sum+=$weights[$i]*$v
    }
    return $sum
}
$canvas=[Grasshopper.GUI.Canvas.GH_Canvas]::new()
try {
    $ink=$block.Attributes.GetType().GetNestedType('CanvasInk',32)
    $defaults=[Drawing.StringFormat]::GenericTypographic
    $originalAlignment=$defaults.Alignment
    $palette=$ink.GetMethod('For',40).Invoke($null,@($canvas))
    foreach($pair in @('Left','Near'),@('Center','Center'),@('Right','Far')){
        $alignment=$ink.GetField($pair[0],36).GetValue($palette).Alignment
        if ($alignment.ToString() -cne $pair[1]) {throw "Canvas $($pair[0]) has shared alignment $alignment"}
    }
    if ($defaults.Alignment -ne $originalAlignment) { throw 'Canvas changed the GDI+ generic alignment' }
    $defaults.Dispose()
    $foreground=@($ink.GetField('Syntax',36).GetValue($palette))
    foreach ($state in 'Normal','Locked','Error','Warning') {
        $foreground+=$ink.GetField($state,36).GetValue($palette).Accent
    }
    $minRatio=21
    foreach ($name in 'Paper','HeaderBar','ActiveBar','Selection') {
        $bg=$ink.GetField($name,36).GetValue($palette).Color
        foreach ($brush in $foreground) {
            $ratio=((Get-SlgLuminance $brush.Color)+0.05)/((Get-SlgLuminance $bg)+0.05)
            if ($ratio -lt 4.5) { throw "Insufficient contrast for $($brush.Color) on $name ($ratio)" }
            $minRatio=[Math]::Min([double]$minRatio,[double]$ratio)
        }
    }
    Write-Output "All 32 palette pairs passed. Minimum contrast $([Math]::Round($minRatio,2)) to 1."
} finally { $canvas.Dispose() }
