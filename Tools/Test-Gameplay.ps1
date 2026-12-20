# Start a local host, a scripted driver and an observer against the probe build.
[CmdletBinding()]
param([ValidateRange(1, 3600)][int]$TimeoutSeconds = 120)

$ErrorActionPreference = 'Stop'
$Clients = 2
$Limit = 3
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Probe logs in $logs"

function Start-ProbeInstance([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $arguments = "-batchmode -nographics -crExercise -crDriveExercise $Mode -logFile `"$log`""
    $process = Start-Process -FilePath $exe -WorkingDirectory $build -WindowStyle Hidden -ArgumentList $arguments -PassThru
    $instances.Add([pscustomobject]@{ Name = $Name; Process = $process; Log = $log })
}

function Wait-ProbeConnections([int]$Expected) {
    do {
        $connected = 0
        $peers = 0
        $ready = $false
        $server = $false
        $driver = $false
        $observer = $false
        $world = 0
        $movement = 0
        foreach ($instance in $instances) {
            if ($instance.Process.HasExited) {
                throw "$($instance.Name) exited with code $($instance.Process.ExitCode). See $($instance.Log)"
            }
            if (!(Test-Path -LiteralPath $instance.Log)) { continue }
            $content = Get-Content -LiteralPath $instance.Log -Raw
            if (!$content) { continue }
            if ($content -match 'CRNET (?:peer left|Host disconnected|disconnected|rejected|failed|Session full|.* mismatch)|(?m)^\w+Exception:') {
                throw "Connection failed. See $($instance.Log)"
            }
            if ($instance.Name -eq 'host') {
                $server = $content -match 'CRNET server player=[1-9]\d* displacement=' -and
                    $content -match 'CRNET car moved server .*commands=[1-9]' -and
                    $content -match 'CRNET car exit server'
                $ready = $content -match 'CRNET host ready'
                $peers = [regex]::Matches($content, 'CRNET peer ready').Count
            } elseif ($content -match 'CRNET connected') {
                $connected++
                if ($content -match 'CRNET observer player=\d+ displacement=') { $movement++ }
                if ($content -match 'CRNET world applied') { $world++ }
                if ($content -match 'CRNET car moved driver' -and $content -match 'CRNET car exit driver') { $driver = $true }
                if ($content -match 'CRNET car moved observer' -and $content -match 'CRNET car exit observer') { $observer = $true }
            }
        }
        if ($ready -and $connected -eq $Expected -and $peers -eq $Expected) {
            if (!$Expected -or ($server -and $driver -and $observer -and $world -eq 2 -and $movement -eq 2)) { return }
        }
        Start-Sleep -Milliseconds 500
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out. Host ready $ready, connected clients $connected/$Expected, host peers $peers/$Expected. Movement $movement, world $world, server $server, driver $driver, observer $observer. See $logs"
}

$timer = [Diagnostics.Stopwatch]::StartNew()
if (Get-NetUDPEndpoint -LocalPort 7777 -ErrorAction SilentlyContinue) { throw 'Close the running CRBoom host first. This test would join it.' }
try {
    Start-ProbeInstance 'host' "-crHost -crLimit $Limit"
    Wait-ProbeConnections 0
    for ($i = 1; $i -le $Clients; $i++) {
        Start-ProbeInstance "client-$i" '-crJoin 127.0.0.1'
    }
    Wait-ProbeConnections $Clients
    Write-Host "PASS. Host and clients confirmed movement, world application, driving and exit."
} finally {
    for ($i = $instances.Count - 1; $i -ge 0; $i--) {
        $process = $instances[$i].Process
        if (!$process.HasExited) {
            Stop-Process -InputObject $process -Force -ErrorAction Continue
            if (!$process.WaitForExit(5000)) { Write-Warning "Process $($process.Id) did not exit." }
        }
        $process.Dispose()
    }
}
