# Run after a Release build. Uses a data-access double with three real components.
param([string]$Rhino = 'C:/Program Files/Rhino 8')
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SolverSmoke.ps1" -Rhino $Rhino
$folder = "$PSScriptRoot/../examples/workshop"
$rules = [IO.File]::ReadAllText("$folder/rails.lib.slg")
$measure = [IO.File]::ReadAllText("$folder/01-measure.slg")
$schedule = [IO.File]::ReadAllText("$folder/02-schedule.slg")
$rack = [IO.File]::ReadAllText("$folder/03-rack.slg")

function Assert-WorkshopRows($output, [string[]]$rows) {
    if (($output.Paths -join ',') -cne '{0},{1},{2}') { throw 'Workshop paths changed' }
    foreach ($i in 0..2) {
        $actual = ($output.Branches[$i] | ForEach-Object { $_.Value }) -join ','
        if ($actual -cne $rows[$i]) { throw "Branch {$i} gave '$actual', expected '$($rows[$i])'" }
    }
}

function New-WorkshopBlock($code, $inputs, $data) {
    # Connecting lib to the starter block first ensures no callback becomes a socket.
    $block = New-SolverBlock '1'
    Invoke-Solver $block $rules | Out-Null
    [void]$block.GetType().GetMethod('ApplySource',36).Invoke($block,@($code))
    if (($block.Params.Input.NickName -join ',') -cne $inputs) { throw 'Unexpected workshop inputs' }
    foreach ($port in $block.Params.Input) {
        if ($port.NickName -ne 'lib') {
            $port.AddSource(($data.Params.Output | Where-Object NickName -CEQ $port.NickName))
        }
    }
    return $block
}

# Standalone numerical schedule, using Core's default meter units.
$raw = [Slg.Script]::Compile($measure).RunOutputs()
$planned = [Slg.Script]::Compile($schedule, $rules).RunOutputs($raw)
if ([Math]::Abs($planned['total'] - 3.69) -gt 1e-9) { throw 'Meter schedule changed' }
$source = New-SolverBlock $measure
Invoke-Solver $source | Out-Null
$plan = New-WorkshopBlock $schedule 'widths,lib' $source
$layout = New-WorkshopBlock $rack 'widths,levels,lib' $source
foreach ($gap in 5,10) {
    $moduleText = $rules.Replace('_gap = 5mm', "_gap = ${gap}mm")
    $budget = Invoke-Solver $plan $moduleText
    $model = Invoke-Solver $layout $moduleText
    if ($gap -eq 5) {
        $tags = @('1000 mm,800 mm,300 mm','','1200 mm,390 mm')
        Assert-WorkshopRows $budget[1] @('3','0','2')
        Assert-WorkshopRows $budget[2] @('2100','0','1590')
        Assert-WorkshopRows $budget[3] @('1','','')
        $expected = 3690
    } else {
        $tags = @('990 mm,790 mm','','1190 mm,380 mm')
        Assert-WorkshopRows $budget[1] @('2','0','2')
        Assert-WorkshopRows $budget[2] @('1780','0','1570')
        Assert-WorkshopRows $budget[3] @('1,3','','')
        $expected = 3350
    }
    Assert-WorkshopRows $budget[0] $tags
    Assert-WorkshopRows $model[1] $tags
    if ($budget[4].Branches[0][0].Value -ne $expected) { throw 'Wrong cut total' }
    $lines = $model[0]
    if (($lines.Paths -join ',') -cne '{0},{1},{2}' -or $lines.Branches[1].Count -ne 0) {
        throw 'Lost empty rack'
    }
    $sum = 0
    foreach ($i in 0,2) {
        $y = 0
        foreach ($item in $lines.Branches[$i]) {
            $start = $item.Value.From
            if ([Math]::Abs($start.X - $gap) -gt 1e-9 -or $start.Y -ne $y -or $start.Z -ne $i * 1000) {
                throw 'Incorrect rack position'
            }
            $sum += $item.Value.Length
            $y += 120
        }
    }
    if ([Math]::Abs($sum - $expected) -gt 1e-9) { throw 'Modeled lengths disagree with schedule' }
}
Write-Output 'Workshop passed shared module edits, overloads, filtering, unit conversion, empty paths and geometry totals'
