# Example: .\Tools\Test-Combat.ps1
[CmdletBinding()]
param([ValidateRange(1,3600)][int]$TimeoutSeconds = 200)
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Probe logs in $logs"

function Start-ProbeInstance([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $arguments = "-batchmode -nographics -crCombatExercise $Mode -logFile `"$log`""
    $process = Start-Process -FilePath $exe -WorkingDirectory $build -WindowStyle Hidden -ArgumentList $arguments -PassThru
    $instances.Add([pscustomobject]@{ Name = $Name; Process = $process; Log = $log })
}

function Wait-ProbeConnections([int]$Expected) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $connected = 0
        $passed = 0
        $peers = 0
        $ready = $false
        $verified = $false
        foreach ($instance in $instances) {
            if ($instance.Process.HasExited) {
                throw "$($instance.Name) exited with code $($instance.Process.ExitCode). See $($instance.Log)"
            }
            if (!(Test-Path -LiteralPath $instance.Log)) { continue }
            $content = Get-Content -LiteralPath $instance.Log -Raw
            if (!$content) { continue }
            if ($content -match 'CRNET (?:combat FAIL|peer left|Host disconnected|disconnected|rejected|failed|Session full|.* mismatch)|(?m)^\w+Exception:') {
                throw "Connection failed. See $($instance.Log)"
            }
            if ($content -match 'CRNET combat PASS') { $passed++ }
            if ($instance.Name -eq 'host') {
                $ready = $content -match 'CRNET host ready'
                $peers = [regex]::Matches($content, 'CRNET peer ready').Count
            } elseif ($content -match 'CRNET connected') {
                $connected++
                $verified = $content -match 'CRNET world verified revision=[1-9]'
            }
        }
        if ($ready -and $connected -eq $Expected -and $peers -eq $Expected -and (!$Expected -or ($passed -eq 2 -and $verified))) { return }
        Start-Sleep -Milliseconds 500
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out. Host ready $ready, connected clients $connected/$Expected, host peers $peers/$Expected. See $logs"
}

if (Get-NetUDPEndpoint -LocalPort 7777 -ErrorAction SilentlyContinue) { throw 'Close the running CRBoom host first. This test would join it.' }
try {
    Start-ProbeInstance 'host' '-crHost -crLimit 2'
    Wait-ProbeConnections 0
    Start-ProbeInstance 'client' '-crJoin 127.0.0.1'
    Wait-ProbeConnections 1
    Write-Host "PASS. Both peers observed a charge, rocket, two explosions, one shell, Summit impact and completed reload, and the client world checksum matches."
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
