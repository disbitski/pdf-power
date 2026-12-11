@echo off
rem Double-click to build (if needed) and install PDF Power for the current user.
cd /d "%~dp0"
if not exist bin\PDFPower.exe call build.cmd || goto :fail
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\install.ps1" || goto :fail
echo.
pause
exit /b 0
:fail
echo.
echo Install failed.
pause
exit /b 1
