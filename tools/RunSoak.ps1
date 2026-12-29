# Run a time-bounded headless campaign. All writes stay in a unique artifact directory.
param([ValidateRange(1,1440)][int]$Minutes=240,[int]$Seed=871)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$session=[IO.Directory]::CreateDirectory("$root/artifacts/soak-$(Get-Date -Format yyyyMMdd-HHmmss)-$PID").FullName
$clock=[Diagnostics.Stopwatch]::StartNew()
$round=0
$failed=0
$set='WorkflowSoak','DraftSafetySmoke','PopupSmoke','InlineInputSmoke','InputSmoke','WorkflowSoak','CanvasPixelsSmoke','InlineDiagnosticSmoke','MenuSmoke','OutputRenameSmoke','WorkflowSoak','CompletionSmoke','TreeWireSmoke','DraftSizeSmoke','EditorSmoke','ScrubSmoke',
    'WorkflowSoak','IndentSmoke','SaveKeySmoke','PortSwapSmoke','WireDataSmoke','CallbackCompletionSmoke','ContrastSmoke',
    'SnippetSmoke','TemplateSmoke','ModuleHintSmoke','SnippetSmoke','BuiltinTemplateSmoke','CompletionPrioritySmoke'
function Invoke-Check([string]$name,[int]$number) {
    $info=[Diagnostics.ProcessStartInfo]::new("$PSHOME/pwsh.exe")
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.WorkingDirectory=$root
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    foreach($a in '-NoProfile','-NonInteractive','-STA','-File',"$PSScriptRoot/$name.ps1"){$info.ArgumentList.Add($a)}
    if($name -eq 'WorkflowSoak'){
        foreach($a in '-Seed',"$number",'-Cases','150','-ChangeZoom'){$info.ArgumentList.Add($a)}
    }
    $p=[Diagnostics.Process]::Start($info)
    try {
        $stdout=$p.StandardOutput.ReadToEndAsync()
        $stderr=$p.StandardError.ReadToEndAsync()
        $timeout=!$p.WaitForExit(180000)
        if($timeout -and !$p.HasExited){$p.Kill($true)}
        $p.WaitForExit()
        $ok=!$timeout -and $p.ExitCode -eq 0
        $text=$stdout.Result + $stderr.Result
        if($name -eq 'WorkflowSoak' -and !$text.Contains("PASS seed=$number cases=150")){$ok=$false}
        $log=if($ok -and $name -ne 'WorkflowSoak'){"latest-$name.log"}else{"$number-$name.log"}
        $text | Set-Content -LiteralPath "$session/$log"
        return [ordered]@{utc=[datetime]::UtcNow.ToString('o'); check=$name; seed=$number; pass=$ok; timeout=$timeout; seconds=[int]$clock.Elapsed.TotalSeconds; log=$log}
    } finally {$p.Dispose()}
}
Write-Output "Logs $session"
do {
    $test=$set[$round%$set.Count]
    $result=Invoke-Check $test ($Seed+$round)
    if(!$result.pass){$failed++}
    $result | ConvertTo-Json -Compress | Add-Content -LiteralPath "$session/results.jsonl"
    $round++
} while($clock.Elapsed.TotalMinutes -lt $Minutes)
"Completed $round checks in $($clock.Elapsed). Failed $failed." | Tee-Object "$session/complete.txt"
if($failed){exit 1}
