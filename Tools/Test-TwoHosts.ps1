# Two hosts run on one PC, both show in the browser, and a client joins the second by address and port.
# Safe to run while another game is hosted.
[CmdletBinding()]
param([ValidateRange(1, 3600)][int]$TimeoutSeconds = 120, [string]$Build)

$ErrorActionPreference = 'Stop'
if (!$Build) { $Build = Join-Path $PSScriptRoot "..\Build\NetworkProbe" }
$Build = (Resolve-Path -LiteralPath $Build).Path
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Two host logs in $logs"

function Start-Copy([string]$Name, [string]$Mode) {
    $log = Join-Path $logs "$Name.log"
    $process = Start-Process -FilePath $exe -WorkingDirectory $build -WindowStyle Hidden -PassThru `
        -ArgumentList "-batchmode -nographics $Mode -logFile `"$log`""
    $instances.Add([pscustomobject]@{ Name = $Name; Process = $process; Log = $log })
}

function Wait-Line([string]$Name, [string]$Pattern) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($i in $instances) {
            if ($i.Process.HasExited) { throw "$($i.Name) exited with code $($i.Process.ExitCode). See $($i.Log)" }
            if (!(Test-Path -LiteralPath $i.Log)) { continue }
            $text = Get-Content -LiteralPath $i.Log -Raw
            if ($text -match '(?m)^\w*Exception:') { throw "Exception in $($i.Log)" }
            if ($i.Name -eq $Name -and $text -match $Pattern) { Write-Host "ok  $Name : $($Matches[0])"; return }
        }
        Start-Sleep -Milliseconds 500
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out waiting for '$Pattern' from $Name. See $logs"
}

try {
    $ports = foreach ($n in 'one', 'two') {
        Start-Copy $n "-crHost -crName `"Host $n`""
        Wait-Line $n 'CRNET host ready on port \d+'
        Wait-Line $n 'CRNET listed on LAN'
        [regex]::Match((Get-Content -LiteralPath (Join-Path $logs "$n.log") -Raw), 'ready on port (\d+)').Groups[1].Value
    }
    if ($ports[0] -eq $ports[1]) { throw 'Both hosts claim the same port.' }
    Start-Copy 'browser' '-crBrowse'
    Wait-Line 'browser' 'CRNET found server "Host one" \d/8 compatible'
    Wait-Line 'browser' 'CRNET found server "Host two" \d/8 compatible'
    Start-Copy 'joiner' "-crJoin 127.0.0.1:$($ports[1])"
    Wait-Line 'joiner' 'CRNET connected'
    Wait-Line 'two' 'CRNET peer ready'
    Wait-Line 'joiner' 'CRNET world verified'
    Write-Host "PASS. Hosts on ports $($ports -join ' and '), both listed, second one joined."
} finally {
    foreach ($i in $instances) {
        if (!$i.Process.HasExited) { Stop-Process -InputObject $i.Process -Force -ErrorAction Continue; [void]$i.Process.WaitForExit(5000) }
    }
}
