@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "FLAGS=/nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /lib:%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF /r:UIAutomationClient.dll,UIAutomationTypes.dll,WindowsBase.dll /r:Microsoft.CSharp.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32manifest:app.manifest /win32icon:..\rech.ico"
if /i "%1"=="test" goto tests
"%CSC%" %FLAGS% /out:..\Rech.exe *.cs
exit /b %errorlevel%
:tests
"%CSC%" %FLAGS% /target:exe /main:Rech.Tests /out:..\Tests.exe *.cs test\Tests.cs
