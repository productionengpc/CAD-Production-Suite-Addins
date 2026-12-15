@echo off
setlocal EnableExtensions

echo ================================================================
echo   Design & Production Suite - Portable Installer (Inventor 2025+)
echo ================================================================
echo.

set "SRC_DIR=%~dp0AddinFiles"
if not exist "%SRC_DIR%\InventorProductionSuite.dll" (
    echo [ERROR] Pre-built add-in files not found in "%SRC_DIR%".
    echo Run install.ps1 first to build and populate AddinFiles.
    pause
    exit /b 1
)

set "INSTALLED=0"
for %%V in (2025 2026 2027) do (
    if exist "%APPDATA%\Autodesk\Inventor %%V" (
        call :InstallForVersion %%V
        set "INSTALLED=1"
    )
)

if "%INSTALLED%"=="0" (
    call :InstallForVersion 2025
)

echo.
echo Installation complete! Restart Autodesk Inventor to load "Design & Production Suite".
echo.
pause
exit /b 0

:InstallForVersion
set "VER=%~1"
set "TARGET=%APPDATA%\Autodesk\Inventor %VER%\Addins\InventorProductionSuite"
echo Installing for Inventor %VER% -> "%TARGET%"
if not exist "%TARGET%" mkdir "%TARGET%"
copy /Y "%SRC_DIR%\InventorProductionSuite.dll" "%TARGET%\" >nul
if exist "%SRC_DIR%\InventorProductionSuite.deps.json" copy /Y "%SRC_DIR%\InventorProductionSuite.deps.json" "%TARGET%\" >nul
if exist "%SRC_DIR%\InventorProductionSuite.pdb" copy /Y "%SRC_DIR%\InventorProductionSuite.pdb" "%TARGET%\" >nul
copy /Y "%SRC_DIR%\Autodesk.InventorProductionSuite.Inventor.addin" "%TARGET%\" >nul
exit /b 0
