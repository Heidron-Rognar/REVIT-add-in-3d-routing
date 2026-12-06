@echo off
setlocal
set "updater=%~dp0scripts\Update-SmoothRoute.ps1"
if not exist "%updater%" set "updater=%~dp0Update-SmoothRoute.ps1"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%updater%" %*
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo SmoothRoute update failed. Read the error above; do not bypass a failed build.
pause
exit /b %result%
