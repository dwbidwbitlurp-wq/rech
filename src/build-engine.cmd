@echo off
setlocal
cd /d "%~dp0engine"
set "PATH=%USERPROFILE%\.cargo\bin;%PATH%"
powershell.exe -NoProfile -File ..\rust-release.ps1 || exit /b 1
copy /y target\release\rech-asr.exe ..\..\rech-asr.exe >nul || exit /b 1
