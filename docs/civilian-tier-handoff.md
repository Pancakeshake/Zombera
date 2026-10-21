# Civilian tier + region simulation — handoff

State as of the 2026-10-17 session. Written at the point the editor was wedged and the
world-load freeze was mid-diagnosis.

---

## 1. BLOCKER — the world load freezes, and Unity is wedged

**Symptom.** Entering play mode never finishes. Unity's editing screen sits at
"Preparing new session" forever.

**Measured signature (this is what "stuck" looks like, use it as the test):**

| Signal | Stuck | Healthy |
|---|---|---|
| `Editor.log` growth over 2.5 s | **0 bytes** | moving |
| Editor CPU over 2.5 s wall | **2.5 s** (one core pinned) | small |
| `(Get-Process Unity -Id <pid>).Responding` | **False** | True |

A 20-second sample of those three is the whole test. Nothing else is needed.

**Where it stops, reproducibly:**

```
8720: Entering Playmode with Reload Scene disabled
9043: [LoadingSceneController] Created fallback display camera for Loading scene.
9056: Loaded scene 'Assets/00_Scenes/00_Game/Loading.unity'
9079: [ProceduralRoadSystem] Generated global network seed=1 layout=WorldMap roads=80.
      <- nothing but Unity.Pipeline timeout stack traces after this
```

Every subsequent line in `Editor.log` is `Unity.Pipeline.BasePipelineServer` exception
noise — that is the CLI's commands timing out against a blocked main thread, **not** the
cause. Ignore it.

**UPDATE (corrects an earlier wrong call).** The stall was first blamed on
`WorldRuntimeProvisioner` performing 19 whole-scene type scans over the 1.78 GB World
scene. That was fixed (19 → 1) and **the game froze at the identical line with the fix in
the build.** The scans were a real inefficiency worth removing, but they are **not** this
hang. Do not re-blame them.

**Current prime suspect.** `ProceduralRoadSystem`:

```csharp
// ProceduralRoadSystem.Lifecycle.cs:11-16
private void Awake()
{
    ResolveReferences();
    if (!IsDedicatedCityRoadStack())
        EnsureGlobalRoadNetwork();          // logs "Generated global network" at :75, then returns
}

// ProceduralRoadSystem.Lifecycle.cs:18-23
private void OnEnable()
{
    ResolveReferences();
    RefreshTileStreamSubscription(tileStreamBridge);
    TryGenerateRoadsForDeployedTilesIfNeeded();   // <-- PRIME SUSPECT
}
```

The reasoning, which is the useful part:

- `Awake` **completes** — the `:75` log is emitted and `Awake` has nothing after it.
- The next expected log is `"Refining world-map road plan based on finished terrain..."` at
  `Lifecycle.cs:135`, reached via `TryGenerateRoadsForDeployedTilesIfNeeded` →
  `GenerateRoadsForFinishedTerrainInternal`.
- That path calls `EnsureGlobalRoadNetwork(forceRegenerate: true)` at `:133`, which would
  emit **a second** `"Generated global network"` line. Neither the second "Generated" line
  nor the "Refining" line ever appears.
- Therefore execution never reaches `:133`. It dies inside
  `TryGenerateRoadsForDeployedTilesIfNeeded()` or something that call invokes.

Note the user's own statement: **"we don't have procedural roads anymore"** — which is why
this deserves a bisect rather than a defensive patch.

**Bisect (one line, trivially revertible):** early-return
`TryGenerateRoadsForDeployedTilesIfNeeded()` and re-run the 20-second test. A bisect that
can also *clear* the suspect is worth more than one that only confirms it.

---

## 2. The editor, and how to restart it

Unity is currently wedged (repeatedly). **Do not hand-roll a restart.** There are 3 Unity
processes on this machine and only one is ours:

```powershell
powershell -File scripts\Restart-Unity.ps1 -Status   # diagnose only; writes nothing
powershell -File scripts\Restart-Unity.ps1            # stop, clean up, relaunch, repair bridge
```

`-Status` prints `OURS PID <n>` among the others — use that PID for the CPU/Responding
samples.

**Unsaved-scene hazard.** `PlayTestHarness` refuses to arm unless `Boot` is the only open
scene, so an open dirty scene must be closed. On 2026-10-17 an unsaved
`Clothes Fitting.unity` was discarded:

- backup: `artifacts/scene-backup/Clothes-Fitting-20261017-034223.unity` (**280,110 B**)
- on disk: `Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity` (**211,619 B**)

That ~68 KB delta is the unsaved work; restoring means copying the backup over the original.
**Always back up a dirty scene before letting anything close it.**

---

## 3. What is verified working

### The region/civilian simulation is now live (was completely inert)

Measured in play mode, not inferred:

- `Boot.unity` is loaded `LoadSceneMode.Single` and **unloaded at Boot→MainMenu**. At
  world-join, `sceneCount = 1` (`World` only). The region graph authored in `Boot.unity` was
  destroyed before every session — this invalidates the earlier claim that Boot authoring is
  "durable" (it is durable *on disk*, not across a scene load).
- `WorldSimulationManager` is in no scene; the provisioner `AddComponent`ed it with all refs
  null, and there was no runtime binder for `regionManager`. Every call was a silent `?.`
  no-op.
- Now: `WorldRuntimeProvisioner.ProvisionRegionSimulation` creates `RegionZombieMaterializer`,
  `SurvivorSpawner`, `RegionManager`, `SurvivorManager`, `HordeManager` and binds all three
  managers through new `BindRegionManager` / `BindSurvivorManager` / `BindHordeManager`.
- Verified playing: `RegionManager` = 1 with **16 regions**, all materialiser refs bound,
  `SurvivorManager`/`HordeManager` = 1, each binding logged **once**.

### Materialisation works by distance

- `RegionManager` bands: `Full` ≤80 m and `Reduced` ≤250 m both materialise; `Abstract` >250 m
  de-materialises. **The materialisation horizon is 250 m, not 80** — both near bands call
  `EnsureRuntimeEntities`.
- Grid re-anchored to the player via `anchorGridToPlayerOnSessionStart` (player placed at the
  **centre** of a region — the only anchor where `Full` means "the cell you are in", since a
  220 m cell's centre can be 155 m from someone inside it).
- Before/after: bands `0/0/16` → **`1/4/11`**; live region zombies `0` → **30 Full + 184
  Reduced**; live region survivors `0` → **0 Full + 8 Reduced**.
- **This was the first time civilians have ever existed at runtime in this project.**

### Horde growth law (was a runaway, now bounded)

`HordeManager.SimulateSingleHorde` was `growth = dangerLevel * growthFactor * deltaTime` where
`deltaTime` is the 10 s sim interval — so growth equalled `dangerLevel`, and `dangerLevel` is
derived from the same population (`zombies/(zombies+survivors)` = exactly 1.0 with no
survivors). A closed positive-feedback loop with **no fixed point**; no consumer-side clamp
could have stabilised it. Measured 8–34 → 410 in two ticks.

Fixed at the owner with a logistic step damped by remaining headroom, plus serialized
`maxPopulationPerRegion = 120`. Verified: 14 driven ticks, then the same sequence replayed —
**13 of 13 rows byte-identical**, total pinned, reconciliation clamp fired **0 times**.

### Cost

Settle `mainThreadMs` **20.2–20.7 → 27.7–33.2** mean (22.8–24.2 p50), plus a reproducible
**1.0–1.5 s materialisation frame during the loading screen**.

---

## 4. Tier decision — measured, do not re-derive

| Tier | Verts / Tris | Verdict |
|---|---|---|
| Complete | 6336 v / 11328 t | LOD0 |
| 0.50 | 3504 v / 5664 t | visually indistinguishable at every sampled distance |
| **0.25** | **2088 v / 2832 t** | **indistinguishable past 30 m — the pick** |
| floor | 1446 v / 1548 t | silhouette only |

**1000 triangles is unreachable.** `UnityMeshSimplifier` 3.1.1 has no triangle-count entry
point; bisecting quality gave **exactly 1548 t for probes 3–8** (quality 0.1338 → 0.0139).
With `PreserveBorderEdges` + `PreserveUVSeamEdges` + `PreserveUVFoldoverEdges` on, every
remaining vertex is pinned to a seam. Relaxing them would tear the shared atlas.

**On-screen size** (60° vertical FOV, 1080p): `screenPx ≈ 1864 / distance`.
190 px @10 m, 62 @30 m, 31 @60 m, 16 @120 m.

**Recommendation: 2 mesh tiers (LOD0 + 0.25) + 60 m cull.** No third tier.

**Impostors: do NOT build yet.** There is no impostor system in the project (only Unity
Terrain tree billboards, `TreeBillboardDistanceMeters = 250`). An impostor is per *visual
variant*, not per instance, so the deciding number is the count of unique civilian
appearances — still unknown. Also, the preview tools currently write **zero assets**; an
impostor needs the asset-writing optimiser that does not exist yet.

**For a few thousand civilians the lever is de-materialisation, not tiers.** Most should stay
region-level numbers.

---

## 5. Files added/changed this session

**New editor tooling (`Assets/Editor/Civilians/`)**

| File | Purpose |
|---|---|
| `CivilianTierSimplifier.cs` | the only file touching `UnityMeshSimplifier`; `Simplify`, `SimplifyToTriangles` (bisection) |
| `CivilianSimplifierStage0.cs` | falsification test for the vendored library |
| `SurvivorPrefabBuilder.cs` | builds `Assets/Survivor.prefab` from the UMA bake |
| `SurvivorSceneWiring.cs` | authors the region graph into `Boot.unity` (now largely superseded — Boot dies) |
| `CivilianRenderCheck.cs` + `.Prefab.cs` + `.Reporting.cs` + `.Scene.cs` | single-prefab render with control frame |
| `CivilianLineupTool.cs` + `.Subject.cs` + `.RigScene.cs` | the labelled lineup with a camera per step |
| `CivilianPreviewBounds.cs` | the ONE correct bounds measurement, shared |

**Runtime**

| File | Change |
|---|---|
| `WorldSimulationManager.cs` | `BindRegionManager` / `BindSurvivorManager` / `BindHordeManager` |
| `WorldRuntimeProvisioner.cs` | `ProvisionRegionSimulation`; scans 19 → 1 |
| `RegionRuntimeCatalog.cs` + `Assets/Resources/World/RegionRuntimeCatalog.asset` | prefabs for the materialisers |
| `RegionManager.cs` | `BindMaterializers`, `anchorGridToPlayerOnSessionStart` |
| `RegionZombieMaterializer.cs` | `BindFallbackPrefab` |
| `SurvivorSpawner.cs` | prewarm/bind work |
| `HordeManager.cs` + `HordeManager.PopulationCeiling.cs` + `ZombieHorde.cs` | logistic growth + ceiling |
| `SurvivorManager.cs` | seed/sync |
| `NpcAppearanceVariantSpawner.cs` | branches UMA vs baked rig |
| `Packages/com.whinarn.unitymeshsimplifier/` | vendored MIT, assemblies `Whinarn.UnityMeshSimplifier.Runtime`/`.Editor` |

**Assets/scenes**

- `Assets/Survivor.prefab` — 1 `SkinnedMeshRenderer 'UMARenderer'`, 6336 v, 5 submeshes, 111 bones, 5 textured UMA materials.
- `Assets/00_Scenes/00_Tools/NpcCreator.unity` — rig scene with `PreviewRig` + 4 `Slot_*` roots (camera + label each). Characters are always destroyed before save; the scene holds the rig only. Save-on-change, idempotent.
- `Assets/00_Scenes/00_Game/Boot.unity` — region graph authored (but see §3: Boot unloads).

**Artifacts**

- `artifacts/civilian-optimiser/` — `lineup-*.png`, `distance-sheet.png` + `.txt`, `render-*.png`, `stage0.txt`, `scene-wiring.txt`
- `artifacts/region-phase1/` — `phase1-findings.md`, `phase2-verification.md`
- `artifacts/region-phase2/` — tick tables
- `artifacts/scene-backup/`

---

## 6. Traps that each cost real runs

1. **A preview scene is NOT rendered by `Camera.Render()`.** `NewPreviewScene()` +
   `MoveGameObjectToScene` + `camera.Render()` returns a frame full of the user's *other
   loaded scenes*. Isolating the camera to a private layer then returns **0 pixels** — the
   preview-scene object is never drawn either way. **Use a real additive scene + layer
   isolation.** `PropLodRenderCheck.cs` uses the broken pattern and its `DRAWN` verdicts are
   therefore suspect (mechanism proven, that tool not yet directly tested).
2. **`Renderer.bounds` is a stale pancake in edit mode** — measured `centre (1.01, 1.04,
   -0.27) size (2.28, 0.64, 1.40)` for a 1.99 m character. Use
   `SkinnedMeshRenderer.BakeMesh` (`CivilianPreviewBounds`). This was worth 56% of a frame
   width in framing error, and it is why the rig camera sat at `x = 1.014`.
3. **`m_EditorClassIdentifier` is a cached string that goes stale on rename.** A component
   renamed from `ZombieSpawner` to `RegionZombieMaterializer` still identified as the old
   name under the new script GUID. Search by the **`.cs.meta` GUID**, not the class name.
4. **`Run-UnityJob.ps1` can print `Could not queue (exit 6)` while the job has actually run** —
   its internal retries execute the work. Always read `artifacts/jobs/last-job.txt` first.
   Idempotency is what makes this survivable.
5. **TextMesh renders mirrored from +Z.** Rotate 180° on Y.
6. **`GameState.Paused` at the end of settle silently stops the simulation tick** — a region
   will appear frozen even though the subsystem is fine.
7. **`unity` is not on PATH** — `%LOCALAPPDATA%\Unity\bin\unity.exe`. `--project-path` must
   precede the subcommand. `eval`'s `--timeout` is ms, CLI's is seconds. Avoid `|` and bare
   `:` inside `unity command eval --code '...'` (the arg parser splits them); prefer
   `-EvalFile`. Write eval files as **ASCII** — `-Encoding UTF8` adds a BOM that breaks Roslyn.
8. **`FindFirstObjectByType` × 19 on a 1.78 GB scene is a load stall** — fixed, and *not* the
   current hang.
9. **Control frames.** Every render path must render one frame with nothing visible and assert
   **exactly 0** non-background pixels. This is what turned a silent false result into a
   caught regression twice.
10. **A Unity camera culls by layer, not by scene.** Scene membership buys nothing.

---

## 7. Next steps, in order

1. **Restart Unity** (`scripts\Restart-Unity.ps1`).
2. **Bisect the roads hang** — early-return `TryGenerateRoadsForDeployedTilesIfNeeded()`, then
   the 20-second log/CPU sample. Decide from the result whether procedural world roads are
   wanted at all (many systems still reference `ProceduralRoadSystem`:
   `StreamingNavMeshTileService`, `WorldGenerationManager`, `CityPrefabRoadNetworkBuilder`,
   the world-builder stages).
3. **Terrain/NavMesh projection of spawn positions** — currently `bounds.center.y` with no
   projection, producing **12–29 `not close enough to the NavMesh`** warnings per run. One bug,
   not two.
4. **Deterministic materialisation** — entity count currently equals population at first
   conversion, worst case 5 × 64 zombies.
5. **Prewarm after bind** — `SurvivorSpawner.Awake` runs inside `AddComponent` before
   `BindPrefab`, so `_survivorPool = 0` and the first spawn pays instantiation.
6. **Delete the redundant region graph in `Boot.unity`** — it costs a 16-avatar prewarm and is
   destroyed anyway.
7. **Bound the `RuntimeReferences` rescan** — a genuinely missing reference currently retries
   every 2 s forever.
8. **Only then** the LOD tiers (2 tiers + 60 m cull). Do **not** tune tiers before (3) and (4)
   are fixed — otherwise you optimise a mesh count that is not yet the constraint.

## 8. Open decisions

- **Are procedural world roads wanted?** Blocks step 2.
- **Two decimated tiers (0.50 + 0.25) or just 0.25?** Both are defensible; 0.25-only is cheaper.
- **Unique civilian appearance count** — needed before any impostor work can be scoped.
- Two unresolved measurements: a **4,869 ms** frame in one run vs **1,460 ms** in its repeat.
  Unattributed; the editor was shared with another agent, so A-then-B is unreliable. Settle with
  an interleaved A/B.
