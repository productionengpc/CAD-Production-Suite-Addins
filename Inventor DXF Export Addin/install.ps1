<#
.SYNOPSIS
    Builds SheetMetalDxfAddin in Release (x64), stages the Portable_Installer payload,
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

$slnPath = Join-Path $repoRoot "SheetMetalDxfAddin.sln"
$addinProj = Join-Path $repoRoot "SheetMetalDxfAddin\SheetMetalDxfAddin.csproj"
$testsProj = Join-Path $repoRoot "SheetMetalDxfAddin.Tests\SheetMetalDxfAddin.Tests.csproj"

Write-Host "`nBuilding SheetMetalDxfAddin (Release | x64)..." -ForegroundColor Cyan
& $dotnet build $slnPath -c Release -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }

if (-not $SkipTests) {
    Write-Host "`nRunning unit tests..." -ForegroundColor Cyan
    $testDll = Join-Path $repoRoot "SheetMetalDxfAddin.Tests\bin\x64\Release\net8.0-windows\SheetMetalDxfAddin.Tests.dll"
    if (-not (Test-Path $testDll)) {
        $testDll = Join-Path $repoRoot "SheetMetalDxfAddin.Tests\bin\Release\net8.0-windows\SheetMetalDxfAddin.Tests.dll"
    }
    & $dotnet exec $testDll
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed with exit code $LASTEXITCODE." }
}

$binDir = Join-Path $repoRoot "SheetMetalDxfAddin\bin\x64\Release\net8.0-windows"
if (-not (Test-Path $binDir)) {
    $binDir = Join-Path $repoRoot "SheetMetalDxfAddin\bin\Release\net8.0-windows"
}
if (-not (Test-Path (Join-Path $binDir "SheetMetalDxfAddin.dll"))) {
    throw "Built SheetMetalDxfAddin.dll not found under '$binDir'."
}

$filesToCopy = @(
    "SheetMetalDxfAddin.dll",
    "SheetMetalDxfAddin.deps.json",
    "SheetMetalDxfAddin.pdb",
    "Autodesk.SheetMetalDxfAddin.Inventor.addin"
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

# 2. Install into %APPDATA%\Autodesk\Inventor <Version>\Addins\SheetMetalDxfAddin\
$addinRoot = Join-Path $env:APPDATA "Autodesk\Inventor $InventorVersion\Addins"
$installDir = Join-Path $addinRoot "SheetMetalDxfAddin"
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

# Remove legacy root-level .addin if present
$legacyAddin = Join-Path $addinRoot "Autodesk.SheetMetalDxfAddin.Inventor.addin"
if (Test-Path $legacyAddin) { Remove-Item $legacyAddin -Force }

foreach ($f in $filesToCopy) {
    $src = Join-Path $binDir $f
    if (Test-Path $src) {
        Copy-Item $src -Destination $installDir -Force
    }
}

Write-Host "Installed SheetMetalDxfAddin -> $installDir" -ForegroundColor Green
Write-Host "`nRestart Autodesk Inventor $InventorVersion to load 'Sheet Metal DXF Export'." -ForegroundColor Yellow
