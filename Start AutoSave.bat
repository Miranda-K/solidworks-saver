@echo off
rem Builds SwAutoSave.exe with the C# compiler built into Windows, then starts it.
rem Change these two numbers if you like: minutes between saves, backups kept per file.
set MINUTES=5
set BACKUPS=30

title SolidWorks AutoSave
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if exist SwAutoSave.exe goto run
if not exist "%CSC%" (
  echo Could not find the C# compiler that normally comes with Windows.
  pause
  exit /b 1
)
"%CSC%" /nologo /optimize /out:SwAutoSave.exe /r:Microsoft.CSharp.dll /r:System.Core.dll SwAutoSave.cs
if errorlevel 1 (
  echo The build failed. Send Claude the text above.
  pause
  exit /b 1
)

:run
SwAutoSave.exe %MINUTES% %BACKUPS%
pause
