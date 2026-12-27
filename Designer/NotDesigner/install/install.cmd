@echo off
rem Installs the not tool from the package next to this file (see install.ps1); a double-click does it, too.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
if errorlevel 1 (echo. & echo The installation failed. & pause & exit /b 1)
pause
