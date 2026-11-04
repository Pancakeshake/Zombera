@echo off
REM Starts the orch usage watcher hidden in the background. Double-click in Explorer.
REM The watcher only reads local logs and rewrites the local usage page.
start "" /min powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0orch.ps1" usage watch
exit /b 0
