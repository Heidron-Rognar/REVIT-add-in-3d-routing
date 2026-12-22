@echo off
setlocal
set "updater=%~dp0update-smoothroute-exe.ps1"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%updater%" %*
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo SmoothRoute update failed. Read the error above, or ask the sender for the newest SmoothRoute-Setup-2026.exe file.
pause
exit /b %result%
