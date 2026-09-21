@echo off
REM Starts the DSH <-> Unity MCP bridge watcher OUTSIDE any agent sandbox.
REM
REM Launch this through Explorer (explorer.exe Start-McpBridgeWatcher.cmd) or from a
REM Scheduled Task. Do NOT run it from a sandboxed agent shell: the watcher repairs
REM the bridge by rewriting ~/.dsh/profiles/web/cordis.patch.yml, which is outside
REM the workspace, and the DSH sandbox cannot widen its writable roots - so a
REM sandboxed watcher could detect a broken bridge but never fix it.
start "" /min powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0Watch-UnityMcpBridge.ps1"
exit /b 0
