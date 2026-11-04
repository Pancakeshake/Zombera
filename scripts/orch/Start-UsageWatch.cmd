@echo off
REM Starts the orch usage watcher hidden in the background. Double-click in Explorer.
REM The watcher only reads local logs and rewrites the local usage page.
REM `Start-UsageWatch.cmd serve` starts the local control server instead.
if /i "%~1"=="serve" (
  start "" /min powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0orch.ps1" serve
  exit /b 0
)
start "" /min powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0orch.ps1" usage watch
exit /b 0
