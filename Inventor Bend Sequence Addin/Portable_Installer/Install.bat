@echo off
setlocal EnableExtensions

echo ================================================================
echo   SheetMetalBendSequenceAddin - Portable Installer (Inventor 2025+)
echo ================================================================
echo.

set "SRC_DIR=%~dp0AddinFiles"
if not exist "%SRC_DIR%\SheetMetalBendSequenceAddin.dll" (
    echo [ERROR] Pre-built add-in files not found in:
    echo         "%SRC_DIR%"
    echo Please run install.ps1 on the build machine first to populate AddinFiles.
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
    echo No existing Inventor 2025+ profile folder detected; installing for Inventor 2025...
    call :InstallForVersion 2025
)

echo.
echo Installation complete!
echo Please restart Autodesk Inventor to load "Sheet Metal Bend Sequence & Drawing".
echo.
pause
exit /b 0

:InstallForVersion
set "VER=%~1"
set "TARGET=%APPDATA%\Autodesk\Inventor %VER%\Addins\SheetMetalBendSequenceAddin"
echo Installing for Inventor %VER% -> "%TARGET%"
if not exist "%TARGET%" mkdir "%TARGET%"
copy /Y "%SRC_DIR%\SheetMetalBendSequenceAddin.dll" "%TARGET%\" >nul
if exist "%SRC_DIR%\SheetMetalBendSequenceAddin.deps.json" copy /Y "%SRC_DIR%\SheetMetalBendSequenceAddin.deps.json" "%TARGET%\" >nul
if exist "%SRC_DIR%\SheetMetalBendSequenceAddin.pdb" copy /Y "%SRC_DIR%\SheetMetalBendSequenceAddin.pdb" "%TARGET%\" >nul
copy /Y "%SRC_DIR%\Autodesk.SheetMetalBendSequenceAddin.Inventor.addin" "%TARGET%\" >nul
if errorlevel 1 (
    echo [ERROR] Failed to copy files for Inventor %VER%. Make sure Inventor is closed.
    exit /b 1
)
exit /b 0
