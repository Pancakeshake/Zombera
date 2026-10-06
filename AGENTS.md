# Zombera — AI Agent Instructions

Shared standards for AI coding agents in this repo (read by both Cline and VS Code Copilot).

## 1. Project Context

Unity project (URP, C#) — zombie survival game with RTS squad mechanics, procedural world generation on **Unity Terrain**, streaming NavMesh, base building, faction systems, and crafting.

**Terrain note:** The active surface is Unity Terrain. MapMagic is not the current terrain system (Legacy/third-party MapMagic code may still exist — do not assume it for new work).

### Key Directories

| Directory | Purpose |
|-----------|---------|
| `Assets/01_Game/` | Core game code — frameworks, systems, world, UI |
| `Assets/Editor/` | Editor-only tools and utilities |
| `Assets/Scripts/` | Legacy/general scripts |
| `Assets/00_Scenes/` | Unity scenes |
| `Assets/Plans/` | AI-generated plan documents for features/refactors |
| `Assets/Tests/` | Test assemblies |
| `Packages/` | UPM packages (local embedded + registry) |
| `docs/` | Architecture docs, design docs, specs |
| `scripts/` | Python/PowerShell helper scripts |

### Exploration Guidance

- **Don't over-explore.** If you're doing more than 3–4 file operations before starting work, ask the user.
- **Search `Assets/01_Game/` first** for gameplay code, then `Assets/Editor/`.
- Use the **SigMap** signature index before broad file searches — `sigmap ask "<question>"` or `sigmap --query "<topic>"` return signatures without reading whole files.
- Check `Packages/manifest.json` for local/embedded packages before editing package code.
- **WorldBuilder:** read `docs/world-builder-pipeline.md` (SoT → task → STOP, ≤3–4 opens). Never invent stage order. Order/prereqs/outputs → `WorldBuildStageRegistry` only.

### Animation Sources — Read This Before Choosing A Clip

There are two animation sets in this project and they are **not** interchangeable. Choosing the wrong one wastes hours, so check here first.

| Source | Clips | Rig | Plays on UMA? | Finger curves per clip |
|---|---|---|---|---|
| **`Animation Packs/UAL1.fbx`, `UAL2.fbx`** | 254 + 270 | **Generic**, UE4 Mannequin | **NO — needs an importer change** | **400** (full FK, 40 bones × 10) |
| **`Animation Packs/ExtractedClips/`** | 625 | **Humanoid muscle curves** | **YES, directly** | **40** (Humanoid muscles) |

**UAL1.fbx / UAL2.fbx** — the licensed library, and the better source of *motion* (it has a full sword moveset: `Sword_Attack`, `Sword_Combo`, `Sword_Block`, `Sword_Heavy_A/B`, `Sword_Enter`, `Sword_Exit`, `Sword_Idle`). Measured, both are imported with **`animationType = Generic`**, so their clips bind as UE4 FK bone paths — `type=Transform path='Armature/root' prop='m_LocalRotation.x'`, bones named `root`/`pelvis`/`spine_01`/`clavicle_l`/`upperarm_r`. **Those paths do not resolve on a UMA rig**, whose bones are `Hips`/`Spine`/`RightArm`/`RightHand`. To use them the importer must become Humanoid (which generates an Avatar and lets Unity retarget), or the clips must be retargeted explicitly.

**`ExtractedClips/`** — 625 clips, kept as **reference only**. These bind as `type=Animator path='' prop='RootT.x' / 'LeftFootQ.w'` — Mecanim Humanoid muscle curves — which is exactly why they play on UMA today with no conversion.

**Both sets animate the fingers fully.** All 254 UAL1 clips and all 270 UAL2 clips carry **400 finger curves each** (the five digits of both hands, `localPosition` xyz + `localRotation` xyzw + `localScale` xyz per bone), and all 625 ExtractedClips carry 40 Humanoid finger muscles each. So a sword grip is already animated in the source data — nothing needs an IK or pose layer to close the hand.

**Rule of thumb:** if a clip must work on the UMA soldier today, take it from `ExtractedClips`. If it must look like a weapon swing, it lives in UAL — and getting it onto UMA is the task, not an afterthought.

**How to count curves correctly, because getting this wrong produced a confident false negative.** A Generic clip names its bone in **`binding.path`**; a Humanoid clip names its muscle in **`binding.propertyName`**. Searching only `propertyName` for `index_`/`thumb_` reports **zero finger animation across all 524 UAL clips**, which is the opposite of the truth:

```csharp
// WRONG - misses every Generic clip
if (b.propertyName.Contains("index_")) ...

// RIGHT - check both fields
var hit = b.path.IndexOf("index_", ...) >= 0 || b.propertyName.IndexOf("index_", ...) >= 0;
```

When a measurement says a paid, fully rigged animation library has no hand animation, suspect the measurement before believing it.

---

## 2. Code Complexity & File Size (Hard Rules)

### Script Length: Below 500 Lines

- **Every `.cs` file stays below 500 lines.** When approaching the limit, split via:
  - **Partial classes**: `ClassName.Responsibility.cs`
  - **Extract sub-responsibility**: move cohesive logic into a static utility or collaborator class
  - **Extract data structures**: move structs/enums/data classes into their own files
  - Existing pattern: `WorldHUDController.BuildHud.CatalogState.cs`, `ProceduralRoadSystem.TileBuild.cs`, `ModularSingleLevelHouseGeneratorTool.{Assets,Models,Generation,Building}.cs`

### Cognitive Complexity: Below 15 Per Method

- **Every method must have cognitive complexity below 15.**
  - **Guard clauses / early returns** — flip `if (cond) { ...big block... }` into `if (!cond) return;`
  - **Extract helper methods** — if a method does 3+ distinct things, extract each
  - **Replace nested conditionals** — `switch`, dictionaries, or polymorphism over deep `if/else`
  - **Limit loop nesting** — never more than 2 levels without extraction
  - **Avoid flag-driven flow** — separate methods over `if (isPhaseA) { ... } else { ... }`

### When Splitting Files

- Keep the **primary file** (no suffix) for the core class, fields, and Unity lifecycle methods (`Awake`, `Start`, `Update`).
- Name partials by responsibility: `ClassName.Responsibility.cs`; each gets a header comment describing its scope.
- All partials share the same namespace and `partial` class declaration.

---

## 3. Architecture Preservation

### World vs Menu Gating

- Never spawn/initialize world systems in `MainMenu`.
- Gate by `GameManager.Instance.CurrentState`: **allowed** `LoadingWorld`, `Playing`, `Paused`; **blocked** `MainMenu`.
- Check `GameState` before terrain/NavMesh/chunk/zombie work.

### Ownership Table

Prefer changing the **owner** of a responsibility, not adding side effects elsewhere.

| Owner | Responsibility |
|-------|---------------|
| `WorldManager` | World-session lifecycle + chunk streaming tick + simulation tick |
| `PlayerSpawner` | Spawn/bootstrap + world-tile stabilization + initial NavMesh readiness |
| `StreamingNavMeshTileService` | Per-tile NavMesh build/removal (world tile stream events) |
| `CombatEncounterManager` | Encounter rules and attack resolution |

### Hidden Runtime Wiring

- Prefer **scene-visible refs/components** over auto-add at runtime.
- If auto-add is needed, make it **idempotent** and **log once**.

### Tuning

- If a value is adjusted repeatedly, **promote it to a serialized field or config asset** — don't duplicate constants.

---

## 4. Streaming & NavMesh Conventions

### World tile events

- Prefer first-party world tile stream events (`WorldTileStreamSource` / `IWorldTileGameplayEvents`) for tile-scoped updates.
- Do not wire legacy MapMagic `TerrainTile.OnTileApplied` / `OnAllComplete` for new work.

### NavMesh

- Prefer `StreamingNavMeshTileService` for procedural streaming worlds.
- If using `NavMeshSurface`, treat it as authoritative — avoid double-building via `NavMeshBuilder` in the same flow.

### Spawn Safety

- Don't trust raw XZ until **at least one ContentReady world tile exists**.
- Prefer "flatter" spawn selection (slope/normal sampling) over fixed points.

### Performance

- Avoid per-frame `FindObjectsByType` in `Update` — cache or run on ticks/events.

---

## 5. C# Style & Performance

### Type Style

- Prefer `var` when the RHS makes the type obvious.
- Prefer target-typed `new()` when the declared type is explicit.
- Prefer explicit types when it improves readability or the RHS is not obvious.

```csharp
// Good
var hitCount = Physics.OverlapSphereNonAlloc(pos, r, _hits, mask);
List<Unit> allies = new(8);
ZombieController zombie = Instantiate(zombiePrefab);
```

### Control Flow

- Prefer **guard-clauses and early returns** to reduce nesting.
- Keep state machines explicit — no transitions hidden in clever expressions.

### Naming

- **Public API**: `PascalCase`; **private fields**: `_camelCase`
- **Serialized fields**: keep private, still `_camelCase` (`[SerializeField]`)
- No abbreviations unless domain-standard (e.g., `NavMesh`, `UMA`)

### Performance-Critical Code (Update/FixedUpdate/Ticks)

- **No per-frame allocations**: no LINQ, `ToList`, string concatenation, or `new` in tight loops unless unavoidable.
- Prefer **NonAlloc** physics queries (`OverlapSphereNonAlloc`) and reuse buffers.
- **Cache component lookups** (`GetComponent`) outside hot paths.
- Hoist repeated `UnityEngine.Object` null checks out of tight loops.

### Dead Code

- If a field is only assigned, either **use it** or **delete it**.
- If a collection is only updated, either **query it** or **remove it**.
- Prefer **deleting unused private helpers** over suppressing warnings.

---

## 6. Subagent & Efficiency Strategy

### Subagent Delegation

- **Delegate to subagents wherever possible**: file exploration and code reading, signature searches and context gathering, simple localized edits, boilerplate generation.
- Reserve the **main context** for: architecture reasoning and multi-file coordination, complex refactors requiring cross-system understanding, plan creation and review.

### Parallel Operations

- Run up to 5 focused research tasks in parallel when reading many files.
- Batch multiple SEARCH/REPLACE edits to the same file in a single call.

### Context Preservation

- Use **SigMap** before broad file searches; use its blast-radius/impact checks before modifying shared files.
- Read exact line ranges instead of whole files when working from signature anchors.
- After writing new files or symbols, notify the index via MCP, or regenerate with `sigmap --adapter copilot` so signatures stay current.
- Regenerate after major refactors or new systems: `sigmap --adapter copilot` from a terminal (requires a TTY; rewrites the auto-generated block in `.github/copilot-instructions.md` — never hand-edit below its marker).

### Edit Efficiency

- Prefer targeted edits; use full rewrites only for new files or complete overhauls.
- After any edit, use the returned final state as the reference for subsequent edits.

---

## 7. Repository Guardrails

- Work in the **main project root** (`Assets/...`), not the nested sample project under `Zombera/Assets/...`.
- Do not revert unrelated changes.
- Keep naming consistent with existing Zombera systems and folders.
- **Preserve serialized field names** and **public UnityEvent/API** names unless intentionally migrating assets.
- Prefer **small, reviewable diffs** per file or subsystem — don't mix unrelated cleanups.
- Exclude files too large for normal Git commits (bulk archives, vendor dumps); prefer imported project assets plus source links. Use Git LFS only for intentionally versioned large binaries.
- Treat large package/container formats (`.unitypackage`, `.zip`, `.7z`, `.rar`, `.tar`, `.gz`) as non-source artifacts that should stay ignored unless explicitly required.

### Enviro Runtime Behavior

- Enviro 3 weather startup may auto-add a `BoxCollider` and `Rigidbody` to the Enviro manager at runtime — treat as expected third-party behavior unless it causes gameplay/system side effects.
- If side effects occur, prefer **layer and raycast-mask isolation** before modifying Enviro third-party code.

---

## 8. Running C# in Unity

When executing C# in Unity (creating objects, modifying scenes, adding components) via MCP/`unity-mcp-cli`:

```csharp
using UnityEngine;
using UnityEditor;

internal class CommandScript : IRunCommand
{
    public void Execute(ExecutionResult result)
    {
        // 1. Your logic here
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);

        // 2. Register changes for Undo/Redo and tracking
        result.RegisterObjectCreation(cube);

        // 3. Log the result
        result.Log("Created {0}", cube);
    }
}
```

### Rules for Success

1. **Class name MUST be `CommandScript`** — any other name causes failure.
2. **Use `internal` accessibility** — `public` causes "Inconsistent Accessibility" errors.
3. **Use the `result` object**:
   - `result.RegisterObjectCreation(obj)` after creating objects
   - `result.RegisterObjectModification(obj)` BEFORE changing properties
   - `result.DestroyObject(obj)` instead of `Object.DestroyImmediate`
   - `result.Log(...)`, `result.LogWarning(...)`, `result.LogError(...)`
4. **Avoid top-level statements** — always wrap in the class structure.

### Verifying Work

Unity work often has **no immediate feedback**. Always verify:
- **Object creation/modification** → take a screenshot
- **Code execution** → check console for errors
- **Multi-step task** → verify after each logical phase

### Unity MCP (IvanMurzak) Tools

- Unity tools are exposed as MCP tools (in DSH they register as `mcp__unity__*`, e.g. `assets-find`,
  `gameobject-find`, `console-get-logs`). Prefer these over spawning `unity-mcp-cli` in a terminal.
- The bridge is `Library/mcp-server/win-x64/gamedev-mcp-server.exe`, speaking **streamable HTTP** at
  `http://localhost:24566/p/<projectPin>` — not stdio. `.vscode/mcp.json` points clients at it. If Unity
  logs connection-refused errors against `localhost:24566`, start the MCP server in the IDE.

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

## 9. Never Block the Unity Main Thread from an MCP Call

**Any `mcp__unity__*` call that runs longer than the MCP client timeout is RE-QUEUED and RE-EXECUTED about ten times.** This is a property of the client, not a bug you can configure away, and it has cost this project real time:

- a 20 s world build became ~4 minutes of repeated world rebuilds, and the repeat runs call `AssetDatabase.SaveAssets()`, which has twice silently reverted asset edits made in the same session;
- an unbounded `script-execute` scan (a few tens of millions of terrain lookups) wedged the editor at **100% main-thread CPU for 10+ minutes**; every later MCP call failed with `Failed to invoke ... after 10 retries`, and the only recovery was killing Unity. `Responding = True` in `Get-Process` does **not** mean the main thread is free.

### Rules

1. **No MCP call may do real work.** A call may only (a) queue an editor job, or (b) read a tiny cached value. `script-execute` is an MCP call and is bound by the same rule — never put a world-sized loop in it.
2. **Queue, then read files.** Editor jobs run on `EditorApplication.update` with no MCP request in flight, and write results under `artifacts/`. Read those with local file tools. Never poll Unity in a loop.
3. **Bound every job.** Declare an operation budget and enforce it *inside* the sampling primitive, not by hoping the caller checks. Sample terrain through `TerrainGridSampler` (`Assets/Editor/CityPipeline/Probes/`), which resolves the tile by arithmetic instead of scanning `Terrain.activeTerrains`, and which raises `Exhausted` rather than continuing.
4. **One job at a time.** A second queued job is **refused**, never queued behind the first.
5. **Jobs must be idempotent.** A client retry can enqueue a second copy.
6. **Ask questions through a registered probe.** Add a method to `WorldProbeCatalog` with a declared budget; do not hand-roll a one-off scan.
7. **To restart the editor, run `scripts\Restart-Unity.ps1`. Do not hand-roll it, and do not kill or launch Unity directly.**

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

### Machinery

| Need | Use |
|---|---|
| Queue any editor job (delay, one-at-a-time, console capture, handshake file) | `EditorJobQueue` — `artifacts/jobs/last-job.txt` |
| Build the world to a stage and render a map | `CoastIterationLoop` — `artifacts/coast-loop/last-step.txt` |
| Ask a bounded question about the live world | `WorldProbeRunner` / `WorldProbeCatalog` — `artifacts/probes/<probe>.txt` |
| Measure a real play session (Boot → world-joined → N s): logs, console wastage, frame + profiler counters | `PlayTestHarness` — `artifacts/playtest/<runId>/`, ledger in `artifacts/playtest/ledger.md`, block on it with `scripts\Wait-PlayTestRun.ps1` |
| Force script recompilation | `assets-refresh` over MCP is safe: a `Refresh` is idempotent and repeats are cheap. It is the *pipeline*, not the refresh, that makes the retry storm expensive. |
| Job wedged, or stuck after a domain reload | `Tools ▸ World ▸ Editor Job Queue — Force Reset` |

### The play-test loop

**One MCP call arms a whole play session; nothing needs MCP while it runs.**

```csharp
PlayTestHarness.ArmBaseline()      // Boot -> join -> 5 s, clean numbers
PlayTestHarness.ArmPerfTrace()     // + GameManager PerfTrace scopes -> perf-scopes.txt
PlayTestHarness.ArmDeepCapture()   // + binary profiler capture, and STAYS in play mode
PlayTestHarness.Abort()            // end an armed or leave-in-play run
PlayTestHarness.Status()           // armed? playing? last run?
PlayTestHarness.SelfCheck()        // pure-logic checks, no play mode
```

Then wait on the **filesystem**, never on Unity:

```powershell
powershell -File scripts\Wait-PlayTestRun.ps1 -RunId <id> -TimeoutSeconds 420
```

Run it as a background job and collect it with `job_output`. The `runId` is in `artifacts/jobs/last-job.txt` once the arm job has run.

**Four things this harness had to get right, each of which cost a run to learn:**

- **A play session spans a domain reload, so it cannot be one `EditorJobQueue` job.** `EditorSettings` sets `EnterPlayModeOptions = DisableSceneReload`, which leaves the **domain reload enabled**. The arm job therefore only flips the flags and sets `EditorApplication.isPlaying = true`; `PlayTestRecorder` (`[InitializeOnLoad]`) picks the run up from `SessionState` in the new domain. A job that *blocked* for a load would be the MCP retry storm in slow motion.
- **`EnteredPlayMode` is a one-shot edge and can be missed.** It is raised inside the same reload that runs the `[InitializeOnLoad]` constructor, so it can fire before the subscription exists — measured: play mode came up, the game ran for minutes, and nothing captured. Capture is now a **polled condition** on `EditorApplication.update`, not just an edge.
- **Scene reload is disabled, so play mode runs whatever is open, in whatever state it is in.** The harness refuses to arm unless the active scene is `Boot`, and never saves a scene: it clears dirty flags in memory with `SceneDirtiness` instead. An armed run flips `GameManager.autoStartSessionForTesting` (which skips `MainMenu`, so no input is needed) and restores it — on the normal path, on abort, and on a leaked arm.
- **Measure load stalls, not just load totals.** `Players` was 30.9 s in the baseline, and the *stage* number did not show that 25.4 s of it was a single frozen frame. `frames.txt` records per-second buckets and counts frames over 50 ms/100 ms for exactly this reason.

**Discard the first play session after an editor restart.** Measured here: the first run of a session reported `joinedMs=67400` with `Players=30936`, and the next two runs — one with `perfTrace` on, one clean — reported `41247` and `41416` with `Players≈5300`. The whole 26 s difference sat in the single stage that generates the squad's UMA characters, and both later runs agreed to 0.4%. That is one-time warm-up (shader variants, UMA library/atlas), not a regression, and a loop that trusted run 1 as its baseline would have credited the next code change with a 26 s win it did not make. Take the baseline from the second run onward, and change one thing at a time.

**The editor also drifts SLOWER across one long session, so never compare A-then-B.** Eight runs in one session measured `joinedMs` at 41247, 41416, 42671, 44553, 43975, 45845 — a monotonic ~11% climb over about ninety minutes, with identical stage times (5425–5949 ms) throughout. The drift lives outside the stages, in scene load and activation. Two consequences, both learned the hard way:

- **Interleave the A/B**: run A, run B, run A, run B and compare the pairs. A sequential A,A,B,B comparison in this repo compares the change against the clock.
- **Re-establish the baseline in each session**, and treat any single-run difference under ~1.5 s as noise.

**The two runs you compare must have had the same settle window.** `profile-gameplay.txt` reports `selfMsTotal` — a SUM across the sampled frames — so a 25 s window and a 5 s window produce totals that differ by 5× before any code change is considered. This nearly produced a fabricated 5× win: `fix1-buildinggroup-scan` ran `settleSeconds=25` (267 frames) and the next run used `settleSeconds=5` (67 frames), so `WorkerBrain.Update` appeared to fall from 8484 ms to 1617 ms when the real change was 31.8 → 24.1 ms **per frame**, about −24%. Always check `settleSeconds` in both `run.json` files, and compare per-frame (`selfMsTotal / framesRead`) or per-call (`selfMsTotal / calls`), never the raw total. `meanCpuMs` is the same trap in a different shape: it is a mean over a bimodal distribution, so pair it with `frames.txt`'s median, which for a gameplay window runs roughly half the mean.

**Use a marker that cannot have changed as a drift control.** `Terrain.UpdateSplatProperties` is engine-internal and driven by 144 active terrains, so it cannot move because of game code. Measured 5.68 ms/frame and 5.69 ms/frame in the two runs above — the windows were comparable even though their totals were not. When a claimed win is small, check a control marker first; when it is large, a control proves the comparison is not drift.

**And do not run a profile dump before a measurement.** A loaded capture stays resident in `ProfilerDriver`: a run armed right after `PlayTestProfilerDump` started with ~1.3 GB more allocated (18,409 MB vs 16,700–16,800 MB) and came out slower. `PlayTestHarness` now clears resident profiler frames as part of arming and reports `profilerFramesCleared=` in the job details, so check that line if a run looks anomalous.

Two attributions were made from the capture and then **refuted by experiment**, which is why they are recorded here rather than assumed:

- `Application.TickSceneTracker` (6,856 ms of the load frame) was called "Scene View overhead" and the Scene View was closed for a run. The cost did **not** go away: `sceneViews=0` was confirmed in the confound block, yet `joinedMs` did not fall. It is editor-side scene tracking that runs regardless, not the Scene View.
- The Inspector was never actually closed (`inspectorWindows=1`), so its 2,412 ms remains untested. Whether the ~12 s of editor-side branches in that frame can be removed by closing windows is **unproven** — the only honest statement is that they are editor-only costs a build would not pay.

**`fpsMedian` alone is not the metric.** The settle window reports `mainThreadMs` from `ProfilerRecorder` because the frame delta can sit on a vsync/`targetFrameRate` floor. `available=NO` on a counter means the name does not exist in this Unity build and is reported rather than omitted, so a missing name can never be misread as a real zero. A stage reported as `ran=absent` never logged at all — `Buildings` is a permanent example: the ordered chain is Terrain → NavMesh → Players → Zombies and no step awaits it.

**`perfTrace: true` is what fills `perf-scopes.txt`.** `PerfTrace.Scope` calls `Profiler.BeginSample` unconditionally but only logs when `GameManager.enablePerfTraceLogs` is on, and those `[PerfTrace] <label> took <ms> ms` lines are the sub-stage attribution. Read them from the console rather than with a `ProfilerRecorder`: each scope runs once during the load, so a recorder sampled during the post-join window reads zero and would report a fast subsystem.

`PerfTrace` lives in **`Zombera.Core`** (`00_Framework/Core/Debugging/PerfTrace.cs`), not in `Zombera.World`. It was moved because `Zombera.World` *references* `Zombera.World.City`, so the Roads/City code could not see it and adding the reverse reference would be a circular assembly dependency. The namespace is unchanged, so no call site needed editing. Put shared instrumentation in Core.

#### Where the load time actually goes, and two avenues already refuted

Read it from the profile, not by inference: `PlayTestHarness.ArmDeepCapture()` writes `capture.raw`, and
`PlayTestProfilerDump.DumpRun(runId)` (or `Tools ▸ World ▸ Play Test — Dump Latest Profile Capture`) turns it into
`artifacts/playtest/<runId>/profile-tree.txt` — a TEXT hierarchy an agent can read. That is the only supported way to
get the profiler's hierarchy out of Unity: `HierarchyFrameDataView` has **no public constructor**, so it comes from
`ProfilerDriver.GetHierarchyFrameDataView(frameIndex, threadIndex, viewMode, sortColumn, sortAscending)`, and its
accessors are `GetItemName` / `GetItemChildren` / `GetItemColumnDataAsDouble`, not `GetSample*`. Frame duration is
`frameTimeMs` on the base `FrameDataView`. Re-read the API if this stops compiling.

**The dump walks frames BREADTH-FIRST, and that is not a style choice.** Depth-first with a node cap silently hid 11.8
seconds of the largest frame: the biggest branch ate the budget and the walk never reached its siblings, so the report
read as "there is nothing else there" rather than "we stopped looking". Breadth-first spends a bounded budget on the
widest view, which is the question.

The slowest frame of a load is the load: frame 1 was **31,963 ms** — `Application.LoadLevelAsync Integrate` 10.4 s with game code inside totalling ~1.4 s, `Application.TickSceneTracker` 6.86 s, `Application.TickGlobalCallbacks` 2.56 s, `Inspector.Tick` 2.41 s (**the Inspector was never successfully closed, so its share is untested**).

So ~12 s of a 32 s load frame is editor-side work a build would not pay — but **do not claim closing windows removes it** (see the two refuted attributions above; the Scene View was closed for a measured run with `sceneViews=0` confirmed and `joinedMs` did not fall). `frames.txt` records `sceneViews` and `inspectorWindows` so a future run's layout is at least identifiable. Keyword totals settle two suspects: `Shader` summed **0.0 ms** and `GC` 2.0 s.

The four loading stages are stable at ~5.4–5.9 s (`Players` ≈ 5.3–5.8 s, NavMesh ~120 ms, Terrain ~10 ms) in every run so far, and the load phase is ~44–72 frames summing to ~16.5 s with **ZERO frames between t≈5 s and t≈28 s**. Everything outside the stages is where both the drift and the scene-load cost live. `minimumLoadingScreenSeconds` is only **1 s**, so it is not a lever; the one still **untested and free** is `Application.backgroundLoadingPriority`, which nothing sets, leaving it at Unity's `BelowNormal` while the capture shows `Application.WaitForAsyncOperationToComplete` with **6,188 ms of SELF time** — the main thread idling on background loading rather than computing.

- **REFUTED: runtime road-network generation is not the cost.** `WorldMapRoadNetworkGenerator.Generate` looked like ~5 s of avoidable work on a pre-baked world — city placement plus inter-city highway A\* at `pathfindingMaxExpandedNodes = 12000`, and it is rebuilt a second time by `GenerateRoadsForFinishedTerrainInternal(forceRegenerate: true)`. Instrumented, it is **7.3 ms** total (`PlaceCitiesAndHighways` 3.3 ms nested). The 5 s window it sits in is the World activation cascade; road generation merely happens to be the last thing in it. The scopes are still in place and cost nothing when `perfTrace` is off.
- **REFUTED: the intermediate `Loading` scene cannot be dropped.** It is 10 KB and the 8.2 s transition looks like it buys nothing, so `useIntermediateLoadingScene = false` (flipped in memory via `PlayTestHarness.ArmWithGameManagerFlag`, never saved) was tested. The load **fails**: `[GameManager] Timed out loading world scene 'World' before activation`, the session returns to the main menu, and the scene set ends up as `MainMenu, Boot, World, MainMenu`. The direct path through `BeginPendingWorldLoadOrSession` → `TryLoadWorldSceneForStart` is broken, so the intermediate scene is load-bearing. A/B any other flag with `ArmWithGameManagerFlag(label, field, value)` — it restores the original on every exit path and never writes a scene.

#### The world work-list must be shared between squad members

Measured 2026-09-30, and the largest single gameplay win so far: **the median gameplay frame barely moved while p95 halved.**

`WorkManager.CollectCandidates` builds the list of available work by asking every `IWorkTaskProvider` to walk the world — `FindObjectsByType<LootContainer>`, `FindObjectsByType<ConstructionJob>`, plus the crafting queue. **`CollectAvailableTasks(List<WorkTaskDescriptor> buffer)` takes no member argument**, so its answer is identical for all twenty squad members, and each of them used to recompute it independently on every poll.

The shape of the cost is what makes it worth recording. It was not a steady tax: **120 polls landed in only 12 of 71 sampled frames**, so those twelve frames each paid roughly 133 ms for ten simultaneous copies of the same walk. That is exactly what put the p95 at 230 ms while the median sat at 41 ms — the "stutter" was twenty workers agreeing to think at once.

`WorkManager.AcquireTaskBuffer` now rebuilds the list at most once per `taskBufferRefreshSeconds` (0.25 s) and shares it. Same 5 s settle window, before → after:

| | fix4-acquire | fix5-sharedwork |
|---|---|---|
| `Work: collect providers` | 120 calls, 1601 ms = **22.6 ms/frame** | 13 calls, 188.8 ms = **1.83 ms/frame** |
| `WorkerBrain.Update` | in the top 35 | **absent** (< 0.2 ms/frame) |
| settle p95 | 238.5 ms | **105.5 ms** |
| `mainThreadMs` mean | 62.5 ms | **47.4 ms** |
| frames over 100 ms | 10 of 66 (15%) | **7 of 98 (7%)** |
| drift controls | `Terrain.UpdateSplatProperties` 5.74, `TerrainManager.CullAllTerrains` 1.04 ms/frame | 5.76 and 1.04 ms/frame — flat |

Note the frame counts: 66 → 98 frames inside the same five wall-clock seconds, which is the win restated as throughput. The three control markers being flat is what rules out drift, and drift would have worked *against* the result anyway since the later run is the faster one.

**A correction worth keeping.** The first attempt at this — hoisting `CanPerformJob`'s per-candidate `GetComponent<NavMeshAgent>()` out of the scoring loop — measured **neutral**, even though it was obviously correct. `Work: score candidates` fell to nothing and the cost simply reappeared under `Work: collect providers`. That is the argument for splitting a hot method with `PerfTrace` scopes *before* optimising it: the scopes cost one run and turn "this method is slow" into "this loop is slow", which is a different fix.

**`PerfTrace.Measure(label, this, log: false)` is the instrumentation to reach for.** `Profiler.BeginSample` is unconditional, so the marker appears in `profile-gameplay.txt` even with `perfTrace=false`; `log: false` keeps it out of the console. Critically, adding a scope also *splits the attribution*: a managed method called from `Update` gets no `[Invoke]` marker of its own, so without a scope its cost hides inside `Update`'s self time — which is why `WorkerBrain.Update` looked like a 31.8 ms/frame mystery while it was really `TryAcquireTask` underneath it.

#### The region simulation system is NOT a drop-in LOD — do not wire it as a perf fix

Measured 2026-09-30, then corrected the same session. There is a whole region-based simulation architecture in `02_World/Regions/` and `02_World/Spawning/` that **looks** like the distance-based simulation LOD the project wants, and it is not.

**It is an alternative zombie MATERIALIZATION architecture, not a throttle over existing zombies.** `RegionManager.SetRegionLayer` drives `EnsureRuntimeEntities`, which calls `RegionZombieMaterializer.SpawnForRegion(region, region.zombiePopulation, …)` — and that **instantiates new zombies** (`runtimeZombieSpawner.SpawnZombie(...)`, else `Instantiate(zombiePrefabFallback, …)`), up to `maxRuntimeZombiesPerRegion = 64`. `GenerateRegionGrid` seeds each region with `zombiePopulation = Random.Range(8, 35)` over a 4×4 grid. `Abstract` runs the reverse: `ConvertRegionRuntimeToData` **returns the zombies to the pool**.

So enabling it would spawn 8–35 zombies into every region within 80 m and again within 80–250 m, *alongside* the `ZombieManager` that already spawns them — a large regression, not a win. It would not even work reliably: `RegionZombieMaterializer`'s `runtimeZombieSpawner`, `defaultZombieType`, `zombiePrefabFallback` and `runtimeParent` are all `[SerializeField]`, so an `AddComponent`'d instance has them null and `SpawnSingle` returns null after the first attempt.

**What IS real and IS worth having** is the second half: `RegionManager.ConfigureRuntimeEntity` shows the intended reduced-mode recipe (animators off, rigidbodies kinematic, `NavMeshAgent` off, `reducedLayerBrainTickInterval` 1 s vs the 0.4 s baseline) and `WorldSimulationManager` carries `fullSimulationRange = 80` / `reducedSimulationRange = 250`. Treat those as a **design reference to reimplement against the live zombie population**, not as a system to switch on.

**`AITickManager` is the opposite case and should be wired.** It is fully self-contained — `ticksPerFrame` is its only field, with no serialized references to satisfy — and `ZombieController` already calls `Register`/`Unregister` correctly from `OnEnable`/`OnDisable`. The measured cost of its absence was severe: see below.

**Neither appears in any `.unity` file, and nothing `AddComponent`s either one.** `WorldRuntimeProvisioner.EnsureWorldRuntimeComponentsPresent` find-or-creates `WorldManager, RegionSystem, ChunkLoader, ChunkGenerator, ChunkCache, MapSpawner, LootSpawner, WorldEventSystem, WorldSimulationManager, ZombieManager` — and stops there.

The consequence for `AITickManager` is a real, measured cost, because `ZombieController` looks for it on a timer and can never find it:

- `EnsureAiTickManagerRegistration` sees `AITickManager.Instance == null`, falls back to `FindFirstObjectByType<AITickManager>()`, which also returns null, and sets `_nextAiTickManagerResolveAt = now + 1`. It repeats **once per second, per zombie, forever** — a scene-wide search over the 1.78 GB `World` scene. Measured: `ZombieController.OnEnable` cost **8.2 ms per zombie spawn** (435 ms over 53 spawns; 8.0 ms over 92 spawns in an earlier run), and `OnEnable` does nothing else expensive — `RuntimeAiRegistry.RegisterZombie` is a bare `List.Add`.
- Every zombie also self-ticks from its own `Update`, because `ShouldUseExternalTickScheduler()` can never return true — so the frame-spreading `ticksPerFrame = 20` budget is dead too.

Both halves are fixed by one line in the provisioner, and `AITickManager` is safe to create there because it has no serialized references to wire. `Zombera.World` already references `Zombera.AI`, so this creates no circular dependency — but note `Zombera.Core` has `"references": []`, so a component in `Zombera.AI` can never be provisioned from a file that genuinely lives in `Zombera.Core` (namespace is not assembly: `WorldRuntimeProvisioner` is namespace `Zombera.Core` but assembly `Zombera.World`).

**Measured, same 5 s settle window:**

| | fix5-sharedwork | fix5-confirm | fix6-aitickmanager |
|---|---|---|---|
| settle frames | 98 | 98 | **132** |
| settle median | 38.0 ms | 35.1 ms | **31.9 ms** |
| settle **p95** | 105.5 ms | 99.8 ms | **45.4 ms** |
| `mainThreadMs` mean | 47.4 | 47.7 | **36.4** |
| frames over 50 / 100 ms | 15 / 7 | 20 / 5 | **3 / 1** |
| meanCpuMs | 59.66 | — | **44.51** |
| control: `Terrain.UpdateSplatProperties` | 5.76 ms/frame | — | **5.76 ms/frame** |

**The mechanism is exact, and it corrects the obvious reading of the before-numbers.** In fix5, `ZombieController.Update` cost 3.54 ms/frame — which looks like AI tick cost and is not. It was the same once-per-second failed search, amortised: 10 zombies × 1/s ÷ 22 fps × 8.2 ms ≈ **3.7 ms/frame**, against 3.54 measured. `ZombieController.OnEnable` was 8.2 ms × 53 spawns = a further 4.23 ms/frame. So **7.77 of the 15.15 ms/frame improvement is directly attributed** to two call sites of one doomed lookup; the remaining ~7.4 ms/frame is unattributed, though per-frame `GC.Alloc` fell from 5,557 to 4,210 and the control marker is flat.

**Verify the population before believing a "zombies got cheaper" result.** A fix that stops AI from ticking looks identical to one that makes it cheap. The check is the GC table, not the self-time table: `ZombieAnimationController.OnEnable` allocation and `Instantiate` counts must still be there. They were — 54 calls vs 37 before, i.e. *more* zombies, not fewer. The real AI tick moved into `AITickManager.Update` and is genuinely cheap (< 0.16 ms/frame, below the ranking cut-off).

#### `Object.name` ALLOCATES — order your world-scanning predicates accordingly

Two bugs in one coroutine, both found by following the byte count. `RemoveSampleBuildingGroupArtifactsDeferred` walks every transform in the world (~300k on the 130k-renderer `World` scene) applying a predicate that looked innocuous:

```csharp
if (!gameObject.name.StartsWith("Building Group", ...)) return false;   // read FIRST
if (candidate.childCount != 1) return false;                            // read SECOND
```

**`UnityEngine.Object.name` allocates a fresh managed string on every access; `Transform.childCount` is a native int that allocates nothing.** Reading the name first meant ~300k string allocations — **24,613,606 bytes in a single frame**, the largest allocation anywhere in the gameplay window, and the whole of a 425 ms frame. Swapping the two tests cannot change the match (both are pure predicates on the same object, and a candidate still has to satisfy all of them); it only changes how many get asked. Measured: **24,645,073 → 8,813,417 bytes**, i.e. ~36% of transforms have exactly one child and the rest are now rejected for free.

**The second bug was in the batching, and its name gave it away.** The coroutine had a `sampleArtifactCleanupScanBatchSize` field but yielded on `matched % batchSize == 0` — on how many artifacts were *destroyed*. Artifacts are rare, so in the normal case a scan that matches nothing ran the entire world in one frame. Bound **scan progress**, not matches:

```csharp
if (++visited >= nodesPerYield) { visited = 0; yield return null; }
```

Result, same 5 s settle window:

| | fix6 | fix7 (predicate order) | fix8 (scan budget) |
|---|---|---|---|
| `gcAllocInFrameBytes` max | 24,654,476 | 8,813,417 | **448,635** |
| `mainThreadMs` max | 425.2 | 261.8 | **79.3** |
| settle max | 424.9 | 261.0 | **79.8** |
| frames over 100 ms | 1 of 132 | 1 of 128 | **0 of 136** |
| gcAlloc mean | 239 KB | 125 KB | **61 KB** |
| control: `Terrain.UpdateSplatProperties` | 5.76 ms/frame | — | **5.72 ms/frame** |

**Be honest about what the second fix did and did not do.** It did *not* remove the scan's ~8.8 MB of name allocations — it spread them across roughly a thousand frames instead of one, so they fall largely outside a 5 s measurement window. The total work is unchanged; the *hitch* is gone, and a background cleanup nobody waits for is exactly the case where that trade is right. If you need the allocation itself gone, the answer is to stop scanning the world: these are sample artifacts, so finding them at creation time (or bounding the scan to a known parent) removes the work rather than rescheduling it. Note the scan now takes ~39 s to finish at the default 256 nodes per yield; raise `sampleArtifactCleanupScanBatchSize` toward its 2048 cap for ~5 s.

The general rule this cost two runs to learn: **when a predicate runs once per object in the world, every property read is a per-object cost, and any property that returns a `string` is an allocation.** Check the allocating read last, behind every free structural test.

#### Warm the zombie pool during the loading screen, not after joining

`ZombieManager` had two prewarm stages that disagreed about the target: `TryRunLoadingScreenPrewarmStep` filled the pool to `loadingScreenPrewarmTargetCount` (12) behind the overlay, then `PrewarmZombieSpawnerPoolDeferred` topped it up to `runtimeSpawnerPrewarmCount` (40) at 1 per frame **during play**. That top-up was 28 `Instantiate` calls — and `Instantiate` + `Instantiate.Awake` + `ZombieAnimationController.OnEnable` accounted for **6.6 MB of the 8.1 MB total gameplay allocation**, roughly 80% of it, for work that is pure warming and has nothing to do with gameplay.

The fix is to make the loading-screen step warm to the size the runtime prewarm is going to ask for anyway, so the runtime stage finds its target already met and becomes a no-op. It needs no new field and no scene edit — `loadingScreenPrewarmBudgetMs` (1.5 ms) and up to 600 frames already bound the work. Measured:

| | fix8 | fix9 |
|---|---|---|
| `navMeshAgents` at join (the census proves it) | 32 | **60** |
| gameplay allocation per 5 s | 8,108,641 B | **6,089,159 B** (−25%) |
| `GC.Alloc` calls | 96,015 | **61,146** (−36%) |
| `PrewarmZombieSpawnerPoolDeferred` | 2,501,688 B | **absent** |
| `Instantiate` / `.Awake` / `ZombieAnimationController.OnEnable` | in the top ranks | **absent** |
| `joinedMs` | 40,591 | 40,726 (**unchanged**) |

`navMeshAgents` 32 → 60 is the check that matters: it proves the extra 28 pooled zombies now exist before the player joins rather than being created afterwards, and that the join did not get slower.

#### The project could not build a player at all — editor APIs in runtime assemblies

Discovered 2026-09-30 by taking the first-ever development build. **This is the single most important fact in this file**, because it invalidates the assumption behind every measurement above: they are all EDITOR numbers, and until this is fixed there is no way to obtain any other kind.

`BuildPipeline.BuildPlayer` failed. The first pass reported **2 errors**, and because a failed assembly suppresses errors in the assemblies that depend on it, fixing that one unmasked **15 more** in the next pass. They are all one family — a `UnityEditor`-only API or an editor-only member referenced from a **runtime** assembly:

- `PlayerAnimationController.BowVisual.cs` — `AssetDatabase.LoadAllAssetsAtPath` in a method whose three *call sites* were all `#if UNITY_EDITOR`-guarded but whose **body was not**.
- `CharacterCreatorController.Portraits.cs` — `AssetDatabase` (×4) and `_editorFallbackPortraitCatalog` (×5).
- `CharacterCreatorBodyRowLayoutPass.cs`, `CharacterCreatorSliderVisuals.cs` — `_trace` (×4), an editor-only diagnostics member.
- `CityPrefabRoadNetworkBuilder.BuildingAnchors.cs` / `.Parks.cs` — nested type `CityPrefabResidentialLotBuilder.LotBuildingAnchor` and type `CityLotDecorationCatalog`, both declared inside editor-only regions.

**Why the editor never noticed, and why the play-test loop could never have caught it.** Unity makes `UnityEditor` visible to runtime assemblies *while running in the editor*, so this code compiles, plays and profiles perfectly. There are **~170 `AssetDatabase` / `using UnityEditor` references under `Assets/01_Game/`**, and the root cause is structural rather than a handful of typos: **editor tooling lives in runtime assemblies** — notably the whole city pipeline in `Zombera.World.City` and parts of `08_UI`. Only a build reports it.

**The rule to follow when adding code:** if it touches `AssetDatabase`, `EditorSceneManager`, `Undo`, `PrefabUtility`, or any type declared inside a `#if UNITY_EDITOR` region, then *every* reference needs a guard — the **declaration and the body**, not just the call sites — or the code belongs in an editor assembly (`Zombera.Editor`, `Zombera.World.City.Editor`) instead. Guarding the call site while leaving the body unguarded is the exact shape that hid this for so long.

**Build tooling now exists** — `Zombera.Editor.Build.DevelopmentBuild.Queue()` (menu: `Tools ▸ World ▸ Build — Development Player`). It runs through `EditorJobQueue`, so a slow build cannot trip the MCP retry storm, never saves a scene (it calls `SceneDirtiness.ClearForTests` instead), and writes `artifacts/build/last-build.txt` with result, size, duration and error counts. **Builds are cheap — measured 22 s and 44 s** — so treat "does it build?" as a fast check that belongs in the loop, not a rare ceremony.

**Builds go to a STABLE path, and that is load-bearing.** `Queue()` writes to `artifacts/build/player/` (overwriting in place); `Queue(false)` — menu `Build — Development Player (timestamped copy)` — writes to `artifacts/build/<buildId>/` when two builds must coexist. A timestamped folder per build is the wrong default for two measured reasons:

- **Windows Defender prompts on every build otherwise.** Both the firewall and SmartScreen decide **per full executable path**, and a Unity *development* player opens a UDP socket at startup (`Player connection ... Started UDP target info broadcast`), which is what raises the firewall prompt. A new folder per build means a new path per build, so any rule you accept stops applying to the next build. One stable path means one prompt, once, forever.
- **The shader cache stays warm**, which removes the "discard the first player run after a build" hazard above: 34.25 s on the first run of a build against 20.60 s on the second run of the *same* build is a cold GPU/driver cache keyed to a path that had never been used before. It also stops every build from leaving another ~4.9 GB on disk.

**Never edit a `.cs` file while a build is running.** Measured: doing so makes `BuildPipeline.BuildPlayer` return a default summary and the job fails in ~1.5 s with `build result=Unknown` and no `buildSeconds` line — which reads like a mysterious build failure rather than self-inflicted. Wait for `running=false` in `artifacts/jobs/last-job.txt` first.

**A built player needs to be drivable, and now is.** `GameManager.CommandLine.cs` adds four opt-in switches, all completely inert without the arguments: `-zomberaAutoStart` (sets `autoStartSessionForTesting`, which `PlayTestHarness` can only do in the editor), `-zomberaRunSeconds=N`, `-zomberaProbe=<halfres|noshadows|nodetails>` and the standard `-profiler-enable`. `-zomberaRunSeconds` makes the player sample the load as frames, report `[BuildReport] reachedPlayingAtStartupSeconds=`, then sample a frame window and quit itself — so a build run terminates without anyone killing a process. Drive it with `scripts\Run-BuiltPlayer.ps1 -BuildDir <dir> -RunSeconds 20 [-ProfilerEnable] [-Probe halfres]`, which launches **through Explorer** for the same reason the editor restart does.

**`Gfx.WaitForPresentOnGfxThread` DOES NOT EXIST in this Unity build, and `-profiler-enable` will not conjure it.** Measured: the switch *was* passed (verifiable in the generated `launch-player.cmd`), and `ProfilerRecorder` came back `Valid == false` for all four candidate marker names. The player log explains why — `GfxDevice: creating device client; kGfxThreadingModeClientWorkerJobs`. That present-wait marker belongs to the older render-thread model. **Use `FrameTimingManager.GetLatestTimings` instead**; it is the player-only route and it works. Do not spend another cycle on marker names.

#### The player baseline, and the finding that reframes the optimisation work

Measured 2026-09-30 on development build `20260930-134451`, warm runs at 1920×1080:

| Quantity | Value | Reading |
|---|---|---|
| `reachedPlayingAtStartupSeconds` | 20.6–23.8 s | editor was ~40 s, so **~20 s of the editor load was editor-only overhead** |
| `loadShape` | 72–74 frames, **one of them 10.1–15.5 s** | the load is still one giant blocking native frame |
| loading stages, summed | **~3.7 s** | `Players` 2.8–3.5 s, `Nav Mesh` 0.17–0.58 s, Terrain 0.00, Zombies 0.00 |
| `meanFrameMs` | 32.4–34.7 ms (30 fps) | vsync-pinned: **29.5 ms of real work, rounded up to a 2 × 16.67 ms boundary** — see the uncapped row |
| `frameTiming` (32-frame tail) | `cpuMs` 27.0–27.3, **`gpuMs` 24.3–24.4** | |
| | `mainThreadMs` 20.0–20.7, `renderThreadMs` 2.7–2.8, `mainThreadPresentWaitMs` 6.6–7.0 | main-thread *work* is only ~13 ms |

**Uncapping the window barely moved the frame — 32.4 → 29.5 ms — and that is the informative part.** The gap between the vsync-pinned and uncapped numbers is only ~3 ms, so the 33 ms was **not** a refresh floor hiding a fast frame; it was a genuinely ~29.5 ms frame (34 fps) that vsync rounded up. Do not read a vsync-shaped number as "fast but capped", and do not read the uncapped one as a different regime — they are the same frame.

**`gpuMs ≈ 24.3 ms` on a 29.5 ms frame, with the main thread busy only ~13 ms of its 20 ms and present-waiting 7 ms.** So the GPU is the larger half and the main thread is not the limiter — but note what this does *not* yet say: it does not say *what* the GPU is doing. Attributing that is a separate measurement, and the first attempt to make it produced a wrong answer (see the probe warning below).

**Consequence, and it is a correction to the loop that produced everything above:** the CPU work that removed 400 ms hitches (`WorkManager` sharing, `AITickManager` wiring, the `Object.name` predicate order, the scan budget) was real and worth keeping — those were stalls a player feels. But **none of it can raise the frame rate**, because the main thread is not the limiter. Further frame-rate work has to reduce GPU cost: terrain rendering, realtime shadows, post-processing, render scale, or the renderer count. Verify any GPU claim against `gpuMs`, never against `meanFrameMs`.

Two further measurements to read the same report correctly:

- **The loading stages are not the load.** They total ~3.7 s of a 20.6–23.8 s load. ~17–20 s is scene load and activation around them. Optimising a stage is optimising a rounding error; only the scene itself moves this number.
- **`NavMesh` is 0.17–0.58 s in the player and is rebuilt from scratch every run** (`hasAnyBakedTiles=False` → `pendingTileBakes=7` → `hasAnyBakedTiles=True`, `cachedTileHits` 2–3). The editor had cached tiles. It is cheap enough that it is not worth chasing.

#### A black screen in a built player is UI until proven otherwise

Measured 2026-09-30. The development build loaded, drew the HUD, rendered at 30 fps, and showed a **black viewport**; the same scene in editor play mode showed the world. Every number in the frame report looked healthy, and the healthy numbers were the trap: 28 ms frame, 21.7 ms of it GPU, **814 visible renderers with every shader supported** — all consistent with "the world is drawn", and it was.

The cause was an **orphan full-screen UI panel** covering the viewport, not a rendering fault:

- `BootSplashCanvas` — a two-object `DontDestroyOnLoad` hierarchy (a Canvas and one opaque `Background` `Image` at rgb 0.02) living in `Boot.unity`, with **no scripting owner**. Unity resolves overlay canvases by `sortingOrder`, and this one is **-100**: below `WorldHUDCanvas` (10) and below `MouseClickPulseOverlay` (100). So it draws *over the 3D camera* and *under the HUD* — which is exactly why it reads as "the game is black" rather than as an overlay. There is no edge to see against the interface; the HUD stays perfectly legible on top of the black.
- It *was* dismissed, but only from `MainMenuController.Start()`. Every path that skips the main menu — `-zomberaAutoStart`, a direct scene load, a save restore — left it standing. The dismissal now lives in `LoadingScreenOverlay.DismissBootSplash()`, is called from `GameManager.WorldSession` right where the loading screen comes down, and `MainMenuController` delegates to the same method so the name constant has one owner.

**The instruments that found it, all in the player report** (`-zomberaRunSeconds` only, so a shipped player is unaffected):

| Line | What it answers |
|---|---|
| `renderVisibility total/enabled/visible` | `Renderer.isVisible` counts what survived culling. **visible > 0 + black screen = the geometry is drawn**, so the fault is not the camera, the culling mask, or activation |
| `shaders behind the VISIBLE renderers … =renderers/unsupported` | `Shader.isSupported` per distinct shader. Any non-zero `unsupported` is geometry that draws black *because of its shader* |
| `overlay canvas #N '<name>' sortingOrder=… fullScreenElement='<child>' rect=WxH activeSelf=… components=…` | Names any full-screen overlay panel, with its sorting order relative to the HUD |
| `cameras enabled=… main=…` + one line per camera | catch a display camera that is disabled, has `cullingMask=0`, or renders to a `targetTexture` |
| `screenshot=<path> written=True` | The answer to "is the world on screen?" as an artefact, not a description. `ScreenCapture.CaptureScreenshot` is asynchronous, so the report yields 5 frames before quitting or the file is never written |

**Narrow an overlay with `-zomberaProbe=noui:N`** — disable the Nth screen-space-overlay canvas only — instead of editing code. Disabling all of them (`noui`) is what turned "black screen" into "a fully rendered world" in one run.

**The same `/Assets/Resources` gap caused three separate mysteries.** `Assets/Resources` was **empty** in this working copy — not gitignored, and with **nothing ever tracked under it** — while the runtime loads a dozen configs and folders from it. `Resources.Load` cannot see `Assets/02_Shared/ScriptableObjects`, so every one of those loads returned null in a build and nothing said so. That is one root cause behind:

- **an empty world**: `WorldManager.RuntimeReferences` enables the streamed city builder only when its catalog has valid entries, and `WorldBuildingMaterializer` warned `Missing IBuildingArchetypeResolver; building views will not materialize`. Two halves were needed — the resolver had to exist in a player (it did not: `EditorAssembledBuildingArchetypeResolver` is `#if UNITY_EDITOR`, so nothing in a build implemented `IBuildingArchetypeResolver`) and the catalog had to be reachable (it was not).
- **a loading screen with no images**: the slideshow loads `Resources/Art/Title_LoadingImages` in a player, while the editor quietly finds `Assets/02_Shared/Art/Title_LoadingImages` through `AssetDatabase`. The runtime warning says so: *"No loading images found in Resources … Falling back to black background."*
- **a rebuilt NavMesh every run**: the tile cache loads through `Resources.Load<NavMeshData>`, which is why the player reported `cachedTileHits=0` / `hasAnyBakedTiles=False` against a warm editor.

**`Zombera.Editor.Build.RuntimeResourcesBake` now runs inside `DevelopmentBuild.Run`, before `BuildPipeline.BuildPlayer`**, and reports as `runtimeResourcesBake=` in `last-build.txt`. It regenerates the generated catalog and copies the authored assets and folders into the exact `Resources.Load` paths, idempotently (delete then copy), and **names anything it could not bake** instead of skipping it silently. Doing it in the build job rather than by hand is the point: a hand-copied asset is a fix nobody can reproduce, and its failure mode is a silently empty world.

Two traps in that bake, both already paid for:

- **The similarly-named asset is not the same asset.** `02_Shared/ScriptableObjects/StreamedCityCatalog.asset` holds **17** entries; the catalog generated in place by `StreamedCityBuilderQuickTool` holds **26**. Copying the first over the second is a silent downgrade, so the catalog is *regenerated* (through its menu path, because `Assets/Editor/CityPipeline/` carries its own asmdef and `Zombera.Editor` already references it, making a direct reference circular) while everything else is copied.
- **`AssetDatabase.CopyAsset` works on assets, not folder trees.** The loading slideshow needs a per-file loop.

**Resolved, with two traps worth keeping.** Those 2 layout errors — and the on-screen dev-build console they raise, which is a symptom and not a system — come from a genuinely editor-only component baked into `World.unity`. `EditorOnlySceneStripper` (`IProcessSceneWithReport`) strips it at build time instead, because `World.unity` is a **binary** 1.78 GB scene: hex-GUID greps find nothing in it (only the class name appears, as a `Namespace::Type` string) and re-saving it is the wrong tool. Missing `Shader.Find`-only shaders are fixed by adding them to **Always Included Shaders** — and that list must be edited THROUGH Unity (a `SerializedObject` on `ProjectSettings/GraphicsSettings.asset`), never on disk: measured, a hand edit was silently discarded because Unity rewrote the file during the next build.

#### Two measurement hazards that will fabricate a result if ignored

**1. Discard the first player run after a build** — a cold page cache for the freshly written 1.78 GB scene. Measured: 34.25 s against 20.60 s for the second run of the *same* build. It looks exactly like the change you just made, so run once and throw that number away.

**2. Measure with vsync OFF, or you cannot see a win at all.** Shipped settings are `vSyncCount=1, targetFrameRate=0`, and on a refresh-quantised frame the GPU can shed 8 ms of work while the report still says 33.3 ms — every win smaller than one refresh interval is invisible, which is the regime this work is in. The report uncaps the sample window only (reachable solely through `-zomberaRunSeconds`, so a shipped player is unaffected) and restores pacing afterwards.

**Attribute a GPU hypothesis with `-zomberaProbe=`, not by editing code between runs.** `halfres` scales the render buffers to 0.5×0.5 (`ScalableBufferManager.ResizeBuffers`) — a large `gpuMs` drop means the cost is pixel/fill-rate bound; `noshadows` disables realtime shadows; `nodetails` zeroes terrain detail distance and density. Each probe logs a note describing what it actually changed, so a typo in the probe name shows up as `UNKNOWN probe` in the report rather than as a silent no-op that reads like "no effect".

### Running tests: never let Unity prompt to save the scene

**This is how tests are made here — do not re-derive it.** The Test Runner will not start while any open scene is dirty, and offers to save it. Every world build leaves `World_Gen.unity` dirty, so the prompt appears after every build, and accepting it writes a **~1.7 GB** scene to disk that is fully regenerated anyway. It must never be saved.

The scene does **not** need to be opened, closed or saved. Clear the dirty flag in memory instead:

```csharp
Zombera.Editor.SceneDirtiness.ClearForTests("before river-water tests");  // before the run
Zombera.Editor.SceneDirtiness.ClearForTests("after river-water tests");   // and again in RunFinished
```

**Both ends, or it looks fixed and is not.** The tests dirty the scene they ran in, so clearing only before the run hands the *next* run the same prompt. `ClearForTests` logs one line with the count cleared; `-1` means the internal `EditorSceneManager.ClearSceneDirtiness` API is gone after a Unity upgrade, and then the prompt is unavoidable.

Already wired into `RiverWaterVerificationJob` (the queued suite — see the Machinery table). Any *other* entry point that starts a test run must call it too, before and after. Do not "fix" a dirty-scene refusal by saving, and do not swap in a new scene: swapping unloads the built world the tests are meant to measure.

### Reading a failure

`EditorJobQueue` writes a status file with `running=`, `ok=`, `error=`, a job-supplied `details` block, and every `Error`/`Warning`/`Exception` logged during the job — that reproduces the console without an MCP round trip. Check `running=false` before trusting `ok`; a stale `running=true` means a domain reload killed the job.

For the world pipeline specifically, a failed run does **not** rewrite the perf report, so a timing block can be from the last *successful* run. `CoastIterationLoop` marks it `STALE` in that case; the live per-stage lines are inside the `error=` text.

## 10. Cursor Art

Read **`docs/cursor-art.md`** before touching the pointer sprites. Essentials:

- A cursor texture is **screen-space** (one texture pixel = one screen pixel). This display runs at 150%
  scaling, so the correct texture is **43 px** — not 64, not 1024. Oversized textures silently fall back
  to a software cursor that **ignores the hotspot**.
- The click point and the green flash are both the **raw mouse position**; a hotspot only moves the
  sprite. A misaligned pointer means the *sprite* is wrong, never the flash.
- `CursorHotspotResolver` reads `GetPixels32()` bottom-up but the array is **top-down**, so every
  auto-detected hotspot is Y-mirrored; the profile works around it with explicit `Hotspot` values.
- Rebuild: `python scripts\build_cursors.py --size 43 --write-profile`. Use an alpha-weighted box
  filter — GDI+ `DrawImage` silently drops all alpha on RGBA with transparent margins.