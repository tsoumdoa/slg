# Local packaging only. Use a fresh staging directory to exclude stale binaries.
param([string]$Rhino='C:/Program Files/Rhino 8')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$bin="$root/Grasshopper/bin/Release/net8.0"
$artifact="$root/artifacts"
$version=([xml](Get-Content "$root/Grasshopper/Slg.Grasshopper.csproj" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+-beta\.\d+$'){throw 'Expected a beta build'}
$stage=[IO.Directory]::CreateDirectory("$artifact/package-$([guid]::NewGuid().ToString('N'))").FullName
$plugin=New-Item -ItemType Directory "$stage/plugin"
Copy-Item "$bin/Slg.Core.dll","$bin/Slg.Grasshopper.gha","$root/LICENSE" $plugin
foreach ($file in 'Slg.Core.dll','Slg.Grasshopper.gha') {
    if (![Diagnostics.FileVersionInfo]::GetVersionInfo("$plugin/$file").ProductVersion.StartsWith($version)) {
        throw "Rebuild $file with the version in the project before packaging"
    }
}
@"
name: slg
version: $version
authors:
  - SLG contributors
description: >
  Functional scripting panels for Grasshopper 1. Requires Rhino 8.21 or later
  on Windows with .NET 8. Includes geometry pipelines, path-aware data trees,
  type hints and an inline editor with editable code examples.
url: https://github.com/tsoumdoa/slg
keywords:
  - grasshopper
  - scripting
  - functional
"@ | Set-Content "$plugin/manifest.yml" -Encoding utf8NoBOM
Push-Location $plugin
try {
    & "$Rhino/System/Yak.exe" build --platform win
    if($LASTEXITCODE){throw 'Yak build failed'}
} finally { Pop-Location }
$yak=Get-Item "$plugin/*.yak"
$unpacked="$stage/verify/Grasshopper/bin/Release/net8.0"
[IO.Compression.ZipFile]::ExtractToDirectory($yak.FullName,$unpacked)
# Yak normalizes the manifest and injects the Grasshopper GUID.
$manifest=Get-Content "$unpacked/manifest.yml"
if ($manifest -cnotcontains 'name: slg' -or $manifest -cnotcontains "version: $version" -or
    $manifest -cnotcontains 'platform: win' -or $manifest -cnotcontains '- guid:a7e308ca-c1c0-4ea7-8256-84eb3c893ba3') {
    throw 'Unexpected Yak metadata'
}
foreach($name in 'Slg.Core.dll','Slg.Grasshopper.gha','LICENSE'){
    if((Get-FileHash "$unpacked/$name").Hash -ne (Get-FileHash "$plugin/$name").Hash){throw "Yak mismatch $name"}
}
Copy-Item "$root/tools","$root/examples","$root/docs" "$stage/verify" -Recurse
New-Item -ItemType Directory "$stage/verify/Tests" | Out-Null
Copy-Item "$root/Tests/Fixtures" "$stage/verify/Tests" -Recurse
foreach ($check in 'SnippetSmoke','WireDataSmoke','SocketHoverSmoke','SocketUiSmoke','NativeSmoke') {
    $options = @()
    if ($check -eq 'NativeSmoke') { $options = @('-Definitions', "$root/artifacts/Examples") }
    pwsh -NoProfile -File "$stage/verify/tools/$check.ps1" @options *> "$stage/$check.log"
    if($LASTEXITCODE){Get-Content "$stage/$check.log" -Tail 12;throw "Unpacked plugin failed $check"}
}
$dir=New-Item -ItemType Directory "$stage/SLG"
Copy-Item "$plugin/Slg.Core.dll","$plugin/Slg.Grasshopper.gha","$root/README.md","$root/LICENSE","$artifact/Coverage.json" $dir
Copy-Item "$root/examples","$root/docs" $dir -Recurse
Copy-Item "$artifact/Examples/*.gh" "$dir/examples"
dotnet publish "$root/Cli" -c Release --no-self-contained -p:UseAppHost=false -p:DebugType=None -o "$dir/cli"
if($LASTEXITCODE){throw 'CLI publish failed'}
pwsh -NoProfile -File "$root/tools/CliSmoke.ps1" -Cli "$dir/cli/Slg.Cli.dll"
if($LASTEXITCODE){throw 'Packaged CLI failed'}
$zip="$artifact/SLG-$version-win.zip"
Compress-Archive -Path "$dir/*" -DestinationPath $zip -Force
Copy-Item $yak.FullName $artifact -Force
Get-FileHash $zip,"$artifact/$($yak.Name)" | Format-List Path,Hash
