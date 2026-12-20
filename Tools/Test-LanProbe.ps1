# Example: .\Tools\Test-LanProbe.ps1 -Clients 7 -TimeoutSeconds 240
[CmdletBinding()]
param(
    [ValidateRange(1, 7)][int]$Clients = 1,
    [ValidateRange(2, 8)][int]$Limit = 8,
    [ValidateRange(1, 3600)][int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
if ($Clients -ge $Limit) { throw 'The player limit must include the host.' }
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Probe logs in $logs"

function Start-ProbeInstance([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $arguments = "-batchmode -nographics $Mode -logFile `"$log`""
    $process = Start-Process -FilePath $exe -WorkingDirectory $build -WindowStyle Hidden -ArgumentList $arguments -PassThru
    $instances.Add([pscustomobject]@{ Name = $Name; Process = $process; Log = $log })
}

function Wait-ProbeConnections([int]$Expected) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $connected = 0
        $peers = 0
        $ready = $false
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
                $ready = $content -match 'CRNET host ready'
                $peers = [regex]::Matches($content, 'CRNET peer ready').Count
            } elseif ($content -match 'CRNET connected') {
                $connected++
            }
        }
        if ($ready -and $connected -eq $Expected -and $peers -eq $Expected) { return }
        Start-Sleep -Milliseconds 500
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out. Host ready $ready, connected clients $connected/$Expected, host peers $peers/$Expected. See $logs"
}

if (Get-NetUDPEndpoint -LocalPort 7777 -ErrorAction SilentlyContinue) { throw 'Close the running CRBoom host first. This test would join it.' }
try {
    Start-ProbeInstance 'host' "-crHost -crLimit $Limit"
    Wait-ProbeConnections 0
    for ($i = 1; $i -le $Clients; $i++) {
        Start-ProbeInstance "client-$i" '-crJoin 127.0.0.1'
    }
    Wait-ProbeConnections $Clients
    Write-Host "PASS. Host and $Clients loopback client(s) confirmed connection."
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
