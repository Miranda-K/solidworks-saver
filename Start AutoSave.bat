@echo off
rem Builds SwAutoSave.exe with the C# compiler built into Windows, then starts it.
rem Change these two numbers if you like: minutes between saves, backups kept per file.
set MINUTES=5
set BACKUPS=30
rem Folder with your KiCad projects. Leave empty to look in Documents. No quotes or trailing backslash.
set KICAD_FOLDER=

title SolidWorks and KiCad AutoSave
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
  if exist SwAutoSave.exe goto run
  echo Could not find the C# compiler that normally comes with Windows.
  pause
  exit /b 1
)

rem Build every time so updates are picked up. If the old copy cannot be deleted, it is running.
if exist SwAutoSave.exe del SwAutoSave.exe >nul 2>&1
if exist SwAutoSave.exe goto run
"%CSC%" /nologo /optimize /out:SwAutoSave.exe /r:Microsoft.CSharp.dll /r:System.Core.dll *.cs
if errorlevel 1 (
  echo The build failed. Send Claude the text above.
  pause
  exit /b 1
)

:run
SwAutoSave.exe %MINUTES% %BACKUPS% "%KICAD_FOLDER%"
pause
