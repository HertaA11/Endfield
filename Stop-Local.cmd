@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0run\launch-local.ps1" -Action Stop
set "launchExit=%errorlevel%"
echo.
pause
exit /b %launchExit%
