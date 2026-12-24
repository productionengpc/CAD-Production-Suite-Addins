@echo off
setlocal EnableExtensions

echo ================================================================
echo   Fusion Production Suite - Installer (Autodesk Fusion)
echo ================================================================
echo.

set "SRC=%~dp0FusionProductionSuite"
set "DST=%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite"

if not exist "%SRC%\FusionProductionSuite.py" (
    echo [ERROR] Source folder not found: "%SRC%"
    pause
    exit /b 1
)

echo Installing to "%DST%"...
if exist "%DST%" rmdir /S /Q "%DST%"
xcopy "%SRC%" "%DST%" /E /I /Y /Q >nul

echo.
echo Installed successfully!
echo Open Autodesk Fusion -> Utilities -> Scripts and Add-Ins -> Add-Ins tab
echo -> Select "FusionProductionSuite" -> Run (Run on Startup is enabled).
echo.
pause
exit /b 0
