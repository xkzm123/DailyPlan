@echo off
setlocal
cd /d "%~dp0\.."

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [x] csc.exe not found. Install .NET Framework 4.x first.
  exit /b 1
)

if not exist "DailyPlan.ico" (
  echo [i] generating DailyPlan.ico ...
  powershell -NoProfile -ExecutionPolicy Bypass -File "build\gen-icon.ps1"
)
if not exist "DailyPlan.tray.ico" (
  echo [i] generating DailyPlan.tray.ico ...
  powershell -NoProfile -ExecutionPolicy Bypass -File "build\gen-tray-icon.ps1"
)

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /utf8output ^
  /out:"DailyPlan.exe" ^
  /win32icon:"DailyPlan.ico" ^
  /win32manifest:"src\app.manifest" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "src\Program.cs" "src\Paths.cs" "src\Settings.cs" "src\TimerCore.cs" "src\Notes.cs" ^
  "src\Exporter.cs" "src\Theme.cs" "src\DpiForm.cs" "src\MainForm.cs" "src\SettingsForm.cs" "src\NotesForm.cs" "src\StatsForm.cs" "src\DataForm.cs" ^
  "src\AppContext.cs" "src\AssemblyInfo.cs"

if errorlevel 1 (
  echo [x] build failed
  exit /b 1
)

echo [ok] DailyPlan.exe
powershell -NoProfile -ExecutionPolicy Bypass -File "build\unblock.ps1"

if /i "%~1"=="test" (
  "%CSC%" /nologo /target:exe /platform:anycpu /optimize+ /codepage:65001 /utf8output ^
    /out:"tests\TestRunner.exe" /r:System.dll /r:System.Core.dll ^
    "src\Paths.cs" "src\Settings.cs" "src\TimerCore.cs" "src\Notes.cs" "src\Exporter.cs" "tests\TestRunner.cs"
  if errorlevel 1 exit /b 1
  "tests\TestRunner.exe"
)
