# Live 8-player (host + 7 clients) movement, world destruction, checksum, and frame metrics stress test.
[CmdletBinding()]
param([ValidateRange(1, 3600)][int]$TimeoutSeconds = 240)

$ErrorActionPreference = 'Stop'
$Clients = 7
$Limit = 8
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "8-player stress logs in $logs"

function Start-ProbeInstance([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $arguments = "-batchmode -nographics -crExercise -crStressExercise $Mode -logFile `"$log`""
    $process = Start-Process -FilePath $exe -WorkingDirectory $build -WindowStyle Hidden -ArgumentList $arguments -PassThru
    $entry = [pscustomobject]@{ Name = $Name; Process = $process; Log = $log }
    $instances.Add($entry)
    return $entry
}

function Read-Log([object]$Instance) {
    if (!(Test-Path -LiteralPath $Instance.Log)) { return '' }
    return (Get-Content -LiteralPath $Instance.Log -Raw -ErrorAction SilentlyContinue)
}

if (Get-NetUDPEndpoint -LocalPort 7777 -ErrorAction SilentlyContinue) { throw 'Close the running CRBoom host first. This test would join it.' }
try {
    $hostInst = Start-ProbeInstance 'host' "-crHost -crLimit $Limit"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        if ($hostInst.Process.HasExited) { throw "host exited with code $($hostInst.Process.ExitCode). See $($hostInst.Log)" }
        if ((Read-Log $hostInst) -match 'CRNET host ready') { break }
        Start-Sleep -Milliseconds 500
    }
    if ((Read-Log $hostInst) -notmatch 'CRNET host ready') { throw "Host did not become ready. See $($hostInst.Log)" }

    for ($i = 1; $i -le $Clients; $i++) {
        Start-ProbeInstance "client-$i" '-crJoin 127.0.0.1'
    }

    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $connected = 0
        $applied = 0
        $verified = 0
        $stats = 0
        $hostPeers = 0
        $hostMoved = 0
        foreach ($inst in $instances) {
            if ($inst.Process.HasExited) { throw "$($inst.Name) exited with code $($inst.Process.ExitCode). See $($inst.Log)" }
            $content = Read-Log $inst
            if (!$content) { continue }
            if ($content -match 'CRNET (?:peer left|Host disconnected|disconnected|rejected|failed|Session full|.* mismatch)|(?m)^\w+Exception:') {
                throw "Failure in $($inst.Name). See $($inst.Log)"
            }
            if ($inst.Name -eq 'host') {
                $hostPeers = [regex]::Matches($content, 'CRNET peer ready').Count
                $hostMoved = [regex]::Matches($content, 'CRNET server player=[1-9]\d* displacement=').Count
                if ($content -match 'CRNET stats role=host') { $stats++ }
            } else {
                if ($content -match 'CRNET connected') { $connected++ }
                if ($content -match 'CRNET world applied') { $applied++ }
                if ($content -match 'CRNET world verified revision=[1-9]\d*') { $verified++ }
            }
        }
        if ($hostPeers -eq $Clients -and $connected -eq $Clients -and $hostMoved -eq $Clients -and $applied -eq $Clients -and $verified -eq $Clients -and $stats -ge 1) {
            Write-Host "PASS. Host + $Clients clients moved, applied world destruction, verified checksums, and reported metrics."
            $hostStats = [regex]::Matches((Read-Log $hostInst), 'CRNET stats .*')
            if ($hostStats.Count -gt 0) { Write-Host $hostStats[$hostStats.Count - 1].Value }
            return
        }
        Start-Sleep -Milliseconds 750
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)

    throw "Timed out. hostPeers=$hostPeers/$Clients connected=$connected/$Clients hostMoved=$hostMoved/$Clients applied=$applied/$Clients verified=$verified/$Clients stats=$stats. See $logs"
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
