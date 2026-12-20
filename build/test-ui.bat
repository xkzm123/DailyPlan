@echo off
setlocal
cd /d "%~dp0\.."

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

"%CSC%" /nologo /target:exe /platform:anycpu /optimize+ /codepage:65001 /utf8output ^
  /main:DailyPlan.UiFlow /out:"tests\UiFlow.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "src\Program.cs" "src\Paths.cs" "src\Settings.cs" "src\TimerCore.cs" "src\Notes.cs" ^
  "src\Exporter.cs" "src\Theme.cs" "src\DpiForm.cs" "src\MainForm.cs" "src\SettingsForm.cs" "src\NotesForm.cs" "src\StatsForm.cs" "src\DataForm.cs" ^
  "src\AppContext.cs" "tests\UiFlow.cs"
if errorlevel 1 exit /b 1
"tests\UiFlow.exe"
