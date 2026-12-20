# Joins a city after a Summit strike, to prove large snapshots and bursts arrive intact.
[CmdletBinding()]
param([ValidateRange(1, 3600)][int]$TimeoutSeconds = 180)

$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Large world probe logs in $logs"

function Start-ProbeInstance([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $arguments = "-batchmode -nographics -crHeavyExercise $Mode -logFile `"$log`""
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
    Wait-Until { (Read-Log $hostInst) -match 'CRNET heavy stage=ready' } 'Summit strike' @($hostInst, $c1)
    $stage = [regex]::Match((Read-Log $hostInst), 'CRNET heavy stage=ready revision=(\d+) count=(\d+)')
    $revision = [int]$stage.Groups[1].Value

    function Test-Verified([object]$Instance) {
        foreach ($m in [regex]::Matches((Read-Log $Instance), 'CRNET world verified revision=(\d+)')) {
            if ([int]$m.Groups[1].Value -ge $revision) { return $true }
        }
        return $false
    }
    Wait-Until { Test-Verified $c1 } 'client-1 to keep up with the strike' @($hostInst, $c1)

    $c2 = Start-ProbeInstance 'client-2' '-crJoin 127.0.0.1'
    Wait-Until { Test-Verified $c2 } 'client-2 to restore the destroyed city' @($hostInst, $c1, $c2)

    $log = Read-Log $hostInst
    $bytes = [int][regex]::Match($log, 'CRNET snapshot peer=2 revision=\d+ bytes=(\d+)').Groups[1].Value
    if ($bytes -le 65536) { throw "Snapshot was only $bytes bytes, so this proved nothing. See $logs" }
    if ($log -match 'CRNET repair peer=') { throw "A client had to ask for repairs. See $($hostInst.Log)" }
    Write-Host "PASS. $($stage.Groups[2].Value) world records; late joiner restored a $bytes byte snapshot; no repairs; checksums match."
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
