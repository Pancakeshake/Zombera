# Unity Mcp Bridge

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

#### Bridge session drops (`Session not found`)

Tool calls fail with `Streamable HTTP error ... {"code":-32001,"message":"Session not found"}` whenever the client's cached session id is orphaned. That happens when the **plugin respawns the server (PID change)** and on **idle expiry** (server PID unchanged). It does **not** happen on every editor restart — measured, see "Keeping the bridge alive automatically" below. The client never self-heals: the server answers a stale session with HTTP 200 + `-32001` instead of the spec's `404`, so `@modelcontextprotocol/sdk` never treats it as session expiry and never reconnects.

```powershell
powershell -File scripts\Repair-UnityMcpBridge.ps1          # re-initialize the session
powershell -File scripts\Repair-UnityMcpBridge.ps1 -Status  # diagnose only, writes nothing
```

(PowerShell 7 is not installed on this machine — the only shell is Windows PowerShell 5.1 — so `pwsh` is not a working
command here. See §9 rule 7.)

Do not respond by editing game code or restarting Unity repeatedly — the *session* is stale, not the project. The script writes the DSH profile patch under `~/.dsh`, which is outside the repo, so a sandboxed agent needs write access there.

#### Keeping the bridge alive automatically

```powershell
# Start ONCE, from outside any agent sandbox (see below). It then runs in the background.
Start-Process explorer.exe scripts\Start-McpBridgeWatcher.cmd
powershell -File scripts\Watch-UnityMcpBridge.ps1 -Status   # is it healthy?
powershell -File scripts\Watch-UnityMcpBridge.ps1 -Once     # repair now, then exit
```

`Watch-UnityMcpBridge.ps1` polls `gamedev-mcp-server` and runs the repair itself when the bridge needs it, logging to
`artifacts/mcp-bridge/watch.log`. **It must be started from outside the sandbox** — through Explorer or a Scheduled
Task — because it repairs by rewriting `~/.dsh/…/cordis.patch.yml`, and the DSH sandbox **cannot** widen its writable
roots: *"One primary workspace root per session … extra writable roots are not part of `SandboxExecutionPolicy`."* A
sandboxed watcher could detect a broken bridge but never fix one, so it would need an escalation on every repair.

**Two traps are recorded in that script because both bit here:**

- **Never name a variable `$pid`.** PowerShell's `$PID` is a read-only automatic holding the *current*
  process's id, so `$pid = Get-ServerPid` fails silently and leaves your own id in place. The first
  version compared the watcher against the server, always saw a difference, and "repaired" on a trigger
  that had not happened — a watcher that fires on a bogus signal is worse than none. Use `$serverPidNow`.
- **An editor restart does NOT break the bridge.** Measured: across a full stop-and-relaunch the server
  held the same PID and `mcp__unity__*` kept working with the repair deliberately skipped. A PID change
  means a *plugin* restart; idle expiry — which leaves no local trace — is the likelier real outage,
  which is why the watcher also repairs periodically.

#### Log retrieval when the console cache is stuck

`console-get-logs` reads a plugin cache at `Temp/mcp-server/ai-editor-logs.txt`, capped at a **hardcoded 512 MB**. If a stray process holds that file open, it cannot rotate, so `console-get-logs` returns history **with gaps** (`console-clear-logs` fails outright with "being used by another process"). Unity's own `%LOCALAPPDATA%\Unity\Editor\Editor.log` is the complete, live alternative and needs no plugin.
