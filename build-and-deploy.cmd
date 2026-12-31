@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-and-deploy.ps1"
set "result=%errorlevel%"
if not "%result%"=="0" echo Build or deployment failed. See the error above.
pause
exit /b %result%
