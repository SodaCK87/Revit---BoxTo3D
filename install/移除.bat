@echo off
rem Launcher only: all messages are printed by the PowerShell script (keep this file ASCII).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Uninstall-BoxTo3D.ps1" %*
set "BXT_RC=%errorlevel%"
echo.
pause
exit /b %BXT_RC%
