<#
.SYNOPSIS
    Uninstalls SheetMetalBendSequenceAddin from %APPDATA%\Autodesk\Inventor 2025\Addins\.
#>
[CmdletBinding()]
param(
    [string]$InventorVersion = "2025",
    [switch]$RemoveSettingsAndLogs
)

$ErrorActionPreference = "Stop"

$addinRoot = Join-Path $env:APPDATA "Autodesk\Inventor $InventorVersion\Addins"
$installDir = Join-Path $addinRoot "SheetMetalBendSequenceAddin"
$legacyAddin = Join-Path $addinRoot "Autodesk.SheetMetalBendSequenceAddin.Inventor.addin"

$removed = $false

if (Test-Path $installDir) {
    Remove-Item $installDir -Recurse -Force
    Write-Host "Removed: $installDir" -ForegroundColor Green
    $removed = $true
}

if (Test-Path $legacyAddin) {
    Remove-Item $legacyAddin -Force
    Write-Host "Removed: $legacyAddin" -ForegroundColor Green
    $removed = $true
}

if ($RemoveSettingsAndLogs) {
    $appDataDir = Join-Path $env:APPDATA "SheetMetalBendSequenceAddin"
    if (Test-Path $appDataDir) {
        Remove-Item $appDataDir -Recurse -Force
        Write-Host "Removed settings/logs: $appDataDir" -ForegroundColor Green
    }
}

if (-not $removed) {
    Write-Host "SheetMetalBendSequenceAddin was not installed under '$addinRoot'." -ForegroundColor Yellow
} else {
    Write-Host "`nUninstall complete. Restart Autodesk Inventor $InventorVersion." -ForegroundColor Cyan
}
