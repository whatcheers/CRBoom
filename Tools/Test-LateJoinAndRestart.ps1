# Live late-join, city prop, disconnect cleanup, and city restart verification.
[CmdletBinding()]
param([ValidateRange(1, 3600)][int]$TimeoutSeconds = 180)

$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Late-join probe logs in $logs"

function Start-ProbeInstance([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $arguments = "-batchmode -nographics -crLateJoinExercise $Mode -logFile `"$log`""
    $process = Start-Process -FilePath $exe -WorkingDirectory $build -WindowStyle Hidden -ArgumentList $arguments -PassThru
    $entry = [pscustomobject]@{ Name = $Name; Process = $process; Log = $log; Killed = $false }
    $instances.Add($entry)
    return $entry
}

function Read-Log([object]$Instance) {
    if (!(Test-Path -LiteralPath $Instance.Log)) { return '' }
    return (Get-Content -LiteralPath $Instance.Log -Raw -ErrorAction SilentlyContinue)
}

function Check-Fatal([object[]]$List) {
    foreach ($inst in $List) {
        if ($inst.Killed) { continue }
        if ($inst.Process.HasExited) {
            throw "$($inst.Name) exited with code $($inst.Process.ExitCode). See $($inst.Log)"
        }
        $content = Read-Log $inst
        if ($content -match '(?m)^\w+Exception:|CRNET (?:rejected|failed|Session full|.* mismatch)') {
            throw "Fatal error in $($inst.Name). See $($inst.Log)"
        }
    }
}

function Wait-Until([scriptblock]$Condition, [string]$Label, [object[]]$Watch) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        Check-Fatal $Watch
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 350
    }
    throw "Timed out waiting for $Label. See $logs"
}

if (Get-NetUDPEndpoint -LocalPort 7777 -ErrorAction SilentlyContinue) { throw 'Close the running CRBoom host first. This test would join it.' }
try {
    $hostInst = Start-ProbeInstance 'host' '-crHost -crLimit 4'
    Wait-Until { (Read-Log $hostInst) -match 'CRNET host ready' } 'host ready' @($hostInst)

    $c1 = Start-ProbeInstance 'client-1' '-crJoin 127.0.0.1'
    Wait-Until {
        (Read-Log $hostInst) -match 'CRNET latejoin stage=ready revision=([1-9]\d*)'
    } 'host latejoin stage=ready' @($hostInst, $c1)
    Wait-Until { (Read-Log $c1) -match 'CRNET latejoin car_charge=' } 'car charge' @($hostInst, $c1)
    if ((Read-Log $c1) -notmatch 'CRNET latejoin car_charge=ok') { throw "Charge thrown from a car missed. See $($c1.Log)" }
    Write-Host "Host staged damaged building, city prop, armed charge, and seated client-1."

    $hostStage = [regex]::Match((Read-Log $hostInst), 'CRNET latejoin stage=ready revision=(\d+) count=(\d+) cityBroken=(\d+) car=(\d+) charge=(\d+)')
    if (!$hostStage.Success -or [int]$hostStage.Groups[3].Value -lt 1 -or [int]$hostStage.Groups[4].Value -lt 1 -or [int]$hostStage.Groups[5].Value -lt 1) {
        throw "Unexpected host stage line: $($hostStage.Value). See $($hostInst.Log)"
    }

    $c2 = Start-ProbeInstance 'client-2' '-crJoin 127.0.0.1'
    Wait-Until {
        $l = Read-Log $c2
        ($l -match 'CRNET restored revision=[1-9]\d* count=[1-9]\d*') -and
        ($l -match 'CRNET world applied') -and
        ($l -match 'CRNET world verified revision=[1-9]\d*') -and
        ($l -match 'CRNET latejoin client saw_car=') -and
        ($l -match 'CRNET latejoin client saw_charge=')
    } 'client-2 late-join restore/verify/observe' @($hostInst, $c1, $c2)
    Write-Host "Late joiner client-2 restored world, verified checksum, and observed car + charge."

    # Disconnect client-1 and confirm host + client-2 clean up car seat and charge.
    $c1.Killed = $true
    Stop-Process -InputObject $c1.Process -Force
    $c1.Process.WaitForExit(5000) | Out-Null

    Wait-Until {
        $hl = Read-Log $hostInst
        $cl = Read-Log $c2
        ($hl -match 'CRNET peer left 1') -and
        ($hl -match 'CRNET latejoin cleanup=ok car=\d+ occupied=False charges=0') -and
        ($cl -match 'CRNET latejoin client saw_release=')
    } 'disconnect cleanup (car release + charge removal)' @($hostInst, $c2)
    Write-Host "Disconnect cleanup verified: car seat released and armed charge removed."

    Wait-Until {
        ((Read-Log $hostInst) -match 'CRNET restart ready epoch=1') -and
        ((Read-Log $c2) -match 'CRNET restart ready epoch=1')
    } 'city restart epoch=1' @($hostInst, $c2)

    Write-Host "PASS. Late-join, city prop, disconnect cleanup, and city restart all verified."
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
