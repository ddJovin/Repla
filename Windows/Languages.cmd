@echo off
setlocal
cd /d "%~dp0"
if not exist runtime\python.exe goto error
echo Language codes: de fr es it pt pl uk tr ko ja zh
runtime\python.exe -I -c "import subprocess,sys; lang=input('Enter one language code: ').lower().strip();sys.exit(subprocess.call([sys.executable,'-I','-u','Source/setup_models.py',lang]))"
if errorlevel 1 goto error
echo Restart Repla to see the new languages.
pause
exit /b
:error
echo Run Install.cmd first or check the download error.
pause
exit /b 1
