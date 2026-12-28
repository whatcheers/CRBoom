# Verify (and optionally rebuild) the I-380 and US 30 roads in DowntownWalk.
[CmdletBinding()]
param(
    [switch]$Rebuild,
    [ValidateRange(30, 3600)][int]$IdleSeconds = 480,
    [ValidateRange(60, 7200)][int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$logs = New-Item -ItemType Directory -Force -Path (Join-Path $project 'Logs')
$version = ((Get-Content (Join-Path $project 'ProjectSettings/ProjectVersion.txt') -First 1) -split ' ')[1]
$editor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
$auditCsv = Join-Path $logs.FullName 'I380-audit.csv'

function Invoke-I380Step([string]$Name, [string]$Method, [string[]]$Markers, [scriptblock]$Check = $null) {
    if (Get-Process Unity -ErrorAction SilentlyContinue) {
        throw 'Unity is already running. Leaving it untouched.'
    }
    $log = Join-Path $logs.FullName "i380-$Name.log"
    $arguments = "-batchmode -nographics -quit -projectPath `"$project`" -executeMethod $Method -logFile `"$log`""
    Write-Host "[I-380] $Name ($Method) -> $log"
    $started = [DateTime]::UtcNow
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $progress = 0
    $size = -1
    $process = Start-Process -FilePath $editor -WorkingDirectory $project -WindowStyle Hidden -ArgumentList $arguments -PassThru
    try {
        $null = $process.Handle
        while (!$process.WaitForExit(3000)) {
            $length = (Get-Item -LiteralPath $log -ErrorAction SilentlyContinue).Length
            if ($length -ne $size) {
                $size = $length
                $progress = $timer.Elapsed.TotalSeconds
            }
            if ($timer.Elapsed.TotalSeconds -gt $TimeoutSeconds -or $timer.Elapsed.TotalSeconds - $progress -gt $IdleSeconds) {
                Stop-Process -InputObject $process -Force
                $null = $process.WaitForExit(10000)
                throw "$Name timed out after $($timer.Elapsed). See $log"
            }
        }
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw "$Name exited with code $($process.ExitCode). See $log" }
    } finally {
        $process.Dispose()
    }
    if ((Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) {
        throw "$Name log is stale. See $log"
    }
    foreach ($marker in $Markers) {
        if (!(Select-String -LiteralPath $log -Pattern $marker -Quiet)) {
            throw "$Name did not write expected marker '$marker'. See $log"
        }
    }
    if ($Check) { & $Check $log }
    Write-Host "[I-380] $Name passed in $($timer.Elapsed)"
}

if ($Rebuild) {
    Invoke-I380Step -Name 'rebuild' `
        -Method 'AlliantTower.EditorTools.I380Builder.RebuildScenes' `
        -Markers @('I-380:', '\[ReducedScene\] Retained')
}

$env:I380_AUDIT = $auditCsv
Invoke-I380Step -Name 'audit' `
    -Method 'AlliantTower.EditorTools.I380Builder.AuditRoads' `
    -Markers @('I380 scan \d+ segments:') `
    -Check {
        param($log)
        if (!(Test-Path -LiteralPath $auditCsv)) { throw "Missing audit CSV $auditCsv" }
        $rows = @(Import-Csv -LiteralPath $auditCsv)
        if ($rows.Count -gt 0) {
            Write-Host "[I-380] Audit flagged $($rows.Count) row(s):"
            $rows | Format-Table -AutoSize | Out-String | Write-Host
            throw "Audit found $($rows.Count) flagged row(s). See $auditCsv"
        }
    }

Invoke-I380Step -Name 'drive' `
    -Method 'AlliantTower.EditorTools.I380Builder.DriveRamps' `
    -Markers @('I380Drive summary fullPass=\d+ failedSpans=0')

Invoke-I380Step -Name 'bridges' `
    -Method 'BridgeDriveCheck.Run' `
    -Markers @('BridgeTrial ') `
    -Check {
        param($log)
        $fails = @(Select-String -LiteralPath $log -Pattern 'BridgeFail ')
        if ($fails.Count -gt 0) {
            $fails | ForEach-Object { Write-Host $_.Line }
            throw "BridgeDriveCheck reported $($fails.Count) failure(s). See $log"
        }
    }

Write-Host '[I-380] All checks passed.'
