[CmdletBinding()]
param([string]$EditorRoot = 'C:\Program Files\Unity\Hub\Editor')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ((Get-Content "$root/ProjectSettings/ProjectVersion.txt" -First 1) -split ': ')[1]
$runtime = "$EditorRoot/$version/Editor/Data/MonoBleedingEdge"
$mono = "$runtime/bin/mono.exe"
$world = "$root/Assets/Scripts/Networking/World"
$output = New-Item -ItemType Directory -Force -Path "$root/Library/WorldReplay"
$exe = Join-Path $output.FullName 'WorldReplayStress.exe'
$report = Join-Path $output.FullName 'results.csv'
& $mono "$runtime/lib/mono/4.5/csc.exe" /nologo /langversion:latest "/out:$exe" "$PSScriptRoot/WorldReplayStress.cs" "$world/WorldState.cs" "$world/WorldSnapshot.cs" "$world/InterestManager.cs"
if ($LASTEXITCODE -ne 0) { throw 'World replay compilation failed' }
& $mono $exe $report
if ($LASTEXITCODE -ne 0) { throw "World replay failed. See $report" }
