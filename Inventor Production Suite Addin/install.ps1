<#
.SYNOPSIS
    Builds InventorProductionSuite (Design & Production Suite) in Release (x64),
    runs unit tests, stages Portable_Installer, and installs into Inventor 2025+ Addins.
.PARAMETER InventorVersion
    Target Autodesk Inventor version (default: 2025).
.PARAMETER RemoveLegacyStandaloneAddins
    Optionally removes the old separate SheetMetalDxfAddin and SheetMetalBendSequenceAddin
    installations from %APPDATA% so all tools appear cleanly on the unified ribbon only.
#>
[CmdletBinding()]
param(
    [string]$InventorVersion = "2025",
    [switch]$SkipTests,
    [switch]$RemoveLegacyStandaloneAddins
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
            if ($sdks -match '^8\.') { return $cand }
        }
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) {
        $sdks = & $cmd.Source --list-sdks 2>$null
        if ($sdks -match '^8\.') { return $cmd.Source }
    }
    throw "No .NET 8 SDK was found. Install .NET 8 SDK (x64) or use Portable_Installer\Install.bat."
}

$repoRoot = $PSScriptRoot
$dotnet = Resolve-DotNetExe
Write-Host "Using .NET SDK: $dotnet" -ForegroundColor Cyan

$slnPath = Join-Path $repoRoot "InventorProductionSuite.sln"
Write-Host "`nBuilding InventorProductionSuite (Release | x64)..." -ForegroundColor Cyan
& $dotnet build $slnPath -c Release -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }

if (-not $SkipTests) {
    Write-Host "`nRunning unit tests..." -ForegroundColor Cyan
    $testDll = Join-Path $repoRoot "InventorProductionSuite.Tests\bin\x64\Release\net8.0-windows\InventorProductionSuite.Tests.dll"
    if (-not (Test-Path $testDll)) {
        $testDll = Join-Path $repoRoot "InventorProductionSuite.Tests\bin\Release\net8.0-windows\InventorProductionSuite.Tests.dll"
    }
    & $dotnet exec $testDll
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed with exit code $LASTEXITCODE." }
}

$binDir = Join-Path $repoRoot "InventorProductionSuite\bin\x64\Release\net8.0-windows"
if (-not (Test-Path $binDir)) {
    $binDir = Join-Path $repoRoot "InventorProductionSuite\bin\Release\net8.0-windows"
}

$filesToCopy = @(
    "InventorProductionSuite.dll",
    "InventorProductionSuite.deps.json",
    "InventorProductionSuite.pdb",
    "Autodesk.InventorProductionSuite.Inventor.addin"
)

# 1. Stage Portable_Installer\AddinFiles
$portableFilesDir = Join-Path $repoRoot "Portable_Installer\AddinFiles"
New-Item -ItemType Directory -Path $portableFilesDir -Force | Out-Null
Get-ChildItem $portableFilesDir -File -ErrorAction SilentlyContinue | Remove-Item -Force
foreach ($f in $filesToCopy) {
    $src = Join-Path $binDir $f
    if (Test-Path $src) { Copy-Item $src -Destination $portableFilesDir -Force }
}
Write-Host "`nStaged Portable_Installer payload -> $portableFilesDir" -ForegroundColor Green

# 2. Install into %APPDATA%\Autodesk\Inventor <Version>\Addins\InventorProductionSuite\
$addinRoot = Join-Path $env:APPDATA "Autodesk\Inventor $InventorVersion\Addins"
$installDir = Join-Path $addinRoot "InventorProductionSuite"
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

foreach ($f in $filesToCopy) {
    $src = Join-Path $binDir $f
    if (Test-Path $src) { Copy-Item $src -Destination $installDir -Force }
}
Write-Host "Installed Design & Production Suite -> $installDir" -ForegroundColor Green

if ($RemoveLegacyStandaloneAddins) {
    foreach ($old in @("SheetMetalDxfAddin", "SheetMetalBendSequenceAddin")) {
        $oldDir = Join-Path $addinRoot $old
        if (Test-Path $oldDir) {
            Remove-Item $oldDir -Recurse -Force
            Write-Host "Removed legacy standalone add-in: $oldDir" -ForegroundColor Yellow
        }
    }
}

Write-Host "`nRestart Autodesk Inventor $InventorVersion to load the unified 'Design & Production' tab." -ForegroundColor Yellow
