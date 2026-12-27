@echo off
setlocal
cd /d "%~dp0"
call src\build-engine.cmd || exit /b 1
call src\build.cmd || exit /b 1
powershell.exe -NoProfile -File .\package.ps1
exit /b %errorlevel%
