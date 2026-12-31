# Drives the bulldozer at Greene Square by itself and prints what it measured. Pictures land next to the report.
# A real 1080p window, but off the screen, behind everything and never with the keyboard: without a window the frame times are wrong.
param([string]$out="$PSScriptRoot\..\Logs\dirt",[int]$limit=330,[string]$more="")
if(Get-Process CRBoom -ErrorAction SilentlyContinue){'CRBoom is running: not testing'; exit 1}
Add-Type 'using System;using System.Runtime.InteropServices;public class W{[DllImport("user32.dll")]public static extern bool LockSetForegroundWindow(uint c);[DllImport("user32.dll")]public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int t,uint f);[DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int c);[DllImport("user32.dll")]public static extern bool SetProcessDPIAware();}'
$exe=(Resolve-Path "$PSScriptRoot\..\Build\CRBoomDirt\CRBoom.exe").Path; New-Item -ItemType Directory -Force $out | Out-Null; $out=(Resolve-Path $out).Path; Remove-Item "$out\report.txt" -ErrorAction SilentlyContinue
[void][W]::SetProcessDPIAware(); [void][W]::LockSetForegroundWindow(1)
"Card before: " + (nvidia-smi --query-gpu=utilization.gpu,memory.used --format=csv,noheader)
$p=Start-Process $exe -WindowStyle Minimized -PassThru -ArgumentList "-screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -popupwindow -keepWindow -crQuality 3 -dirtTest `"$out`" $more -logFile `"$out\player.log`""
$end=(Get-Date).AddSeconds($limit); $placed=$false
while(-not $p.HasExited -and (Get-Date) -lt $end){
  $p.Refresh(); $h=$p.MainWindowHandle
  if($h -ne [IntPtr]::Zero){ [void][W]::SetWindowPos($h,[IntPtr]1,-9000,0,1920,1080,0x0010); if(-not $placed){[void][W]::ShowWindow($h,4); $placed=$true} }
  Start-Sleep -Milliseconds $(if($placed){1000}else{50})
}
if(-not $p.HasExited){Stop-Process -Id $p.Id -Force; 'TIMED OUT'}
if(Test-Path "$out\report.txt"){Get-Content "$out\report.txt"}else{Select-String "$out\player.log" -Pattern 'DIRT|Exception|rror' | Select-Object -First 20 | ForEach-Object Line}

# Scan the whole log, including shader validation before DirtCheck subscribes.
$bad='more uavs|exception:|assertion failed|assert failed|failed to dispatch|dispatch.*fail|shader error|compute\s*shader.*(invalid|error|limit|not set)|kernel.*invalid|Crash!!!|device removed|^DIRT FAIL'
if (!(Test-Path "$out/player.log") -or !(Test-Path "$out/report.txt")) { throw "Missing dirt test output in $out" }
$errors = @(Select-String -Path "$out/player.log" -Pattern $bad)
$errors | Select-Object -First 5 | ForEach-Object { Write-Output $_.Line }
if ($p.ExitCode -ne 0 -or $errors.Count -or (Select-String -Path "$out/report.txt" -Pattern '^FAIL' -Quiet)) {
    throw "Dirt regression failed. See $out"
}
