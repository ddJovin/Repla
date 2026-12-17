@echo off
setlocal
cd /d "%~dp0"
echo Repla Offline 2.3.0 - Windows x64
echo Close previous Repla instances before continuing.
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0Source\Install.ps1"
if errorlevel 1 goto failed
start "" "%~dp0Repla.exe"
exit /b 0
:failed
echo Setup did not complete. Check the message above and see README.txt.
pause
exit /b 1
