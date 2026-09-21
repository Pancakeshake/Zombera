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

- Unity tools are exposed as MCP tools (in DSH they register as `mcp__unity__*`, e.g. `assets-find`, `gameobject-find`, `console-get-logs`; the prefix is host-specific). Prefer these over spawning `unity-mcp-cli` in a terminal when verifying work.
- The bridge is `Library/mcp-server/win-x64/gamedev-mcp-server.exe`, speaking **streamable HTTP** at `http://localhost:24566/p/<projectPin>` — not stdio. `.vscode/mcp.json` points clients at it. If Unity logs show connection-refused errors against `localhost:24566`, start the MCP server in the IDE rather than changing code.

#### Bridge session drops (`Session not found`)

Tool calls fail with `Streamable HTTP error ... {"code":-32001,"message":"Session not found"}` whenever the client's cached session id is orphaned. That happens on **every Unity restart** (the plugin respawns the server with a new PID) and on **idle expiry** (server PID unchanged). The client never self-heals: the server answers a stale session with HTTP 200 + `-32001` instead of the spec's `404`, so `@modelcontextprotocol/sdk` never treats it as session expiry and never reconnects.

```powershell
pwsh -File scripts\Repair-UnityMcpBridge.ps1          # re-initialize the session
pwsh -File scripts\Repair-UnityMcpBridge.ps1 -Status  # diagnose only, writes nothing
```

Do not respond by editing game code or restarting Unity repeatedly — the *session* is stale, not the project. The script writes the DSH profile patch under `~/.dsh`, which is outside the repo, so a sandboxed agent needs write access there.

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
7. **Never kill or relaunch the Unity editor yourself.** Force-killing leaves `Temp/UnityLockfile` behind, and the surviving `Unity.Licensing.Client` keeps the global `Unity-LicenseClient-<user>` mutex, so every instance launched afterwards fails licensing and exits with code 1 after ~75 s *without writing `Editor.log`* — which looks like a project problem and is not. A direct `Unity.exe -projectPath` launch from a sandboxed shell also fails WMI (`Unable to retrieve BIOS serial number ... Access denied`). If the editor must restart, **ask the user to do it**. Recovery after any restart: run `scripts\Repair-UnityMcpBridge.ps1` to re-initialize the orphaned MCP session.

### Machinery

| Need | Use |
|---|---|
| Queue any editor job (delay, one-at-a-time, console capture, handshake file) | `EditorJobQueue` — `artifacts/jobs/last-job.txt` |
| Build the world to a stage and render a map | `CoastIterationLoop` — `artifacts/coast-loop/last-step.txt` |
| Ask a bounded question about the live world | `WorldProbeRunner` / `WorldProbeCatalog` — `artifacts/probes/<probe>.txt` |
| Force script recompilation | `assets-refresh` over MCP is safe: a `Refresh` is idempotent and repeats are cheap. It is the *pipeline*, not the refresh, that makes the retry storm expensive. |
| Job wedged, or stuck after a domain reload | `Tools ▸ World ▸ Editor Job Queue — Force Reset` |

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