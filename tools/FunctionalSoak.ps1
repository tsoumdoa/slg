# Deterministic property checks against independent arithmetic and list operations.
# Runs in one process to reveal cache growth, stale closures and budget leakage.
param([int]$Seed=113,[ValidateRange(1,10000000)][int]$Cases=500,[int]$Minutes=0)
$ErrorActionPreference='Stop'
$bin="$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
[void][Reflection.Assembly]::LoadFrom("$bin/Slg.Core.dll")
$clock=[Diagnostics.Stopwatch]::StartNew()
$process=[Diagnostics.Process]::GetCurrentProcess()
$random=[Random]::new($Seed)
function Assert-Sequence([string]$name,[object[]]$actual,[object[]]$expected){
    if(![Linq.Enumerable]::SequenceEqual([double[]]$actual,[double[]]$expected)){
        throw "$name got [$actual] expected [$expected]"
    }
}
$case=0
try {
    do {
        $count=$random.Next(0,80)
        $delta=$random.Next(-8,9)
        $start=$random.Next(-100,101)
        $den=$random.Next(2,10)
        $k=$random.Next(-4,6)
        $nums=[Collections.Generic.List[double]]::new()
        $states=[Collections.Generic.List[double]]::new()
        $stretched=[Collections.Generic.List[double]]::new()
        $sizes=[ordered]@{}
        $states.Add($start)
        $total=$start
        for($i=0;$i -lt $count;$i++){
            $value=$random.Next(-100,101)
            $nums.Add($value)
            $item=($value+$delta)*$k
            $total+=$item
            $states.Add($total)
            $stretched.Add($item)
            $stretched.Add(-$item)
            $group=[string]([math]::Abs($item) % $den)
            $sizes[$group]=1+[int]$sizes[$group]
        }
        $src=@"
xs = [$($nums -join ', ')]
scale = factor -> v -> {
  shifted = v + ($delta)
  shifted * factor
}
ys = xs |> map(scale($k))
step = (a, b) -> a + b
levels = ys |> scan($start, step)
steps = levels |> pairwise((a,b) -> b - a)
out {
  levels: levels,
  lastLevel: fold(ys, $start, step),
  expanded: ys |> flat_map(v -> [v, -v]),
  groups: ys |> group_by(v -> abs(v) % $den) |> map(len),
  differences: zip(ys, steps) |> map(row -> first(row) - last(row)),
  rows: concat(zip(ys, steps), zip(ys, steps)) |> distinct() |> len()
}
"@
        $formatted=[Slg.Editing]::Format($src)
        if([Slg.Editing]::Format($formatted) -cne $formatted){throw 'Non-idempotent formatting'}
        foreach($program in @($src,$formatted)){
            $script=[Slg.Script]::Compile($program)
            $script.CheckNames()
            if ($script.InputNames().Count) {throw 'Unexpected free input'}
            $result=$script.RunOutputs()
            if ($result['lastLevel'] -ne $total) {throw 'Wrong fold result'}
            Assert-Sequence 'scan' $result['levels'] $states.ToArray()
            Assert-Sequence 'flat_map' $result['expanded'] $stretched.ToArray()
            Assert-Sequence 'group_by' $result['groups'] @($sizes.Values)
            Assert-Sequence 'pairwise' $result['differences'] ([double[]]::new($count))
            $distinct=if($k -eq 0){[Math]::Min(1,$count)}else{[Linq.Enumerable]::Count([Linq.Enumerable]::Distinct($nums))}
            if($result['rows'] -ne $distinct){throw "Distinct returned $($result['rows']) instead of $distinct"}
        }
        $case++
        if($case%5000 -eq 0){
            $process.Refresh()
            Write-Output "cases=$case seed=$Seed seconds=$([int]$clock.Elapsed.TotalSeconds) handles=$($process.HandleCount) managed=$([GC]::GetTotalMemory($true))"
        }
    } while ($(if($Minutes -gt 0){$clock.Elapsed.TotalMinutes -lt $Minutes}else{$case -lt $Cases}))
    Write-Output "PASS seed=$Seed cases=$case seconds=$([int]$clock.Elapsed.TotalSeconds)"
} catch { throw "Seed $Seed case $case. $($_.Exception.Message)`n$src" }
finally { $process.Dispose() }
