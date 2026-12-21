param([switch]$Build)
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot"
$folder = (New-Item -ItemType Directory -Force Build/HighWaterLogs).FullName
if ($Build) {
    if (Get-Process Unity -ErrorAction SilentlyContinue) { throw 'Unity editor is running' }
    $env:CRNET_OUT='Build/HighWater'
    $unity='C:/Program Files/Unity/Hub/Editor/6000.6.12f1/Editor/Unity.exe'
    $editor=Start-Process $unity -WindowStyle Hidden -PassThru -Wait -ArgumentList "-batchmode -quit -projectPath `"$pwd`" -executeMethod CedarRally.EditorTools.NetworkBuild.BuildProbe -logFile `"$folder/build.log`""
    if ($editor.ExitCode -or !(Select-String 'CRNET build result Succeeded' "$folder/build.log")) {
        Select-String 'error CS|Exception|failed' "$folder/build.log" | Select-Object -Last 8
        throw 'Build failed'
    }
}
$players = @{}
function Start-FloodProbe($role,$options) {
    $file="$folder/$role.log"
    Set-Content -Path $file -Value ''
    $players[$role]=Start-Process Build/HighWater/CRBoom.exe -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -crFloodExercise $options -logFile `"$file`""
}
function Wait-FloodProbe($role) {
    $proc=$players[$role]
    $ended=$proc.WaitForExit(90000)
    Select-String 'HIGH WATER|Exception:' "$folder/$role.log" | Select-Object -First 20 | ForEach-Object { "$role $($_.Line)" }
    if (!$ended -or $proc.ExitCode -or !(Select-String 'HIGH WATER reset PASS' "$folder/$role.log")) { throw "$role failed" }
}
try {
    Start-FloodProbe solo '-crHighWater'
    Wait-FloodProbe solo
    Start-FloodProbe server '-crHost -crHighWater'
    for ($i=0;$i -lt 180;$i++) {
        Start-Sleep -Milliseconds 500
        $ready = Select-String 'host ready on port (\d+)' "$folder/server.log"
        if ($ready -or $players.server.HasExited) {break}
    }
    if (!$ready) {throw 'Server did not start'}
    $port=$ready.Matches[0].Groups[1].Value
    Start-FloodProbe client "-crJoin 127.0.0.1:$port"
    Wait-FloodProbe server
    Wait-FloodProbe client
} finally {
    foreach ($proc in $players.Values) { if (!$proc.HasExited) { $proc.Kill() } }
}

