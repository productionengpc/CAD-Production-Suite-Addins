[CmdletBinding()]
param(
    [string]$InventorVersion = "2025",
    [switch]$RemoveSettingsAndLogs
)

$ErrorActionPreference = "Stop"
$addinRoot = Join-Path $env:APPDATA "Autodesk\Inventor $InventorVersion\Addins"
$installDir = Join-Path $addinRoot "InventorProductionSuite"

if (Test-Path $installDir) {
    Remove-Item $installDir -Recurse -Force
    Write-Host "Removed: $installDir" -ForegroundColor Green
} else {
    Write-Host "InventorProductionSuite was not installed under '$addinRoot'." -ForegroundColor Yellow
}

if ($RemoveSettingsAndLogs) {
    $appDataDir = Join-Path $env:APPDATA "InventorProductionSuite"
    if (Test-Path $appDataDir) {
        Remove-Item $appDataDir -Recurse -Force
        Write-Host "Removed settings/logs: $appDataDir" -ForegroundColor Green
    }
}
