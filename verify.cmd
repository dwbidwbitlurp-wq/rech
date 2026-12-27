@echo off
cd /d "%~dp0"
powershell.exe -NoProfile -File src\test\models.ps1 || exit /b 1
setlocal
cd /d "%~dp0"
call src\test\compile.cmd Looks || exit /b 1
call src\test\compile.cmd ShortcutTest || exit /b 1
call src\test\compile.cmd Localization || exit /b 1
call src\test\compile.cmd Edge || exit /b 1
call src\test\compile.cmd NativeTest || exit /b 1
powershell.exe -NoProfile -File src\test\synth.ps1 || exit /b 1
call src\build.cmd test || exit /b 1
Tests.exe || exit /b 1
