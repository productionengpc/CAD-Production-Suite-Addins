@echo off
setlocal EnableExtensions

echo ================================================================
echo   Design & Production Suite - Portable Uninstaller
echo ================================================================
echo.

for %%V in (2025 2026 2027) do (
    if exist "%APPDATA%\Autodesk\Inventor %%V\Addins\InventorProductionSuite" (
        rmdir /S /Q "%APPDATA%\Autodesk\Inventor %%V\Addins\InventorProductionSuite"
        echo Removed add-in for Inventor %%V.
    )
)

echo.
echo Uninstall complete. Restart Autodesk Inventor.
pause
exit /b 0
