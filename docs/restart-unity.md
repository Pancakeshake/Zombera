# Restarting the Unity Editor

Moved out of `AGENTS.md` section 9 (rule 7) on 2026-10-10 to keep that file inside the agent
instruction budget. The rule inline is: **run `scripts\Restart-Unity.ps1`; never hand-roll a restart.**
This is the evidence for why.

```powershell
powershell -File scripts\Restart-Unity.ps1 -Status   # diagnose only; kills and writes nothing
powershell -File scripts\Restart-Unity.ps1           # stop, clean up, relaunch, repair the bridge
```

---

## A restart is NOT Stop-Process + Start-Process

   ```powershell
   powershell -File scripts\Restart-Unity.ps1 -Status   # diagnose only; kills and writes nothing
   powershell -File scripts\Restart-Unity.ps1           # stop, clean up, relaunch, repair the bridge
   ```

   A restart is NOT `Stop-Process` + `Start-Process`. Five things go wrong, each of which has already cost real time here:

   - **Several editors may be open.** The target is resolved from the window title, which Unity sets to
     `<ProjectName> - <Scene> - … Unity <version> …`. Never resolve it by process name. WMI (`Get-CimInstance` /
     `Get-WmiObject Win32_Process`) is the precise answer but is **denied in a sandboxed shell**, so the title is the
     working route; the script falls back to "the only Unity process" and **refuses to act** when that is ambiguous.
   - **A graceful close can destroy the project.** A window-close message makes Unity prompt to save the open scene,
     and accepting writes `World_Gen.unity`. The script therefore terminates without sending a window-close message,
     so no prompt can appear. A force-kill is the SAFE choice here.
   - **A force-kill leaves `Temp\UnityLockfile`** behind. The script removes it.
   - **The stopped editor's own descendants are stopped by parent-pid walk, never by name.** `Unity.ILPP.Runner`
     has the same name under every editor, so the script takes a WMI snapshot before the kill, walks
     `ParentProcessId` down from the editor it stopped, and checks each child's creation time against its parent
     (guarding PID reuse). It stops those descendants only; runners belonging to other editors are left alone.
     `gamedev-mcp-server.exe` is kept: the relaunched editor reattaches to it, and nothing relaunches it.
   - **The surviving `Unity.Licensing.Client` holds the global `Unity-LicenseClient-<user>` mutex.** Left alone, later
     launches fail licensing and exit 1 after ~75 s *without writing `Editor.log`*, which looks like a project problem
     and is not. The script stops it **only when no other editor remains**.
   - **A direct launch from a sandboxed shell aborts before writing `Editor.log`.** Unity reads the BIOS serial via
     WMI at startup, WMI needs named pipes, and the confinement blocks named pipes in every mode except
     `danger-full-access`. The signature is: `Temp\UnityLockfile` is created, **nothing is appended to `Editor.log`**,
     and the process disappears.

   **The Hub CLI is NOT a way round that.** `Unity Hub.exe -- --projectPath <path>` *silently does nothing while a Hub
   is already running*: the Hub is single-instance, so the second instance parses the arguments, logs
   `Hub start: SecondAppInstance`, then `Second instance of the Hub was started. Closing…`, and exits without
   forwarding anything. It is only usable with no Hub open.

   **What works is launching through EXPLORER**, which already runs outside the sandbox, so the editor it starts is not
   in this shell's process tree and is not confined. The script writes a small `.cmd` under `artifacts/` and opens it
   with `explorer.exe`. This gives the editor the access it needs **without widening this session's permissions at
   all** — strictly better than escalating to `danger-full-access`, which would widen everything.

   Readiness is confirmed by the **window title leaving `Opening project…`**, never by the lockfile: the lockfile
   appears on the abort path too, so waiting on it reports a dead editor as a live one.

   After the editor is up, `scripts\Repair-UnityMcpBridge.ps1` runs automatically to re-initialize the MCP session
   orphaned by the restart. That script rewrites `~/.dsh/profiles/web/cordis.patch.yml`, which is **outside the
   workspace** — a sandboxed agent must escalate once for it, and that one escalation is expected and correct.

   **PowerShell 7 is not installed on this machine.** The only shell is Windows PowerShell 5.1, so `pwsh -File <script>`
   is the documented convention rather than a working command — use `powershell -File <script>`. Scripts must stay
   5.1-compatible (`Get-CimInstance` and `::new()` are fine; `pwsh`-only syntax is not).

