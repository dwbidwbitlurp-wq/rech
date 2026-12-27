@echo off
cd /d "%~dp0"
powershell.exe -NoProfile -File src\test\models.ps1 || exit /b 1
call src\test\compile.cmd Bench || exit /b 1
Bench.exe || exit /b 1
Bench.exe || exit /b 1
