$ErrorActionPreference = "Stop"
$dir = $PSScriptRoot
$unityRoot = Split-Path (Split-Path $dir -Parent) -Parent
$pluginDir = Join-Path $unityRoot "Assets\Plugins\x86_64"
$scratch = Join-Path $unityRoot "Temp/FiringOrderPreviews"

New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
New-Item -ItemType Directory -Force -Path $scratch | Out-Null

$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) {
    throw "vcvars64.bat not found at $vcvars"
}

Push-Location $dir
try {
    Write-Host "=== Building FiringOrderUnity.dll ==="
    $dllOut = Join-Path $pluginDir "FiringOrderUnity.dll"
    $libOut = Join-Path $dir "FiringOrderUnity.lib"
    $objOut = Join-Path $dir "unity_bridge.obj"
    $buildDll = "`"$vcvars`" >nul && cl /nologo /O2 /MT /std:c++17 /EHsc /utf-8 /W3 /LD unity_bridge.cpp /Fo`"$objOut`" /link /OUT:`"$dllOut`" /IMPLIB:`"$libOut`""
    cmd /c $buildDll
    if ($LASTEXITCODE -ne 0) { throw "DLL compile failed with exit code $LASTEXITCODE" }

    Write-Host "=== Building test_presets.exe ==="
    $testExe = Join-Path $dir "test_presets.exe"
    $testObj = Join-Path $dir "test_presets.obj"
    $buildTest = "`"$vcvars`" >nul && cl /nologo /O2 /MT /std:c++17 /EHsc /utf-8 test_presets.cpp /Fo`"$testObj`" /Fe:`"$testExe`" `"$libOut`""
    cmd /c $buildTest
    if ($LASTEXITCODE -ne 0) { throw "Test compile failed with exit code $LASTEXITCODE" }

    Write-Host "=== Running test_presets.exe ==="
    $env:PATH = "$pluginDir;$env:PATH"
    & $testExe $scratch
    if ($LASTEXITCODE -ne 0) { throw "test_presets failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}
