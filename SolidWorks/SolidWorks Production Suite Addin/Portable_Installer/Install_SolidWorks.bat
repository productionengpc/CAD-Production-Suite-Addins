@echo off
setlocal
echo ============================================================================
echo  SOLIDWORKS Design ^& Production Suite Add-in (2020-2026, x64) - Installer
echo ============================================================================
echo.

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [ERROR] Please right-click Install_SolidWorks.bat and choose "Run as administrator".
    echo         (SOLIDWORKS COM Add-In registration writes to HKLM\SOFTWARE\SolidWorks\AddIns)
    pause
    exit /b 1
)

set "SRC=%~dp0AddinFiles\SolidWorksProductionSuite.dll"
set "DST_DIR=%ProgramFiles%\SolidWorksProductionSuite"
set "DST=%DST_DIR%\SolidWorksProductionSuite.dll"
set "REGASM=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

if not exist "%SRC%" (
    echo [ERROR] Built DLL not found at: %SRC%
    pause
    exit /b 1
)
if not exist "%REGASM%" (
    echo [ERROR] 64-bit .NET Framework 4.8 RegAsm.exe not found at: %REGASM%
    pause
    exit /b 1
)

echo Copying add-in files to "%DST_DIR%"...
if not exist "%DST_DIR%" mkdir "%DST_DIR%"
copy /Y "%SRC%" "%DST%" >nul
if %errorlevel% neq 0 (
    echo [ERROR] Could not copy DLL. Please close SOLIDWORKS and try again.
    pause
    exit /b 1
)

echo Registering 64-bit COM Add-In with SOLIDWORKS...
"%REGASM%" /codebase "%DST%"
if %errorlevel% neq 0 (
    echo [ERROR] RegAsm registration failed.
    pause
    exit /b 1
)

echo.
echo [SUCCESS] SOLIDWORKS Design ^& Production Suite installed and registered!
echo           Open SOLIDWORKS -^> Tools -^> Add-Ins -^> Design ^& Production Suite.
echo.
pause
