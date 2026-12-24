@echo off
setlocal
echo ============================================================================
echo  SOLIDWORKS Design ^& Production Suite Add-in - Uninstaller
echo ============================================================================
echo.

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [ERROR] Please right-click Uninstall_SolidWorks.bat and choose "Run as administrator".
    pause
    exit /b 1
)

set "DST_DIR=%ProgramFiles%\SolidWorksProductionSuite"
set "DST=%DST_DIR%\SolidWorksProductionSuite.dll"
set "REGASM=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

if exist "%DST%" (
    echo Unregistering 64-bit COM Add-In...
    "%REGASM%" /unregister "%DST%"
    del /F /Q "%DST%"
)
if exist "%DST_DIR%" rmdir /S /Q "%DST_DIR%"

echo.
echo [SUCCESS] SOLIDWORKS Design ^& Production Suite uninstalled cleanly.
echo.
pause
