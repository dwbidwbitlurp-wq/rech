@echo off
setlocal
if not "%1"=="ShortcutTest" if not "%1"=="Localization" if not "%1"=="NativeTest" if not "%1"=="Bench" if not "%1"=="Edge" if not "%1"=="Looks" exit /b 2
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /lib:%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF /r:UIAutomationClient.dll,UIAutomationTypes.dll,WindowsBase.dll /r:Microsoft.CSharp.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32manifest:src\app.manifest /main:Rech.%1 /out:%1.exe src\*.cs src\test\%1.cs
if errorlevel 1 exit /b 1
%1.exe
