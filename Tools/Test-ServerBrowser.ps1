# A host is found and joined through the server browser, then a third copy sees it as full and stays out.
[CmdletBinding()]
param([ValidateRange(1, 3600)][int]$TimeoutSeconds = 120)

$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot ('..\Build\' + $(if ($env:CRNET_BUILD) { $env:CRNET_BUILD } else { 'NetworkProbe' }))
$exe = (Resolve-Path -LiteralPath (Join-Path $build 'CRBoom.exe')).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $build ("Logs-" + [guid]::NewGuid().ToString('N')))).FullName
$instances = [System.Collections.Generic.List[object]]::new()
Write-Host "Server browser logs in $logs"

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

if (Get-NetUDPEndpoint -LocalPort 7777 -ErrorAction SilentlyContinue) { throw 'Close the running CRBoom host first. This test would join it.' }
try {
    Start-Copy 'host' '-crHost -crLimit 2 -crName "<b>Browser test</b>"'
    Wait-Line 'host' 'CRNET listed on LAN'
    Start-Copy 'joiner' '-crBrowseJoin'
    Wait-Line 'joiner' 'CRNET found server "bBrowser test/b" 1/2 compatible'
    Wait-Line 'joiner' 'CRNET connected'
    Wait-Line 'joiner' 'CRNET world verified'
    Start-Copy 'latecomer' '-crBrowseJoin'
    Wait-Line 'latecomer' 'CRNET found server "bBrowser test/b" 2/2 compatible'
    Start-Sleep -Seconds 6
    if ((Get-Content -LiteralPath (Join-Path $logs 'latecomer.log') -Raw) -match 'CRNET Connecting') { throw 'The latecomer tried to join a full game.' }
    Write-Host 'PASS. Found, joined, and left a full game alone.'
} finally {
    foreach ($i in $instances) {
        if (!$i.Process.HasExited) { Stop-Process -InputObject $i.Process -Force -ErrorAction Continue; [void]$i.Process.WaitForExit(5000) }
    }
}
