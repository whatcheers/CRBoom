# Build and verify the northeast expansion. Use -Stage to resume one step after a failure.
[CmdletBinding()]
param(
    [ValidateSet('All', 'Import', 'Build', 'Capture', 'Play')]
    [string]$Stage = 'All',
    [ValidateRange(30, 3600)][int]$IdleSeconds = 480,
    [ValidateRange(60, 7200)][int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$logs = New-Item -ItemType Directory -Force -Path (Join-Path $project 'Logs')
$version = ((Get-Content (Join-Path $project 'ProjectSettings/ProjectVersion.txt') -First 1) -split ' ')[1]
$editor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
$game = Join-Path $project 'Build\CRBoom\CRBoom.exe'
$picture = Join-Path $project '..\..\screenshots\reduced-map\overhead-reduced'
$methods = @{
    Import = 'AlliantTower.EditorTools.DowntownSceneBuilder.AddMissingTiles'
    Build = 'AlliantTower.EditorTools.GameBuilder.Build'
    Capture = 'AlliantTower.EditorTools.ReducedSceneCheck.VerifyAndCapture'
}
$markers = @{
    Import = 'Downtown Walk: added \d+ tile\(s\)'
    Build = 'Game build Succeeded: 0 errors'
    Capture = '\[ReducedCheck\] Overhead capture written'
    Play = 'REDUCED MAP RESULT PASS'
}

function Get-WaveDisplaySettings {
    $display = @{}
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\CRBoom\CRBoom')
    if ($key) {
        try {
            foreach ($field in $key.GetValueNames()) {
                if ($field -like 'Screenmanager *' -and $key.GetValueKind($field) -eq 'DWord') {
                    $display[$field] = $key.GetValue($field)
                }
            }
        } finally { $key.Dispose() }
    }
    return $display
}

function Invoke-WaveStep([string]$Name) {
    if ($Stage -ne 'All' -and $Stage -ne $Name) { return }
    if (Get-Process Unity,CRBoom -ErrorAction SilentlyContinue) {
        throw 'Unity or CRBoom is already running. Leaving it untouched.'
    }
    $log = Join-Path $logs.FullName "wave4-$Name.log"
    $arguments = "-batchmode -logFile `"$log`""
    if ($Name -eq 'Play') {
        $exe = $game
        # Same headless invocation as Test-Gameplay. Only the editor renders an image.
        $before = Get-WaveDisplaySettings
        $arguments += ' -nographics -reducedMapCheck -wave4Check'
    } else {
        $exe = $editor
        $arguments += " -quit -projectPath `"$project`" -executeMethod $($methods[$Name])"
        if ($Name -eq 'Capture') { $arguments += ' -force-d3d11' }
        else { $arguments += ' -nographics' }
    }

    Write-Host "[Wave 4] $Name -> $log"
    $started = [DateTime]::UtcNow
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $progress = 0
    $size = -1
    $process = Start-Process -FilePath $exe -WorkingDirectory $project -WindowStyle Hidden -ArgumentList $arguments -PassThru
    try {
        # Keep a handle for the exit code even if the process exits between polls.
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
        if ($Name -eq 'Play') {
            # Some Unity versions still persist a batch window size. Restore only changed display values.
            $after = Get-WaveDisplaySettings
            foreach ($field in $before.Keys) {
                if ($before[$field] -ne $after[$field]) {
                    Set-ItemProperty -LiteralPath 'HKCU:\Software\CRBoom\CRBoom' -Name $field -Value $before[$field]
                }
            }
        }
    }
    if ((Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started -or
        !(Select-String -LiteralPath $log -Pattern $markers[$Name] -Quiet)) {
        throw "$Name did not write its success marker. See $log"
    }
    if ($Name -eq 'Capture') {
        foreach ($file in @("$picture.jpg", "$picture.json")) {
            $result = Get-Item -LiteralPath $file
            if (!$result.Length -or $result.LastWriteTimeUtc -lt $started) { throw "Stale capture $file" }
        }
    }
    if ($Name -eq 'Build' -and !(Test-Path -LiteralPath $game)) { throw "Missing $game" }
    if ($Name -eq 'Play') {
        foreach ($mode in @('walk','drive')) {
            $crossings = @(Select-String -LiteralPath $log -Pattern "REDUCED MAP PASS $mode across ")
            if ($crossings.Count -ne 6) { throw "Missing $mode crossings. See $log" }
        }
    }
    Write-Host "[Wave 4] $Name passed in $($timer.Elapsed)"
}

foreach ($step in @('Import', 'Build', 'Capture', 'Play')) { Invoke-WaveStep $step }
