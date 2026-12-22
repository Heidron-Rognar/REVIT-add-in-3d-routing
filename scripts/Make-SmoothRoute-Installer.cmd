@echo off
setlocal
set "builder=%~dp0package-installer.ps1"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%builder%" %*
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo SmoothRoute installer build failed. Read the error above; do not bypass a failed build.
pause
exit /b %result%
