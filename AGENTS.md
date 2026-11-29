# Zombera — AI Agent Instructions

**This file governs repo-wide architecture, complexity, C# style, and guardrails.** DSH, Claude Code (v2.1.277+), and VS Code Copilot read it directly. The only client-specific copies are `.cursor/rules/*.mdc`, and this file takes precedence.

## 1. Project Context

Unity (URP, C#) zombie survival game with RTS squads, procedural worlds on **Unity Terrain**, streaming NavMesh, base building, factions, and crafting.

**Terrain:** Use Unity Terrain for new work. Legacy or third-party MapMagic code may still exist.

### Tooling — CLI first, MCP as fallback

**Prefer the Unity and Blender CLIs.** They return machine-readable JSON, avoid MCP client re-queueing and timeouts (§9), and leave reproducible commands in the transcript. Use MCP when the CLI cannot do the job.

| Task | Prefer | Fall back to |
|---|---|---|
| Unity: run C#, edit a scene/asset, query editor state | `unity command <name>` (`eval`, `run_script`, `list`, `status`, …) | `mcp__unity__*` |
| Unity: a long job (build, world build, play test) | an `EditorJobQueue` job, then read `artifacts/` (§9 Machinery) | — |
| Blender: build, export, inspect, render | `blender --background --python <script>.py -- <args>` | `blender-mcp` (**GUI only**) |

Note `unity list` and `unity status` are **top-level CLI commands**, not `unity command` targets —
`unity command` runs one Editor-exposed command by name.

- **Unity CLI** — `unity` is at `%LOCALAPPDATA%\Unity\bin\unity.exe`, and on the user PATH for new
  terminals. Pass `--project-path A:\Zombera` whenever more than one Editor may be open. `unity list`
  enumerates the 160 built-in commands; the project's own live in
  `Assets/Editor/Pipeline/ZomberaPipelineCommands.cs`. Setup, traps and recipes:
  [`docs/unity-cli-setup.md`](docs/unity-cli-setup.md).
- **MCP is still the fallback for** the IvanMurzak Unity bridge (`mcp__unity__*`), Blender's live-GUI
  addon, and anything with no CLI equivalent. **If you fall back, say so in your reply** — a silent
  fallback hides which tool actually did the work.

### Blender — CLI, not MCP

Blender is driven **headlessly**. The MCP addon cannot do that at all.

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" `
  --background <file.blend> --python scripts\blender\<script>.py -- <args>
```

- **Blender is not on PATH** — use the full path above (5.1). Every existing caller does.
- **`--` separates Blender's own args from your script's.** Everything after it arrives via
  `sys.argv`; that is the convention every script in `scripts/blender/` uses.
- **MCP-driven Blender needs a running GUI.** `.vscode/mcp.json` registers `blender` via `uvx
  blender-mcp`, which drives a Blender-side addon whose command queue is drained by a Blender
  *timer* — so it cannot serve under `--background` at all. `scripts\BlenderMcp.ps1` records exactly
  that ("commands would never execute"). Use MCP **only** for work that genuinely needs the open GUI
  — viewport screenshots, interactive inspection. Anything reproducible belongs in a script.
  (That script targets `scripts/addons/blender_mcp.py`, which is **no longer in the repo** — treat the
  script as documentation of the constraint, and check it still runs before relying on it.)
- **Copy from what exists:** `build_fence_kit.py`, `build_wall_rail_kit.py`, `riprap_kit.py`,
  `terrain_tile_kit.py` (kits); `preview_*.py` (renders); `ScanFbxNodes.py`, `CompareRigs.py`,
  `CheckArmaturePose.py` (inspection); `PrepareUmaBody.py`, `ExportWeaponsToInbox.py`,
  `AddGarmentToBody.py` (UMA). 22 scripts live in `scripts/blender/` — read one before writing one.

### Retopologising + rigging a character — read the runbook first

`powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse` (~68 s, five stages). **Read
[`docs/zombie-retopo-pipeline.md`](docs/zombie-retopo-pipeline.md) first** — five findings each broke it *silently*
(Auto-Rig Pro limb mis-detection on a garment mesh, 0.01 armature object scale, armature imports posed not at rest,
one-sided auto-weighting → copy authored weights, ~72% black atlas → Stage 2b nearest-colour padding). Do not retarget
animations in Blender for a Unity-Humanoid target. Long Blender scripts quit by default unless `--keep-open`.
Full text: [`docs/agents/retopo-findings.md`](docs/agents/retopo-findings.md).

### Modular Character System & Garment Pipeline (Replaces UMA 2 — Read First)

**UMA 2 has been decommissioned** (archived to `A:\ZomberaTemp\UMA_Backup_PreRemoval\`; `0` `using UMA` directives or `UMA_Core` `.asmdef` refs remain — NEVER re-introduce UMA types). All players, NPCs, Character Creator previews, and Portrait Studio rigs run on Zombera's owned `ModularCharacterRig` (`Assets/01_Game/03_Characters/ModularRig/`), `ModularCharacterCatalog` (`Assets/Resources/ModularCharacterCatalog.asset`), and `Zombera/ModularCharacter` URP Lit shader (`MaterialPropertyBlock` driven `_BodyHideMask`, `_SeveredZoneMask`, `_BaseColor`, `_BloodAmount`, `_InfectedProgress`, `_Wetness`).

- **Base bodies:** `scripts/blender/ExportModularBaseBody.py` (read-only on `Master_with_UMA.blend`) → `Base_Male.fbx` / `Base_Female.fbx` (154-bone `Hips`-rooted Humanoid Avatar, 6 split body parts, 5 closed gore stumps, 10 BlendShapes, `UV2` sever zones, `UV3` body-hide zones) + `Base_*_Severed.fbx`.
- **Garments, hair & beards:** `scripts/blender/BatchConvertClothingToModular.py` → `Assets/02_Shared/Models/ModularCharacters/Garments/<Id>_{M,F}.fbx` + `catalog_manifest.json` → `Tools/Zombera/Modular Rig/M3: Import Full Garment Manifest` (`ModularGarmentManifestImporter`).
- **Key geometry rules ([`docs/agents/garment-export-findings.md`](docs/agents/garment-export-findings.md)):** solve `0°`/`180°` yaw directly from skinned vertex groups vs `ref_body` (det `+1`, never bare yaw), guard against Female `Hips_Female` `+1.784 m` armature offset on centered meshes, verify master at rest (`moved>1mm=0`), normalize weights to `1.000`, and keep open-front jackets on `Back | UpperArms | Forearms` (not hiding `Chest`).
- **Save / co-op compatibility:** `CharacterAppearanceProfile` JSON schema is unchanged; `AppearanceProfileService` applies/captures synchronously and swaps gender in place via `ModularCharacterRig.EnsureRigForGender`.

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
- Use the **SigMap** signature index before broad file searches — `sigmap ask "<question>"` or `sigmap --query "<topic>"` return signatures without reading whole files. Scope any raw `rg` to C# (`-g '*.cs'`): an unscoped sweep over `Assets` takes ~12 s because it walks the 1.7 GB scenes.
- Check `Packages/manifest.json` for local/embedded packages before editing package code.
- **WorldBuilder:** read `docs/world-builder-pipeline.md` (SoT → task → STOP, ≤3–4 opens). Never invent stage order. Order/prereqs/outputs → `WorldBuildStageRegistry` only.
- **Content** (prop/garment/house/world/anim/weapon/zombie): owning pipeline only, via `orch asset` — [`docs/agents/pipelines.md`](docs/agents/pipelines.md).
- **Past results:** before work in a topic with history (garments, playtest, offline world, sfx, navmesh, melee), read `artifacts/_archive/INDEX.md` and open only that topic's `LESSONS-*.md`. Never read the whole archive.

### Animation Sources — Read This Before Choosing A Clip

`Animation Packs/UAL1.fbx`, `UAL2.fbx` (licensed, full sword moveset; Humanoid imports) vs `Animation Packs/ExtractedClips/`
(625 Humanoid-muscle clips, reference only). Both play directly on `ModularCharacterRig` (`Base_Male` / `Base_Female`
Humanoid Avatars with the same 154 bone names). Weapon hand grips use owned `HandGraspPoseAsset` assets via
`WeaponGripCatalog` (no `UMABonePose`). When counting finger curves check **both** `binding.path` and
`binding.propertyName`. Full table and history: [`docs/agents/animation-sources.md`](docs/agents/animation-sources.md).

## 2. Code Complexity & File Size (Hard Rules — for code you write)

### Script Length: Below 500 Lines

- **New and changed `.cs` files stay below 500 lines.** This is a rule for the code you write, **not a
  cleanup mandate**: 54 first-party files already exceed it (largest: `CharacterCreatorUiLayoutBuilder.cs`
  at ~2,243 lines) and reformatting them is not wanted. Extending an already-oversized file? Extract the
  new responsibility into a partial rather than growing it. Split via:
  - **Partial classes**: `ClassName.Responsibility.cs`
  - **Extract sub-responsibility**: move cohesive logic into a static utility or collaborator class
  - **Extract data structures**: move structs/enums/data classes into their own files
  - Existing pattern: `WorldHUDController.BuildHud.CatalogState.cs`, `ProceduralRoadSystem.TileBuild.cs`, `ModularSingleLevelHouseGeneratorTool.{Assets,Models,Generation,Building}.cs`

### Cognitive Complexity: Below 15 Per Method

- **Every method you write or change must have cognitive complexity below 15.** Same scope as the line
  limit above — legacy methods are not a backlog.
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
- **Batch look-ups: one call, not one per fact.** Every request re-reads the whole chat context, so five single
  look-ups cost five contexts. Decide what the step needs — files, greps, `git status`/`diff`/`log`, run-dir summaries —
  and send it together: several tool calls in one message, or one shell command joined with `;`. Measured 2026-11-11
  over a week of chats: back-to-back single look-ups held ~29% of all Claude prompt tokens.

### Context Preservation

- **A code question goes to SigMap first, in that same batch** — "where is X", "what is its signature", "which file
  owns Y". Use `sigmap --query "<topic>"`: it prints the signatures to stdout and writes nothing, where `sigmap ask`
  writes one shared `.context/query-context.md` that costs a second read and that another chat can overwrite.
  Then read only the line range it names. It indexes the live `srcDirs` only: for a lab tree under
  `A:\ZomberaTemp`, use it to find the file and read the lab copy; run output, logs, briefs and diffs are not in it.
  Measured the same week: 8 SigMap queries against ~3,200 look-ups that named a `.cs` file.

- **Use SigMap before a broad file search:** `sigmap ask "<question>"` / `sigmap --query "<topic>"`. Ties in score are
  unordered — use the `Sigs` column as tiebreaker. A missing file usually means the index, not the file (`srcDirs`,
  `.gitignore`; `Assets/Plans/` is not indexed — use `rg`). The C# extractor needs a local `partial` patch that
  `npm i -g sigmap` reverts. Output goes to the gitignored `.sigmap/context.md` only — never add a committed output back.
  Details and reapply steps: [`docs/agents/sigmap.md`](docs/agents/sigmap.md).
- Read exact line ranges instead of whole files when working from signature anchors.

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

**Drive Unity through the `unity` CLI** (see §1 "Tooling"). The Editor is already running, so this is a
warm round trip — no recompile, no domain reload.

```powershell
# One-liner. Roslyn compiles it in the Editor; ~200-600 ms.
unity command eval "return UnityEngine.Application.unityVersion;" --project-path A:\Zombera

# Anything longer than a one-liner: a FILE outside Assets/, run by named entry point.
# Compiles in memory (< ~2 s), no domain reload, and touches no project source.
unity command run_script --file AgentScripts/Build.cs --entry Build.All
unity command run_script --file AgentScripts/Build.cs --dry_run true    # compile-only check
```

### Rules for Success

1. **`eval` is for one-liners only.** Never push multi-line escaped C# through it — write the file and
   use `run_script`. This is also where quoting bugs bite: the code is compiled *as C#*, so a stray
   `'` is a **char** literal and fails with `Too many characters in character literal`.
2. **Keep `run_script`/`eval_file` sources OUTSIDE `Assets/`** — a file under `Assets/` is imported as
   project source and triggers a real recompile, which is the cost this route exists to avoid.
3. **Fence the package's own flags with `--`.** `eval`'s `timeout` is in **milliseconds**; `unity
   command --timeout` is in **seconds**, and the CLI swallows the same-named flag:
   `unity command eval -- --code '...' --timeout 15000`.
4. **Pass `--project-path A:\Zombera`** whenever more than one Editor may be open.
5. **Read the result.** `eval` returns JSON under `result`, and a compile failure comes back as Roslyn
   diagnostics with `file:line` mapped to your source — do not treat a non-obvious reply as success.

**Legacy MCP path (fallback only).** If MCP is genuinely the only route available, `unity-mcp-cli` /
`script-execute` needs a `CommandScript : IRunCommand` class — that exact name, `internal`
accessibility, and changes registered through the `result` object (`RegisterObjectCreation`;
`RegisterObjectModification` *before* mutating; `DestroyObject` instead of `DestroyImmediate`).
Prefer the CLI.

### Verifying Work

Unity work often has **no immediate feedback**. Always verify:
- **Object creation/modification** → take a screenshot
- **Code execution** → check console for errors
- **Multi-step task** → verify after each logical phase

### Unity MCP (IvanMurzak) Tools

- **This is the fallback path** (§1). Prefer `unity command` / `unity list`; reach for `mcp__unity__*`
  (they register in DSH as `mcp__unity__*`, e.g. `assets-find`, `gameobject-find`,
  `console-get-logs`) only when the CLI has no equivalent — and say so when you do.
- The bridge is `Library/mcp-server/win-x64/gamedev-mcp-server.exe`, speaking **streamable HTTP** at
  `http://localhost:24566/p/<projectPin>` — not stdio. `.vscode/mcp.json` points clients at it. If Unity
  logs connection-refused errors against `localhost:24566`, start the MCP server in the IDE.

#### Bridge session drops, keep-alive watcher, stuck log cache

`Session not found` means the client's session id is stale, not the project — don't edit game code or restart Unity
repeatedly: run `powershell -File scripts\Repair-UnityMcpBridge.ps1` (`-Status` to diagnose). The watcher
`scripts\Watch-UnityMcpBridge.ps1` must be started from outside any sandbox (`Start-Process explorer.exe
scripts\Start-McpBridgeWatcher.cmd`). Never name a PowerShell variable `$pid`. If `console-get-logs` has gaps, read
`%LOCALAPPDATA%\Unity\Editor\Editor.log`. Details: [`docs/agents/unity-mcp-bridge.md`](docs/agents/unity-mcp-bridge.md).

## 9. Never Block the Unity Main Thread from a Tool Call

**No tool call may do real work on Unity's main thread.** Both transports punish it, in different ways:

- **MCP (`mcp__unity__*`)** — any call that runs longer than the MCP client timeout is **RE-QUEUED and RE-EXECUTED about ten times.** This is a property of the client, not a bug you can configure away, and it has cost this project real time:
  - a 20 s world build became ~4 minutes of repeated world rebuilds, and the repeat runs call `AssetDatabase.SaveAssets()`, which has twice silently reverted asset edits made in the same session;
  - an unbounded `script-execute` scan (a few tens of millions of terrain lookups) wedged the editor at **100% main-thread CPU for 10+ minutes**; every later MCP call failed with `Failed to invoke ... after 10 retries`, and the only recovery was killing Unity. `Responding = True` in `Get-Process` does **not** mean the main thread is free.
- **CLI (`unity command`)** — the preferred route (§1), but **not exempt from this rule.** A synchronous command holds the Editor's exec queue for its whole duration, so every other command waits behind it; and the CLI's `--timeout` abandons the *client*, not the work, which carries on in the Editor. Reserve it for calls that return in milliseconds — `eval` on a one-liner, `list`, `status`, `run_script` — never a world-sized loop.

Both are avoided the same way: **queue a job and read the files it writes.**

### Rules

1. **No tool call may do real work.** A call may only (a) queue an editor job, or (b) read a tiny cached value. `script-execute` (MCP) and `unity command eval` (CLI) are both bound by this rule — never put a world-sized loop in either. Bulk work goes in a file run through `unity command run_script`, which compiles in memory and does not hold a domain reload.
2. **Queue, then read files.** Editor jobs run on `EditorApplication.update` with no MCP request in flight, and write results under `artifacts/`. Read those with local file tools. Never poll Unity in a loop.
3. **Bound every job.** Declare an operation budget and enforce it *inside* the sampling primitive, not by hoping the caller checks. Sample terrain through `TerrainGridSampler` (`Assets/Editor/CityPipeline/Probes/`), which resolves the tile by arithmetic instead of scanning `Terrain.activeTerrains`, and which raises `Exhausted` rather than continuing.
4. **One job at a time.** A second queued job is **refused**, never queued behind the first.
5. **Jobs must be idempotent.** A client retry can enqueue a second copy.
6. **Ask questions through a registered probe.** Add a method to `WorldProbeCatalog` with a declared budget; do not hand-roll a one-off scan.
7. **To restart the editor, run `scripts\Restart-Unity.ps1`.** Do not hand-roll it, and do not kill
   or launch Unity directly — a restart is **not** `Stop-Process` + `Start-Process`, and five separate
   things go wrong (several editors may be open; a graceful close raises a save prompt that can write a
   ~1.7 GB scene; a force-kill leaves `Temp\UnityLockfile`; the surviving `Unity.Licensing.Client` holds
   a global mutex that makes later launches fail licensing after ~75 s with no `Editor.log`; and a direct
   launch from a sandboxed shell aborts before logging). The script handles all five, and launches
   through EXPLORER so the editor is not confined. Full detail:
   [`docs/restart-unity.md`](docs/restart-unity.md).

   ```powershell
   powershell -File scripts\Restart-Unity.ps1 -Status   # diagnose only; kills and writes nothing
   powershell -File scripts\Restart-Unity.ps1           # stop, clean up, relaunch, repair the bridge
   ```

8. **Editor calls go through orch** (on since 2026-11-04; `artifacts/orch/events.jsonl` exists). `Run-UnityJob.ps1`
   and bridge runs with `-AllowUnity` pass `-Slot <id>` naming the booking `orch status` shows as holder, or they exit
   **6**; for any other `unity` call use `orch unity -Slot <id> -UnityArgs ...`. Under hold `editor` (the user has
   Unity) nothing calls the editor. Before a GO, `orch preflight` replaces the hand checks. The user's own words are
   recorded with `orch user say` before any user-gated step. Book, release and decide through
   `scripts\orch\orch.ps1`; the switch-on record is [`docs/orch-switch-on.md`](docs/orch-switch-on.md).
   **Self-serve GO** (seq 6204): GO your own booking when `holder=none`, preflight's editor checks pass and
   `heavy=ok`; a free editor goes to whoever is ready; release when the steps end.

### Orch lab handoffs

Every Zombera chat feeds its review images and major summaries to the orch lab. Use
`orch chat post -Thread orch-lab -Image <paths> -Caption <summary>` for review images.
Keep the full summary and images together under `A:/ZomberaTemp/orch-lab/artifacts/`
in a task-specific folder so the orch lab can reopen the evidence.

### Machinery

| Need | Use |
|---|---|
| Queue any editor job (delay, one-at-a-time, console capture, handshake file) | `EditorJobQueue` — `artifacts/jobs/last-job.txt` |
| **Run ONE job and get its console delta** (the agent-loop step) | **`scripts\Run-UnityJob.ps1`** — record in `artifacts/jobs/last-step.json`; see **The agent loop** below |
| Build a development player (~2–3.5 min, ~5.1 GB) | `Zombera.Editor.Build.DevelopmentBuild.Queue()` — see **Building a player** below |
| Build the world to a stage and render a map | `CoastIterationLoop` — `artifacts/coast-loop/last-step.txt` |
| Ask a bounded question about the live world | `WorldProbeRunner` / `WorldProbeCatalog` — `artifacts/probes/<probe>.txt` |
| Measure a real play session (Boot → world-joined → N s): logs, console wastage, frame + profiler counters | `PlayTestHarness` — `artifacts/playtest/<runId>/`, ledger in `artifacts/playtest/ledger.md`, block on it with `scripts\Wait-PlayTestRun.ps1` |
| Force script recompilation | `unity recompile --project-path A:\Zombera` triggers, polls to completion and reports compile errors in one call. Over MCP, `assets-refresh` is also safe: a `Refresh` is idempotent and repeats are cheap. It is the *pipeline*, not the refresh, that makes the retry storm expensive. |
| Job wedged, or stuck after a domain reload | `Tools ▸ World ▸ Editor Job Queue — Force Reset` |

### The agent loop — pick the cheapest tier

```powershell
# ONE call: queue a job, wait on the filesystem, report the job result + only the NEW console lines.
powershell -File scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\queue-probe-list.cs
```

`scripts\Run-UnityJob.ps1` is the glue for a loop step. It queues, waits on `artifacts/jobs/last-job.txt`
(never on Unity), then prints the job result, the job's own `details` block, any `error CS` lines, and the
console delta. It persists a cursor in `artifacts/jobs/console-cursor.txt`, so **consecutive runs never
re-read history** — verified, two back-to-back runs moved the cursor 507 → 509 → 511 and each reported
exactly its own 2 lines. Per-run artifacts: `artifacts/jobs/last-step.json` (the record),
`…/last-console-delta.json` (the CLI's JSON, written **verbatim**), `…/run-unityjob.trace` (per-step
timings).

**Use `-EvalFile <path>`, not `-Eval`, whenever the C# contains a string literal.** Both `powershell
-File` and a `.cmd` wrapper strip embedded double quotes *before the script runs*, so
`QueueProbe("list")` arrives as `QueueProbe(list)` and dies with *"The name 'list' does not exist in the
current context"*. No change inside the script can recover that — put the expression in a file. Keep it
**outside `Assets/`** (see §8 rule 2).

**A build must NOT be the inner loop.** Queue the cheapest tier that can answer your question:

| Tier | Cost | Answers |
|---|---|---|
| `run_script --dry_run` | < 2 s, in-memory, no domain reload | does it compile? |
| `unity recompile` | seconds | the real compile errors |
| the play-test harness | ~45 s | does the game behave, and how fast? |
| `DevelopmentBuild.Queue()` | 137–212 s, ~5 GB | player-only numbers, or the runtime server |

Two constraints the loop must respect, both already enforced by the pieces above: **`EditorJobQueue`
refuses a second job** rather than queueing it (the script exits 2 and says so), and a **domain reload
drops the CLI connection for a few seconds** (`Run-UnityJob.ps1` retries only connection-shaped failures —
a genuine error returns immediately instead of being retried four times and mislabelled "transient").

### Building a player

Queue it — `unity command eval "return Zombera.Editor.Build.DevelopmentBuild.Queue();" --project-path A:\Zombera` —
then wait on `artifacts/jobs/last-job.txt` (`running=false`) and read `artifacts/build/last-build.txt`. 137–212 s,
~5.1 GB, stable output path `artifacts/build/player` (use `Queue(false)` only when two builds must coexist). **Never edit
a `.cs` file while a build runs; the build never saves a scene — do not save one.** `totalErrors=` is ~20 on a healthy
build: compare against the previous build. Details: [`docs/agents/building-a-player.md`](docs/agents/building-a-player.md).

### The play-test loop

Arm with `unity command zombera_playtest_arm -- --mode baseline|perftrace|deepcapture` (or `PlayTestHarness.Arm*()`),
then wait on the filesystem with `scripts\Wait-PlayTestRun.ps1 -RunId <id> -TimeoutSeconds 420` as a background job.
The active scene must be `Boot`; the harness never saves a scene. **Before comparing runs read
[`docs/agents/playtest-harness.md`](docs/agents/playtest-harness.md):** discard the first run after an editor restart,
interleave A/B (the editor drifts slower over a session), match `settleSeconds` and compare per-frame, use
`Terrain.UpdateSplatProperties` as a drift control, never profile-dump right before a measurement, and treat a single-run
difference under ~1.5 s as noise.

### Deep play-test findings - moved to `docs/playtest-loop.md`

Read [`docs/playtest-loop.md`](docs/playtest-loop.md) before changing load time, frame time or allocation, or
claiming a performance win: it holds the measured evidence and the hypotheses already **refuted by experiment**.

### Running tests

**Intended canonical entry point: `unity test A:\Zombera --mode EditMode --filter <pattern>`.** It handles
batch mode, logging and the NUnit/JUnit report in one call, and exits **8** when the tests ran and failed
— any *other* non-zero code means the run never produced a verdict and is safe to retry (never retry an
8). **Not yet proven in this repo**: `unity command run_tests` and the queued `RiverWaterVerificationJob`
are what have actually been used here, so if `unity test` misbehaves, fall back to those rather than
concluding the tests are broken.

#### Never let Unity prompt to save the scene

Never save `World_Gen.unity` (~1.7 GB, fully regenerated) to get past the Test Runner's dirty-scene prompt, and don't
swap in a new scene. Call `Zombera.Editor.SceneDirtiness.ClearForTests("<why>")` **before the run and again in
`RunFinished`** — any entry point that starts a test run must do both; `-1` cleared means the internal API is gone.
Details: [`docs/agents/never-save-scene.md`](docs/agents/never-save-scene.md).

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
