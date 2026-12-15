<#
.SYNOPSIS
    Builds SheetMetalBendSequenceAddin in Release (x64), runs unit tests, stages the Portable_Installer payload,
    and installs the add-in into %APPDATA%\Autodesk\Inventor 2025\Addins\.
#>
[CmdletBinding()]
param(
    [string]$InventorVersion = "2025",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

function Resolve-DotNetExe {
    $candidates = @(
        "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe",
        "C:\Program Files\dotnet\dotnet.exe"
    )
    foreach ($cand in $candidates) {
        if (Test-Path $cand) {
            $sdks = & $cand --list-sdks 2>$null
            if ($sdks -match '^8\.') {
                return $cand
            }
        }
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) {
        $sdks = & $cmd.Source --list-sdks 2>$null
        if ($sdks -match '^8\.') {
            return $cmd.Source
        }
    }
    throw "No .NET 8 SDK was found. Install .NET 8 SDK (x64) or use Portable_Installer\Install.bat on target PCs."
}

$repoRoot = $PSScriptRoot
$dotnet = Resolve-DotNetExe
Write-Host "Using .NET SDK: $dotnet" -ForegroundColor Cyan

$slnPath = Join-Path $repoRoot "SheetMetalBendSequenceAddin.sln"

Write-Host "`nBuilding SheetMetalBendSequenceAddin (Release | x64)..." -ForegroundColor Cyan
& $dotnet build $slnPath -c Release -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }

if (-not $SkipTests) {
    Write-Host "`nRunning unit tests..." -ForegroundColor Cyan
    $testDll = Join-Path $repoRoot "SheetMetalBendSequenceAddin.Tests\bin\x64\Release\net8.0-windows\SheetMetalBendSequenceAddin.Tests.dll"
    if (-not (Test-Path $testDll)) {
        $testDll = Join-Path $repoRoot "SheetMetalBendSequenceAddin.Tests\bin\Release\net8.0-windows\SheetMetalBendSequenceAddin.Tests.dll"
    }
    & $dotnet exec $testDll
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed with exit code $LASTEXITCODE." }
}

$binDir = Join-Path $repoRoot "SheetMetalBendSequenceAddin\bin\x64\Release\net8.0-windows"
if (-not (Test-Path $binDir)) {
    $binDir = Join-Path $repoRoot "SheetMetalBendSequenceAddin\bin\Release\net8.0-windows"
}
if (-not (Test-Path (Join-Path $binDir "SheetMetalBendSequenceAddin.dll"))) {
    throw "Built SheetMetalBendSequenceAddin.dll not found under '$binDir'."
}

$filesToCopy = @(
    "SheetMetalBendSequenceAddin.dll",
    "SheetMetalBendSequenceAddin.deps.json",
    "SheetMetalBendSequenceAddin.pdb",
    "Autodesk.SheetMetalBendSequenceAddin.Inventor.addin"
)

# 1. Stage Portable_Installer\AddinFiles so Portable_Installer is self-contained
$portableFilesDir = Join-Path $repoRoot "Portable_Installer\AddinFiles"
New-Item -ItemType Directory -Path $portableFilesDir -Force | Out-Null
Get-ChildItem $portableFilesDir -File -ErrorAction SilentlyContinue | Remove-Item -Force
foreach ($f in $filesToCopy) {
    $src = Join-Path $binDir $f
    if (Test-Path $src) {
        Copy-Item $src -Destination $portableFilesDir -Force
    }
}
Write-Host "`nStaged Portable_Installer payload -> $portableFilesDir" -ForegroundColor Green

# 2. Install into %APPDATA%\Autodesk\Inventor <Version>\Addins\SheetMetalBendSequenceAddin\
$addinRoot = Join-Path $env:APPDATA "Autodesk\Inventor $InventorVersion\Addins"
$installDir = Join-Path $addinRoot "SheetMetalBendSequenceAddin"
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

$legacyAddin = Join-Path $addinRoot "Autodesk.SheetMetalBendSequenceAddin.Inventor.addin"
if (Test-Path $legacyAddin) { Remove-Item $legacyAddin -Force }

foreach ($f in $filesToCopy) {
    $src = Join-Path $binDir $f
    if (Test-Path $src) {
        Copy-Item $src -Destination $installDir -Force
    }
}

Write-Host "Installed SheetMetalBendSequenceAddin -> $installDir" -ForegroundColor Green
Write-Host "`nRestart Autodesk Inventor $InventorVersion to load 'Sheet Metal Bend Sequence & Drawing'." -ForegroundColor Yellow
