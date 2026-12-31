# Builds the digging test into Build/CRBoomDirt. The normal game build is not touched. Hidden, no windows.
$ErrorActionPreference='Stop'; $u=(Resolve-Path "$PSScriptRoot\..").Path
if(Get-Process Unity,CRBoom -ErrorAction SilentlyContinue){throw 'Unity or CRBoom is running. Close it first.'}
$log="$u\Logs\dirt-build.log"; New-Item -ItemType Directory -Force "$u\Logs" | Out-Null
$p=Start-Process "$env:ProgramFiles\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe" -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -nographics -projectPath `"$u`" -executeMethod AlliantTower.EditorTools.GameBuilder.BuildDirt -logFile `"$log`""
$null=$p.Handle; $p.WaitForExit()
Select-String $log -Pattern 'error CS|Shader error|Game build|BuildFailed|Exception:' | Select-Object -Last 14 | ForEach-Object Line
"exit $($p.ExitCode)"

exit $p.ExitCode
