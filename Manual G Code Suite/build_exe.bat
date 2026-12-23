@echo off
cd /d "%~dp0"
echo ======================================================
echo  Building Standalone Windows Executable (PyInstaller)
echo ======================================================
if not exist "%~dp0.venv\Scripts\pyinstaller.exe" (
    echo Installing PyInstaller into .venv...
    "%~dp0.venv\Scripts\pip.exe" install pyinstaller
)
"%~dp0.venv\Scripts\pyinstaller.exe" --noconfirm --windowed --name "ManualGCodeStudio" --paths "%~dp0src" "%~dp0main.py"
echo.
echo Build finished! Executable located at:
echo   %~dp0dist\ManualGCodeStudio\ManualGCodeStudio.exe
pause
