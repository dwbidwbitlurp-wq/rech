@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0" || exit /b 1
set "TEMP=%CD%"
set "TMP=%CD%"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" exit /b 2
set "FLAGS=/nologo /noconfig /target:winexe /platform:x64 /langversion:5 /codepage:65001 /optimize+ /debug- /warn:4 /warnaserror+ /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,Microsoft.CSharp.dll"
rem The .NET Framework compiler embeds its default asInvoker manifest.
if /i "%~1"=="/check" goto check
if not "%~1"=="" exit /b 2
if not exist BuildHashes.cs (
  echo Provide BuildHashes.cs or use build-setup.cmd /check.
  exit /b 3
)
if exist Setup.exe (
  echo Setup.exe already exists. Move it before building.
  exit /b 4
)
"%CSC%" %FLAGS% /win32manifest:..\src\app.manifest /win32icon:..\rech.ico /out:Setup.exe Setup.cs BuildHashes.cs
exit /b %errorlevel%
:check
if exist Setup.check.exe exit /b 4
"%CSC%" %FLAGS% /define:CHECK_ONLY /out:Setup.check.exe Setup.cs
if errorlevel 1 exit /b 1
del /q Setup.check.exe
if exist Setup.check.exe exit /b 5
echo Compilation OK. No executable retained.
exit /b 0
