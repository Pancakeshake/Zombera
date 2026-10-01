# Handoff — the fence content block (51,510 pieces)

Written 2026-09-30 at the end of a session that measured the world's load cost, **revised the same day** after the
fence work landed. Everything below is measured unless it says "unverified". Read `docs/load-time-budget.md` for the
full load attribution; this file is the fence-specific slice plus the traps that cost real time to find.

> **REVISED 2026-09-30 (second session).** Fences now block: they are baked into the NavMesh as static blockers, and
> their 51,510 non-convex `MeshCollider`s are now `BoxCollider`s on a dedicated layer. §0 is the new root cause and
> what changed; §2 (merging) and §3 (instancing) keep their original refutations, both of which still hold.

---

## 0. Why fences never blocked, and what changed

**The reported symptom was "in game we are walking straight through the fences." The colliders were never the
problem.** Every fence piece already carried an enabled non-convex `MeshCollider`, inherited from the third-party
base prefab `Post_Apocalyptic_Asset_Pack/Prefabs/Fence_Modular/SM_Fence_modular_D.prefab`; the project's
`SM_Fence_modular_D Variant` added only its 150 m cull `LODGroup`.

The cause was the **NavMesh bake**:

```
StreamingNavMeshTileService.BuildNavMeshSources   (Assets/01_Game/02_World/Streaming/StreamingNavMeshTileService.BakeSync.cs)
  useTileLocalTerrainSourcesOnly = true            <- the serialized default
  → sources = the tile's terrain (+ allowlisted TunnelNavFloor colliders) and NOTHING ELSE
```

Nothing in the project ever called `NavMeshBuilder.CollectSources`. Every unit moves by NavMeshAgent path
(`UnitController.MoveTo` → `_agent.SetDestination`, with `updatePosition = true`), so with a terrain-only NavMesh
there was nothing for a fence to obstruct: **walking through a fence was the designed behaviour of that bake.**

Confirmed before changing anything, by the new `fence-audit` probe:

```
fenceContainers=343 pieceInstances=51510
  colliderTypes: MeshCollider(non-convex)=240    (240 sampled)
  enabled=240 disabled=0 trigger=0
  collider gameObject layers: 0=240
  vertical gap (lowest renderer bound - terrain height): mean=0.055m
  terrain height under the samples: min=30.483 max=150.461 spread=119.978m
  duplicate share=3.2% of all pieces
```

Three things that number set settled, each of which would have wasted a session if assumed instead:

- **The collider exists and the placement is correct.** A 0.055 m gap held across a 120 m terrain spread, so the
  fences follow the ground - they are neither buried (`SetActive`/visibility would have hidden them) nor floating.
- **`FloorVisualHeight = 0` on the `GenerateDistrictFences` path is harmless.** `GenerateDistrictFences` builds its
  `Config` (`CityPrefabRoadNetworkBuilder.Districts.cs:296`) without setting it, which looked like a real bug -
  fences placed at one plane while `Terrain` and `StampInfrastructureTerrain` had already run. Measured, the gap is
  0.055 m everywhere, so the field is simply not used on this path. Do not "fix" it.
- **The duplicate-shared-edge lever is spent.** 3.2% of pieces sit at a repeated position, i.e. the `placedEdges`
  `HashSet` (`CityPrefabResidentialLotBuilder.Fences.cs:75`) is already deduping the ~50% of lot edges shared
  between neighbours. There is no visual-neutral fence reduction left to take.

### What was changed

| Change | Where |
|---|---|
| New layer **7 `NavMeshBlocker`** | `ProjectSettings/TagManager.asset` (layer 7 was free; the collision matrix is all-`f`, so fences still collide with everything) |
| Fence prefab: non-convex `MeshCollider` → `BoxCollider` (4.000 × 3.009 × 0.290 m), whole prefab on layer 7 | `Assets/02_Shared/Prefabs/Props/Fences/SM_Fence_modular_D Variant.prefab` - the third-party base prefab is untouched (`m_RemovedComponents` records the removal) |
| Static blockers become NavMesh build sources, thickened so Recast cannot erode them away | `Assets/01_Game/02_World/Streaming/StreamingNavMeshBlockerSources.cs` |
| Baked-NavMesh cache version 1 → 2 | `StreamingNavMeshTileService.NavMeshCache.cs` |

**The 51,510 scene instances rolled forward in place** when the prefab changed - verified by re-running
`fence-audit` against the still-open scene, not by saving or rebuilding it:

```
colliderTypes: BoxCollider=240     (was MeshCollider(non-convex)=240)
collider gameObject layers: 7=240  (was 0=240)
```

### Why the bake needs its own thickness, and why that is not a collider change

A box source for the bake is thickened along its thinnest axis to 0.6 m
(`NavMeshBlockerMinThicknessMeters`). Recast rasterises into ~0.17 m voxels and then erodes by the agent radius, so
the fence's authored **0.29 m** panel is not reliably solid in the heightfield.

The physics collider is **not** thickened. Making the collider 0.6 m thick would hold the player 0.15 m off a fence
they can see and are standing against; a bake shape has no such consequence, because it exists only inside Recast.

Proven, not argued - `Assets/Tests/Editor/WorldSessionLoad/FenceNavMeshBlockerTests.cs`:

```
BlockerSource_RemovesWalkableAreaAtTheFence        Passed
BlockerSource_ThickensAPanelToASizeTheBakeCanUse   Passed
```

`BlockerSource_RemovesWalkableAreaAtTheFence` bakes a flat ground box twice - once alone, once with the fence
blocker - and asserts the fence's own position is walkable in the first arm and NOT walkable in the second. It
drives the production `AppendNavMeshBlockerSources`, so it cannot pass while the service does something else.

### The one thing NOT yet measured, and how to measure it

**No player build has been run since these changes**, so the load-time effect of the collider swap is *unverified*.
It should be a win - 51,510 non-convex mesh colliders are cooked and broadphased at scene load, 51,510 boxes are
not - but "should be" is not a measurement, and this project has twice been burned by numbers that looked like a
result.

**And the baked NavMesh cache is now cold.** `NavMeshCacheSettingsHashTests` fails by design with:

```
The baked NavMesh cache on disk was built with settings hash '44cca1f7' but this build computes '414935a8'.
```

Bumping the version **orphans all 143 v1 tiles**, so the next world-build NavMesh stage re-bakes them (~2-2.7 s
each) and the running game bakes on a cache miss. That is deliberate: a v1 tile is terrain-only, so serving one
would hand a session a fence-free NavMesh and "units still walk through fences" would be indistinguishable from the
fix not working. **Re-run the world-build NavMesh stage to re-bake the cache**, and that test goes green again.

### Verification still owed

1. Re-bake the NavMesh tile cache (world-build NavMesh stage), then confirm `fence-audit` reports NavMesh edges
   within ~1 m of fence centres instead of "no NavMesh in this editor session".
2. One play session: the player and the squad path **around** a fence.
3. Interleaved A/B player builds for the load delta (discard run 1, same `-RunSeconds`, A/B/A/B).

---

## 1. The problem, in numbers

The built `World` scene contains **249,267 GameObjects and 130,178 renderers**, and it reaches `Playing` in
**14.45–16.21 s** (warm, 1920×1080, development build). Of that:

| Component | Cost | How it was measured |
|---|---|---|
| Zombera's own loading stages | **0.48–0.55 s** | player log, `Loading stage '…' completed` |
| Reading the 1.78 GB scene from disk | **0.45 s** | direct read of `World.unity` at ~4 GB/s |
| Everything else — Unity instantiating the scene | **~13–15 s** | the remainder |
| …of which, per-object | **~22 µs/object** | slope between builds of 249,267 and 64,754 objects |

The single largest content block is fences:

```
x51435  250 verts each  Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Meshes/Fence_modular/SM_Fence_modular_D.fbx
```

**51,435 fence renderers from one 250-vertex mesh — 40% of every renderer in the world.** At the measured
~22 µs/object that is a derived **~1.1 s of the load**, and it is the biggest single lever left on load
time.

The same shape repeats down the list, so whatever is decided for fences applies to these too:

```
x3745   155 verts  Assets/03_ThirdParty/EasyRoads3D Assets/Misc/lamppost_motorway.obj
x1063   389 verts  …/NYC_Buildings_Volume2/…/Props/SM_Street_Sign.fbx
x476    176 verts  Assets/03_ThirdParty/EasyRoads3D Assets/Misc/electricity_pole_wood.obj
```

## 2. What is REFUTED — do not re-try merging

**Per-cell mesh merging was built, measured end to end, and made things ~7.8 s WORSE.** Do not spend a
session rediscovering this.

| build | size | warm load |
|---|---|---|
| unshaped | 5.0 GB | 15.51 / 16.21 s |
| merged (73,146 renderers → 3,946 objects) | **9.5 GB** | **22.94 / 22.26 s** |
| unshaped, reverted | 5.0 GB | 14.45 / 14.84 s |

A-B-A interleaved, same 15 s sample window. Cause: **merging duplicates geometry that is shared today.** A
merged batch stores its own copy of every member's vertices, so 51,435 instances of a 250-vertex mesh
become 51,435 copies. Object count falls, bytes explode, and the player reads ~4.5 GB more mesh data.

The merge's own forecast tool agrees, and it runs in the editor in ~30 s with no build:

```
merge candidates=83298
geometry: mergedVertices=83,666,205  distinctSourceVertices=464,536  duplicationRatio=180.11
  addedVertices=83,201,669
VERDICT: REJECT (180x)
```

**The general rule this establishes:** any transform that consolidates repeated instances into fewer
meshes duplicates their geometry. Merging, combining per-lot, and batching all hit this. It is a property
of the operation, not of where it runs — moving it into the world-builder pipeline would bake the same
bloat, just earlier and far more expensively, since every iteration then re-bakes a 1.78 GB scene.

## 3. Instancing — still unverified, and it cannot help load

**Instancing is OFF on the fence material**, which is a fact:

```
Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Materials/M_Fence_modular.mat
  m_EnableInstancingVariants: 0
```

But **whether fences are actually costing draw calls is not known**, and there are two reasons to doubt it:

- **Terrain dominates the frame, not the city.** `-zomberaProbe=noterrain` measured the frame at
  **29.4 → 12.3 ms**; the city's props were never shown to be a frame cost at all.
- **URP's SRP Batcher already merges same-material draws WITHOUT instancing.** The `render-budget` probe's
  own description says so — which is exactly why the sharing had to be counted rather than assumed.

So: **instancing does not reduce object count, so it cannot help load time at all**, and its frame benefit
is unproven. Measure before implementing. Note also that the player's draw-call counters came back
`unavailable` in every report (`ProfilerCategory.Render` is not valid in this build), so **the 4,074
draw-call figure is an EDITOR number** and no player-side draw-call measurement exists yet.

## 4. The owner, and exactly where the instances come from

Per `docs/world-builder-pipeline.md`, the registry is the DAG truth:

```
City:  PlaceBuildings → GenerateLotTerrain → GenerateFences → BuildParks → PlaceCityTrees
```

Thin orchestration is `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Stages/GenerateFencesStage.cs`.
**The owner of how a fence is represented is**
`Assets/01_Game/02_World/CityPipeline/City/Scripts/CityPrefabResidentialLotBuilder.Fences.cs` —
*"Change the owner; don't thicken stages."*

The instantiation loop is `PlaceFenceEdge` (~line 90):

- piece length comes from the prefab's `SnapSocket_Left` / `SnapSocket_Right` span, else renderer bounds
- `fullPieces = floor(totalLength / pieceLength)`, then a scaled remainder piece
- **each piece is a separate `PrefabUtility.InstantiatePrefab` call** — one GameObject per fence piece

So 51,510 is a *design consequence* of fencing every lot edge at a fixed piece length. The count is not a
bug; the representation is the question.

**Note the sockets do not exist on the placed prefab.** `fence-audit` reports `snapSockets MISSING`, so the
placer takes its `EstimateFencePrefabLength` fallback — the renderer's `bounds.size.x`. It happens to be exactly
right here: the mesh is 4.00 m wide and the placed pieces are 4.00 m apart on the ground. `FenceSocketTool`
targets a folder (`Assets/02_Shared/Prefabs/Fences`) that does not exist, which is why the sockets were never
added; harmless today, but it means a future prefab whose bounds overstate its pitch would silently mis-space.

## 5. Directions, with their honest trade-offs

| Direction | Helps load? | Helps frame? | Cost |
|---|---|---|---|
| **Static blockers in the NavMesh bake** (done) | no | no | none — it fixes behaviour, not cost |
| **Box collider instead of a non-convex mesh collider** (done) | **should**, unverified | small | none; changes no geometry the player sees |
| GPU instancing on `M_Fence_modular.mat` | **No** (object count unchanged) | unverified, likely small | none, one flag — but measure first, §3 |
| Longer fence pieces → fewer instances | Yes, proportionally | some | **visual change** — fewer, longer panels |
| Shared-edge dedupe | **No — measured spent, §0** | — | — |
| Merging / combining | **No — refuted, §2** | — | 4.5 GB larger build, +7.8 s load |
| Distance-stream fence instances | **Yes** — the only remaining one that does | maybe | needs the world split into streamable units; and note `SetActive(false)` does **not** reduce load (inactive objects are still deserialised and constructed) |

**The honest summary: the only lever that reduces fence load cost without changing how the world looks is
not loading them — i.e. spatial streaming/partitioning.** Everything else either duplicates geometry or
changes the visuals. Collider representation is a real but small win in a different currency (physics).

## 6. Tools that already exist

| Question | Use |
|---|---|
| **Does a fence block, and does it have a collider?** | Probe `fence-audit` → `artifacts/probes/fence-audit.txt` |
| **Does adding blockers carve the NavMesh?** | Test `BlockerSource_RemovesWalkableAreaAtTheFence` (EditMode, synthetic, seconds) |
| What is in the shipped scene? | Build census → `artifacts/build/scene-shape-<scene>.txt` (runs on every build, changes nothing) |
| What would a merge cost in bytes? | Probe `merge-forecast` → `artifacts/probes/merge-forecast.txt` |
| Family counts, distinct meshes/materials, **instancing flags** | Probe `render-budget` → `artifacts/probes/render-budget.txt` |
| Per-family renderers/colliders/LODGroups | Probe `world-content-census` |
| The load attribution | `docs/load-time-budget.md` |

Probes run through `WorldProbeRunner.QueueProbe("<name>")` and write to `artifacts/probes/<name>.txt` —
**never poll Unity, read the file.** Registry: `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.Registry.cs`.

**`fence-audit` needs no world session except for its NavMesh section.** In the editor world-gen scene
`navMeshTrianglesInSession=0`, so that one section reports `noWalkableNavMeshWithin2m=240 / edgesFound=0` — which
means "there is no NavMesh here", not "fences do not block". Read the section header before drawing a conclusion.

## 7. Traps that cost time here — read before the first edit

0. **The bake needs a catalog this scene does not have.** `FenceNavMeshBakeCompare` (queued A/B of the tile bake)
returns `no WorldBuilderService holds ContentReady tiles in these bounds (2 candidate(s), catalogs=…=0)` against the
open **built** `World` scene: its tile catalog is empty, because tiles are registered by a world build or a running
session. The editor NavMesh bake path cannot be exercised from the shipped scene at all — which is why the carve is
proven by the synthetic EditMode test instead. Do not spend a cycle trying to make it work.

1. **Editing a `.cs` on disk does not recompile it, and the build succeeds anyway.**
   `AssetDatabase.Refresh()` does *not* pick it up either. Force it:
   ```csharp
   AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);   // per changed file
   AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
   ```
   **Verify** by comparing the `.cs` `LastWriteTime` against
   `Library/ScriptAssemblies/Zombera.World.City.Editor.dll`. Seven builds once ran against a 30-minute-old
   assembly. To search a DLL for a string you added, decode it as **UTF-16 at both byte offsets** — offset
   0 alone misaligns half the metadata heap and present strings read as missing.
   **But the DLL's `LastWriteTime` can also lie in the other direction**: measured, `Zombera.Editor.dll` kept a
   9:14:54 timestamp while a type compiled at 9:15 was live in the domain. When the two disagree, ask the domain:
   `reflection-method-find` for the type, or call it.
2. **The first player run after a build is 2–6 s slower** (cold cache for a freshly written 1.7 GB file).
   Discard run 1. Measured on identical content: 15.75 then 13.99.
3. **The editor drifts slower across a long session** (~1.7 s over ~1 hour here). Interleave A/B and
   re-baseline; never compare A-then-B across an hour.
4. **Use the same `settleSeconds` / `-RunSeconds` in both arms** of any comparison.
5. `Scene.IsLoaded` does not exist — it is `scene.isLoaded`.
6. **Every `.cs` stays under 500 lines** and cognitive complexity under 15 (AGENTS.md §2). `WorldProbeCatalog` is
   split one-topic-per-file for exactly this reason; `WorldProbeCatalog.FenceAudit.cs` and
   `.FenceAudit.Measure.cs` are the current example.
7. **The MCP bridge is flaky** — `mcp__unity__*` calls fail with "Failed to invoke … after 10 retries"
   while the retried call often *does* execute. Check `artifacts/jobs/last-job.txt` before retrying —
   **measured here: a `script-execute` that reported failure had in fact run, and run twice, its second
   execution being a no-op only because the script had been written idempotently.** Write editor scripts to be
   idempotent for this reason, and always check the artefact before re-issuing.
   Repair with `powershell -File scripts\Repair-UnityMcpBridge.ps1` (it writes outside the repo).
   A repair hot-reloads the DSH profile and the tool list is briefly **empty**, so a call in that window fails
   with `unknown tool`; wait ~30 s and retry rather than repairing again. Two watchers running at once produce
   enough churn to keep the client unregistered — check for duplicates before starting one.
8. **Never open a 1.78 GB scene through a direct MCP call** — the client re-queues and re-executes ~10×.
   Queue it as an `EditorJobQueue` job instead.
9. **`Physics.OverlapBoxNonAlloc` is still fine in this Unity build** (6000.3.10f1) — no deprecation warning, and
   the blocker path is exercised by the EditMode test on every run.

## 8. Current state

- `artifacts/build/scene-shape.txt` is **deleted** — the build shipping is the unshaped 5.0 GB one at
  **14.45 s**. Nothing is being stripped or merged.
- **`World.unity` is open in the editor** (opened by a queued job to run the forecast). It has **not** been saved,
  and does not need to be: the fence prefab change rolled forward into the loaded instances by itself.
- **Layer 7 is `NavMeshBlocker`** and the fence prefab is on it. Editing that prefab inherits the change to every
  placed piece.
- The fence FBX `isReadable` is **1** on `SM_Fence_modular_D` (from the readability experiment) and is **kept**:
  the bake reads `MeshFilter.sharedMesh`, and the CPU copy is ~20 KB. `SM_WreckedCar`, `SM_Bench01` and the two
  tunnel meshes were also flipped and are equally harmless; revert them if you want the build data exactly as it
  was.
- The **foliage** meshes (`SM_Tree_A/B/C`, `SM_Bush`, 29,703 renderers) were deliberately **left
  `isReadable: 0`**: they sit under multi-level `LODGroup`s, which the merger skips by design, so making
  them readable would have cost memory for no benefit.
- **`StaticMeshMerger` is compiled and present but refuted**; its header says so. Leave it dormant.
- The **143 v1 NavMesh cache tiles are orphaned** and will not be used or cleaned up automatically. Re-baking the
  world-build NavMesh stage replaces them under the new hash.
