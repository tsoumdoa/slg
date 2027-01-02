# Run with PowerShell 7 after a Release build. No Rhino installation required.
param([string]$Cli = "$PSScriptRoot/../Cli/bin/Release/net8.0/Slg.Cli.dll")
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
# The CLI speaks UTF-8. Older console code pages would change characters on the way.
$OutputEncoding = [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$Cli = (Resolve-Path -LiteralPath $Cli).Path
$project = [xml](Get-Content -Raw "$PSScriptRoot/../Core/Slg.Core.csproj")
$version = dotnet $Cli --version
if ($LASTEXITCODE -or $version -cne $project.Project.PropertyGroup.Version) { throw "Unexpected Core version '$version'" }
$folder = [IO.Directory]::CreateTempSubdirectory('slg-cli-')
try {
    $source = Join-Path $folder 'block.slg'
    $lib = Join-Path $folder 'shared.slg'
    $errors = Join-Path $folder 'errors.txt'
    Set-Content $lib 'scale = (x: Number, n = 3) -> x * n'
    Set-Content $source 'out { labels: names, values: nums |> map(scale), chosen: if(true, 42, absent) }'
    $ports = dotnet $Cli check $source --lib $lib | ConvertFrom-Json
    if ($LASTEXITCODE -or ($ports.inputs -join ',') -cne 'names,nums,absent' -or
        ($ports.outputs -join ',') -cne 'labels,values,chosen' -or ($ports.exports -join ',') -cne 'scale') { throw 'CLI port check' }
    $data = '{"nums":{"$tree":{"2;7":[1,2],"8":[]}},"names":["001","abc",false]}'
    $result = $data | dotnet $Cli run $source --inputs - --lib $lib | ConvertFrom-Json
    if ($LASTEXITCODE -or ($result.values.'$tree'.'2;7' -join ',') -ne '3,6' -or
        $result.values.'$tree'.'8'.Count -ne 0 -or $result.labels[0] -cne '001' -or $result.chosen -ne 42) {
        throw 'CLI JSON, tree or optional input check'
    }
    $formatted = 'range(4)|>map(x->x*x)' | dotnet $Cli format
    if ($LASTEXITCODE -or $formatted[1] -cne '  |> map(x -> x * x)') { throw 'CLI indent' }
    $formatted | dotnet $Cli format --check
    if ($LASTEXITCODE) { throw 'CLI format idempotency' }
    $result = $formatted | dotnet $Cli run | ConvertFrom-Json
    if ($LASTEXITCODE -or ($result.R -join ',') -ne '0,1,4,9') { throw 'CLI stdin run' }
    $comment = "1  // estimate$([char]0x2028)+ 10"
    $formatted = $comment | dotnet $Cli format
    if ($LASTEXITCODE -or $formatted -cne $comment) { throw 'CLI changed a Unicode separator in a comment' }
    $comment | dotnet $Cli format --check
    if ($LASTEXITCODE) { throw 'CLI check disagrees on Unicode comment formatting' }
    $result = $formatted | dotnet $Cli run | ConvertFrom-Json
    if ($LASTEXITCODE -or $result.R -ne 1) { throw 'CLI executed comment text after formatting' }
    foreach ($case in @(
        @{ command = 'check'; text = 'f = if; f(true, 1, 2)'; error = 'Use a lambda' }
        @{ command = 'run'; text = 'map([true], if)'; error = 'Use a lambda' }
        @{ command = 'format'; options = @('--check'); text = '1+2'; error = 'Formatting differs' }
        @{ command = 'check'; text = '1 +'; error = 'Line \d+, column' }
        @{ command = 'run'; text = 'out { good: 1, bad: n -> n }'; error = 'function' }
        # Run recursion in a child process. A stack overflow kills the entire host.
        @{ command = 'run'; text = 'f = (g, n) -> match_parent([n], [n], (a, b) -> g(g, a)); f(f, 0)'
            error = '^(?!.*Target .*Target ).*Line 1, column \d+.*Expression nesting limit exceeded' }
        @{ command = 'run'; text = 'missing + 1'; error = 'Missing input' }
        @{ command = 'run'; options = @($source,'--lib',$lib,'--inputs','-'); text = '{"nums":null}'; error = 'finite' }
        @{ command = 'run'; options = @($source,'--lib',$lib,'--inputs','-'); text = '{"names":[],"names":[]}'; error = 'Duplicate input' }
    )) {
        $options = $case.options
        $stdout = $case.text | dotnet $Cli $case.command @options 2> $errors
        if ($LASTEXITCODE -ne 1 -or $stdout -or (Get-Content -Raw $errors) -notmatch $case.error) {
            throw "CLI diagnostic for $($case.text) failed"
        }
    }
    # Keep shipped tutorials in sync with the CLI grammar and formatter.
    $examples = Get-ChildItem "$PSScriptRoot/../examples" -Filter '*.slg' -Recurse |
        Where-Object Name -NotLike '*.lib.slg'
    foreach ($sample in $examples) {
        $options = @()
        if ($sample.Directory.Name -eq 'workshop') {
            $options = @('--lib', "$($sample.Directory.FullName)/rails.lib.slg")
        }
        dotnet $Cli check $sample.FullName @options | Out-Null
        if ($LASTEXITCODE) { throw "CLI check failed for $($sample.Name)" }
        dotnet $Cli format $sample.FullName --check
        if ($LASTEXITCODE) { throw "Formatting differs in $($sample.Name)" }
    }
    Write-Output "$($examples.Count) examples passed CLI check and format --check"
    Write-Output 'CLI passed syntax, formatting, runtime, module, tree JSON and diagnostic checks'
} finally {
    $folder.Delete($true)
}
