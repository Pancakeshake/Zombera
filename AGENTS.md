# Zombera — AI Agent Instructions

Shared standards for AI coding agents in this repo. **This file is the single source of truth** for repo-wide standards — architecture, complexity limits, C# style, guardrails. DSH, Claude Code (v2.1.277+) and VS Code Copilot all read this file directly; `.cursor/rules/*.mdc` are the only client-specific copies and they defer to it — **if one disagrees with this file, this file wins.**

## 1. Project Context

Unity project (URP, C#) — zombie survival game with RTS squad mechanics, procedural world generation on **Unity Terrain**, streaming NavMesh, base building, faction systems, and crafting.

**Terrain note:** The active surface is Unity Terrain. MapMagic is not the current terrain system (Legacy/third-party MapMagic code may still exist — do not assume it for new work).

### Tooling — CLI first, MCP as fallback

**Reach for the command line before the MCP tools.** Unity and Blender both have a CLI that returns machine-readable JSON, runs outside the MCP client's re-queue/timeout behaviour (§9), and leaves a reproducible command in the transcript. **MCP stays available as the backup** and is the right answer when the CLI genuinely cannot do the job — it is not the default reach.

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

Turning an existing character mesh into a game-ready asset (retopo → UV/bake → rig → export) is a solved,
reproducible pipeline:

```powershell
powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse   # ~68 s, five stages
```

**Read [`docs/zombie-retopo-pipeline.md`](docs/zombie-retopo-pipeline.md) before touching it.** Five
findings there each broke the pipeline *silently* and cost runs to find — do not re-derive them:

1. **Auto-Rig Pro mis-detects limbs on a garment mesh** — its finger bones landed on the **feet**
   (`c_index3.l` head z = −0.923) and animated vertices stretched **122x**, because hand markers were seeded
   against an assumed pose. This character is near **T-pose** (hand at z=1.290, hip 0.988) and every
   silhouette-based seed landed on the skirt.
2. **The FBX armature imports at object scale 0.01**, so mesh and bones sit 100× apart in the modifier's space.
3. **The armature imports POSED, not at rest** (`Hips matrix_basis` ≈ (−0.30, 1.85, 0.25)). An armature
   modifier evaluates pose *minus* rest, so this displaced the mesh **2.07 m** on a 1.9 m character. Clearing
   the pose is what produced `rest deviation 0.000000`.
4. **Blender's auto-weighting fails one-sided here** — bone heat gave `left-mass 901.1 / right-mass 25.8`
   (ratio 34.95) and envelope weighting assigned nothing. Copying the **authored** weights across with a Data
   Transfer gives ratio 0.94.
5. **A coarse retopo mesh covers only ~28% of its texture atlas**, so the bake leaves ~72% of each texture
   black and mipmapping averages that black into the model — measured every mip level **97.8% too dark**,
   which reads as blotchy dark patches. Stage **2b** pads each island's colour outward; skipping it produces
   a visibly wrong model. Pad by nearest-colour flood fill, not repeated averaging (averaging decays in
   brightness and still measured `p05=0.000` after 24 passes).

**Do not retarget animations in Blender for a Unity-Humanoid target** — Unity retargets through the Avatar,
so one Humanoid clip drives any Humanoid character. The **skeleton** is still required (Unity builds the
Avatar from bone positions), but the clip is not. `Nurse_Zombie.fbx` and `ExtractedClips` are already
Humanoid; `UAL1/UAL2.fbx` are now Humanoid too (see the animation-source table above).

Also: **every long-running Blender script here quits by default** unless passed `--keep-open`. A window that
"collapsed" is usually that, not a crash — check the log's last line for `Blender quit` before believing in
a crash, and compare `%LOCALAPPDATA%\Temp\*.crash.txt` timestamps.

### Exporting a garment from Blender to UMA — read this first

`scripts/blender/ExportShirtShellToBody.py` → `master-shirt-export/<Stem>.fbx` →
`AgentScripts/RebuildShirtShellItem.cs` (copies into the inbox, preserving `.meta`/GUID, then
`UmaContentPipelineRunner.QueueClothing`) → 11 stages → `AgentScripts/ShowShirtsInScene.cs` to see it.

**Nine findings cost a full export/rebuild/render cycle each, and most of them produced a clean, plausible
render while being wrong.** Do not "just re-export" past them.

1. **A bare yaw is not a frame change.** The exporter applied a 180° yaw *without the translation that goes
   with it*. Right rotation, missing offset: the garment fitted at the front and buried its whole back
   panel. Solve the transform and apply it, or don't rotate at all — never rotate by eye.

2. **A reflection scores as well as a rotation.** `diag(1,-1,1)` reached the same 4.8 mm residual as
   `diag(-1,-1,1)` because a body is near left/right symmetric — but its determinant is −1, so it mirrors
   the mesh and inverts every triangle's winding. The render was inside-out (holes in the chest, two flaps
   beside the head) **while every fit number read perfect**. Constrain to det +1.

3. **Decide orientation from an ASYMMETRIC landmark, never a global distance.** A permutation sweep
   minimising median nearest-neighbour distance preferred the *flipped* mapping (0.0075 m against 0.0224 m)
   and shipped the garment backwards for an entire session. Chest protrusion is also unreliable — the back
   and shoulders protrude further. Feet are reliable, and `AgentScripts/facing_probe.py` measures them:

   ```
   master body : toes -y  ->  faces -y
   slot body   : toes +y  ->  faces +y     => diag(-1,-1,1), a proper 180° rotation
   ```

   Any orientation claim needs a landmark that can actually see the difference being tested.

4. **The blend's `UMA_Human_Male` IS UMA's body — 7.5 mm median surface distance.** It is a different
   *mesh* (3,328 verts against 6,218 across 7 slots), so do not conclude "the garment was fitted to a
   stand-in" from a bad Unity render. Measure body-to-body before blaming the source.

5. **The exporter reads the RAW mesh, so the master must be at rest.** `bake_mesh_to_world` uses
   `mesh_obj.data.vertices`, ignoring the `ARMATURE` modifier. Measured: one posed bone (`LeftArm`,
   0.574 m at the armature's 0.01 scale = 5.7 mm world) moved 391 of 4,794 vertices, and the export
   carried the rest shape while Blender displayed the posed one. Run `AgentScripts/shirt_pose_probe.py`
   and require `moved>1mm=0` before exporting. **Do not "fix" this by applying the modifier stack and
   re-adding an `ARMATURE` modifier** — that shipped a visibly wrong export (the FBX writer appears to
   evaluate the re-added modifier) and was reverted. Clear the pose in the master instead.

6. **Weights are never the problem; position is.** Clearance displaces vertices along the body normal and
   cannot touch weights, which are per-vertex indices. A garment authored on the body takes `--clearance 0`.
   Only things that change vertex count or index (dynotopo, remesh, decimate, subdivide) destroy weights.

7. **The frame is PER RACE — solve it for each one, never copy it across.** The female rig is parked ~1.8 m
   away in X and needs its own solve (`--armature Hips_Female --body UMA_Human_Female --align-body
   uma-body-female.json`); it lands at 6.1 mm residual against the male's 4.8 mm. Keep the control:
   `--no-frame-rotation` scores 26.5 mm on the same female body and leaves a 211 mm worst point, so the
   smaller number is the answer — believe the residual, not the fact that the male happened to use 180°.
   `AgentScripts/ExportUmaBodyJson.cs` (`RunAll`) dumps BOTH bodies to JSON; the female body slots live in
   `HumanFemale/Slots`, not `Slots/Body`.

8. **A garment that is ONE object in the blend must be ONE item in the pipeline.** The pack and its harness
   were joined in the master (`Backpack_M` = 2,562 verts, straps included) and the two boots likewise
   (`Camo_boots_M` = 517). Exporting the straps as their own item as well draws the same harness twice, and
   two recipes cannot occupy one wardrobe slot anyway. `--mesh` still accepts a comma list for an asset that
   genuinely IS split — exporting only the named object is silent about the rest, which is how half a
   backpack shipped once.

9. **"The weights are broken" is the first theory and it was WRONG — measure the sums before acting on it.**
   The straps rendered as torn shards, which is exactly what weights not summing to 1 produce: a skinned
   vertex is `Σ wᵢ·boneᵢ`, and UMA's `Global`/`Root` wrapper bones sit at the armature origin, which for a
   UMA avatar is **the feet** — so under-weighted vertices collapse toward the ankles, and the item's own
   icon framed on them. `weighted_verts == vertex_count` cannot see this. `scripts/blender/ProbeGarmentWeights.py`
   measures it, and **all 14 garments came back at exactly 1.000**. The "tear" was thin straps against a flat
   generated albedo. Fix the texture before rebuilding the skinning.

10. **NEVER capture a UMA preview at the world origin in Clothes Fitting.** `UMA_GLIB`, `InventoryIconRenderRig`
    and every forgotten `~JawProbe_*` / `~DnaProbe_*` avatar from a previous probe all stand at (0,0,0), so an
    avatar built at the origin is buried in a stack and a capture framed on "the Head bone" photographs
    whichever body is nearest along the view ray. This cost hours: four dressed females with **identical** slot
    lists and jaw values rendered "closed" at the origin and "open" at x=42, which reads as geometry depending
    on position — an impossibility that sent the investigation into the race assets, the T-poses, the DNA
    plugins and the bone poses. The closed-mouth face in those images was the **male** avatar in the stack.
    Place throwaway builds far apart (x = 60, 64, 68, 72) and delete `~*` roots first.

11. **The female mouth is open because the JAW is 10.28° past its own T-pose, and the head is skinned to it.**
    Measured: `Mandible` local rotation is euler Y **310.65** on a built female and **300.37** on a male, and
    300.37 is what *every* race T-pose stores. The head slot looks unskinned to the jaw — it binds no
    `Mandible` — but it **does bind `MandibleAdjust`**, a child of it, so the lower lip and chin rotate down and
    the mouth hangs open. Nothing else explains it: DNA values, skeleton modifiers, the bone-pose starting
    weight and the slots' own bind rotations are all **identical** between the races (verified one by one).
    Fix: pre-close the jaw in `Female_Unified_TPose_Mecanim_Tight` (store 290.09 so the build lands on 300.37),
    via `UmaTPose.DeSerialize` → edit `boneInfo` → `Serialize()`. The built female then reports
    `Mandible = 300.371` and renders shut. Male unaffected (separate asset).

12. **A bone changed after generation does not exist.** `generator.GenerateSingleUMA(umaData, false)` does NOT
    rebuild a baked mesh from a posted bone: setting `Mandible.localRotation` and regenerating produced a
    **byte-identical** render twice, with the log confirming the bone had moved. For the same reason, swapping
    a slot in `umaData.umaRecipe.slotDataList` (in place *or* by assigning a new array) is ignored — five
    different head assets, 3,033 / 785 / 3,126 / 422 vertices, all produced the same **6,429**-vertex result.
    Correct the input the build reads, or do not expect a change.

13. **`Collider.ClosestPoint` returns the INPUT POINT for a point inside the collider.** A returned distance of
    `0.0 mm` therefore means "inside", not "on the surface" and certainly not "outside". Reading it backwards
    inverted a containment result and briefly pointed the whole investigation at the wrong mesh.

**Measure against the body that wears it, and keep a control.** `AgentScripts/MeasureSlotFit.cs` reports
signed distance from a garment slot to UMA's own base-recipe body slots, in slot space, and measures UMA's
shipped `MaleHoodie` with the same code as a control — **9.1% inside** is what a garment that works looks
like. It prints both yaw states side by side so an orientation question can be asked without changing the
asset. Then confirm in Unity: `AgentScripts/RebuildShirtShellItem.cs` logs `worn verts − bare verts`, which
must equal the garment's imported vertex count exactly.

**Two content behaviours that are per item, not per slot:**

- **`HideTags = ["Torso"]` is opt-in by name** (`UmaContentPipelineRegistry.ItemsHidingTorso`). A **loose,
  coarse** garment needs it — the body breaks through between its vertices and the render shows skin
  patches across the chest. A **tight** garment must not have it — hiding `MaleTorso` also removes a
  fragment carrying arm geometry, which is left floating beside the hand. Occupying `Chest` cannot tell
  the two apart, which is why the wardrobe slot is not consulted.
- **Painted textures DO reach Unity — they have to be staged in `<ItemFolder>/Model/`, not just the inbox.**
  `BuildOverlay` *generates* the albedo only when `ImportSourceTextures` finds no source maps, and that
  method reads the folder of `context.MeshSourcePath` — which is **null for a rigged clothing build**, so it
  falls back to `<ItemFolder>/Model/`. Measured: with the 2048² authored maps sitting in the inbox only,
  every one of ten items built with `[0] _BaseMap <- generated '<Item>_Albedo_Mask'` and rendered flat pale
  fabric, while the report's texture block printed nothing but the flat-smoothness note. Stage the maps into
  **both** the inbox and `Model/` and the same block reads `albedo <- <Item>_basecolor_2048.png` and
  `_BaseMap (TintedTexture) <- authored 'Base_Map'`. `_roughness` is still deliberately overridden by the
  flat 0.10 smoothness. The `<Item>_Metallic` channel is a 4x4 generated flat, so a garment renders matte
  cloth by design. A texture that is *painted into the blend's material* rather than present as an image
  the exporter can write will still be lost — check `images` in the inventory before assuming it shipped.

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

### Animation Sources — Read This Before Choosing A Clip

There are two animation sets in this project and they are **not** interchangeable. Choosing the wrong one wastes hours, so check here first.

| Source | Clips | Rig | Plays on UMA? | Finger curves per clip |
|---|---|---|---|---|
| **`Animation Packs/UAL1.fbx`, `UAL2.fbx`** | 254 + 270 | **Humanoid** (was Generic), UE4 Mannequin | **Expected — verify in Unity before relying on it** | **400** measured under the old Generic import |
| **`Animation Packs/ExtractedClips/`** | 625 | **Humanoid muscle curves** | **YES, directly** | **40** (Humanoid muscles) |

**UAL1.fbx / UAL2.fbx** — the licensed library, and the better source of *motion* (it has a full sword moveset: `Sword_Attack`, `Sword_Combo`, `Sword_Block`, `Sword_Heavy_A/B`, `Sword_Enter`, `Sword_Exit`, `Sword_Idle`). Measured, both are imported with **`animationType = Generic`**, so their clips bind as UE4 FK bone paths — `type=Transform path='Armature/root' prop='m_LocalRotation.x'`, bones named `root`/`pelvis`/`spine_01`/`clavicle_l`/`upperarm_r`. **Those paths do not resolve on a UMA rig**, whose bones are `Hips`/`Spine`/`RightArm`/`RightHand`. To use them the importer must become Humanoid (which generates an Avatar and lets Unity retarget), or the clips must be retargeted explicitly.

**Update 2026-10-28:** both `.fbx.meta` files now read `animationType: 3` (Humanoid), so the importer change above has been made. The Generic description is the history of why it was needed. Before building on a UAL clip, confirm it plays on a UMA avatar in a Unity slot. The finger-curve counts were measured under the old Generic import, and a Humanoid import carries finger motion as muscles instead.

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

### Context Preservation

- **SigMap retrieval works here — reach for it before a broad file search.** `sigmap --query "<topic>"`
  ranks files with a score and a `Sigs` count; `sigmap ask "<question>"` returns ~660 tokens of real
  signatures in ~0.5 s (~$0.003). Measured 2026-10-25: the index holds **2,471 files / 8,734 signature
  lines and zero empty sections**; `--query PlayerSpawner` returns all six partials,
  `--query ChunkLoader` puts `ChunkLoader.cs` first, and `ask "how does world streaming work"` surfaces
  `ChunkLoader.cs` and `StreamingNavMeshTileService.BakeSync.cs`.
- **Rank order only means something when scores differ — ties are unordered.** `--query ZombieController`
  scored **nine** files at `4.60` and put the real `ZombieController.cs` at **rank 8**, behind seven
  `ZombieAnimationController.*` partials that merely contain both tokens. Use the `Sigs` column as the
  tiebreaker (9 there, 1 for each false friend) and read the whole table, not the top row.
- **If a file you expect is absent, suspect the index, not the file.** Only `srcDirs` members are indexed,
  and it respects `.gitignore` — which is why the whole `Assets/Editor/CityPipeline/Build/` toolchain was
  missing until `[Bb]uild/` was anchored. `Assets/Plans/` is **not** indexed at all, so the old "plan docs
  outrank real source" complaint is now structurally impossible — use `rg` for plan documents.
- Read exact line ranges instead of whole files when working from signature anchors.
- **Regeneration is automatic and scoped.** `.git/hooks/post-commit` runs `sigmap --generate` only when the
  commit touched `.cs`/`.py`/`.ps1`/`.js`; `gen-context.config.json` pins `srcDirs` to `Assets/01_Game`,
  `Assets/Editor`, `Assets/Tests`, `Assets/ai.meshy` and `scripts`; `.contextignore` drops `Library/` and the
  285 GB of `clothes-fit/` output. A run takes **~42 s** instead of 5+ minutes and indexes **2,471 of 2,591
  files (95%)**.
- **The C# extractor needs a local patch for `partial` classes.** Upstream `src/extractors/csharp.js`
  accepts only `abstract|sealed|static`, so every `partial class` file extracted **0 signatures** and
  vanished from the index — all 8 `PlayerSpawner*.cs` partials were invisible while their neighbours were
  indexed, which is why coverage stalled at 65%. Adding `partial` took it to 95%. The patch lives in the
  **global** package (`%APPDATA%\npm\node_modules\sigmap\src\extractors\csharp.js` *and* `gen-context.js`,
  which carries a bundled copy), so `npm i -g sigmap` reverts it. Reapply by replacing
  `(?:abstract\s+|sealed\s+|static\s+)?` with `(?:(?:abstract|sealed|static|partial)\s+)*`, then delete
  `.sigmap-cache.json` and regenerate — the cache is mtime-keyed and would otherwise reuse the empty
  extractions.
- **Output goes to the gitignored `.sigmap/context.md`**, never `.github/copilot-instructions.md` — this repo
  reads `AGENTS.md` directly and no longer ships that file. `sigmap ask` / `sigmap --query` work without any
  committed output, so do not add one back.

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

```powershell
# Queue it (returns immediately; the build runs as an EditorJobQueue job, never inside a tool call).
unity command eval "return Zombera.Editor.Build.DevelopmentBuild.Queue();" --project-path A:\Zombera
# Then wait on the FILESYSTEM: artifacts/jobs/last-job.txt until running=false,
# then read artifacts/build/last-build.txt for result= / buildSeconds= / totalSizeMB=.
```

**Measured 137–212 s and ~5.1 GB, so treat "does it build?" as a routine check, not a ceremony.**
Four things that each cost a build here:

- **The output path is STABLE** (`artifacts/build/player`) and that is load-bearing — Windows Defender
  decides per full executable path, so a new folder per build means a new firewall prompt every time, and
  a stable path keeps the shader cache warm (which is what removes the "discard the first player run after
  a build" hazard). Use `Queue(false)` only when two builds must coexist.
- **Never edit a `.cs` file while a build is running.** Measured: it makes `BuildPlayer` return a default
  summary and the job fails in ~1.5 s with `build result=Unknown` — which reads like a mysterious build
  failure rather than self-inflicted.
- **`BuildOptions.Development` alone is NOT enough for `com.unity.pipeline`.** The package decides whether
  to bake its runtime settings by reading **`EditorUserBuildSettings.development`** — the Build Settings
  *checkbox*. With it off, the package's preprocess early-returns and the player ships with **no runtime
  Pipeline server**, silently: the build succeeds and the only symptom is a descriptor file that never
  appears. `DevelopmentBuild.Run` now sets the flag for you; the build console must show both
  `Pipeline: push-signing key ...` and `Pipeline: Runtime server ENABLED in build.`
- **The build never saves a scene** — it clears dirty flags in memory. Do not "help" by saving.

`totalErrors=` in `last-build.txt` is **not** zero on a healthy build: ~20 pre-existing EasyRoads/UMA
shader errors are expected. Compare the count against the previous build rather than against zero.

### The play-test loop

**One call arms a whole play session; nothing needs Unity while it runs.** Through the CLI —
`unity command zombera_playtest_arm -- --mode baseline|perftrace|deepcapture` — or, over MCP, the same
statics:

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


### Deep play-test findings - moved to `docs/playtest-loop.md`

The measured evidence behind the rules above — where the load time actually goes in the editor and in
a built player, the GPU-vs-CPU frame question, and the hypotheses that were tested and **refuted by
experiment** — now lives in [`docs/playtest-loop.md`](docs/playtest-loop.md). Read it before changing
load time, frame time or allocation, and before claiming a performance win: it records what is
already settled so you do not re-run a refuted experiment.

The number that reframes optimisation work is in there: in a built player the load is one giant
~10-15 s blocking frame, the CPU work that removed 400 ms hitches left the frame rate unmoved, and
`gpuMs` (~24 ms of a ~29.5 ms frame) is the larger half while the main thread is not the limiter.

### Running tests

**Intended canonical entry point: `unity test A:\Zombera --mode EditMode --filter <pattern>`.** It handles
batch mode, logging and the NUnit/JUnit report in one call, and exits **8** when the tests ran and failed
— any *other* non-zero code means the run never produced a verdict and is safe to retry (never retry an
8). **Not yet proven in this repo**: `unity command run_tests` and the queued `RiverWaterVerificationJob`
are what have actually been used here, so if `unity test` misbehaves, fall back to those rather than
concluding the tests are broken.

#### Never let Unity prompt to save the scene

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
