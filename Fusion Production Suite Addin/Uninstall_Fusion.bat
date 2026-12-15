@echo off
setlocal EnableExtensions
set "DST=%APPDATA%\Autodesk\Autodesk Fusion 360\API\AddIns\FusionProductionSuite"
if exist "%DST%" (
    rmdir /S /Q "%DST%"
    echo Removed FusionProductionSuite from Autodesk Fusion AddIns.
) else (
    echo FusionProductionSuite is not currently installed.
)
pause
exit /b 0
