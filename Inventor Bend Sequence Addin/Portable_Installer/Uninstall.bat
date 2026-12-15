@echo off
setlocal EnableExtensions

echo ================================================================
echo   SheetMetalBendSequenceAddin - Portable Uninstaller
echo ================================================================
echo.

set "REMOVED=0"
for %%V in (2025 2026 2027) do (
    if exist "%APPDATA%\Autodesk\Inventor %%V\Addins\SheetMetalBendSequenceAddin" (
        echo Removing from Inventor %%V...
        rmdir /S /Q "%APPDATA%\Autodesk\Inventor %%V\Addins\SheetMetalBendSequenceAddin"
        set "REMOVED=1"
    )
    if exist "%APPDATA%\Autodesk\Inventor %%V\Addins\Autodesk.SheetMetalBendSequenceAddin.Inventor.addin" (
        del /F /Q "%APPDATA%\Autodesk\Inventor %%V\Addins\Autodesk.SheetMetalBendSequenceAddin.Inventor.addin"
        set "REMOVED=1"
    )
)

if "%REMOVED%"=="0" (
    echo SheetMetalBendSequenceAddin was not found in Inventor 2025+ Addins folders.
) else (
    echo.
    echo Uninstall complete! Restart Autodesk Inventor for changes to take effect.
)

echo.
pause
exit /b 0
