# Handoff — buildings do not block navigation (walking into houses)

Written 2026-09-30, immediately after the fence fix landed and the next symptom was reported: *"other nav issues are
being able to walk into houses"* (fences confirmed fixed by the same tester).

> **RESOLVED 2026-10-01. §0 is the outcome, the root cause and the exact steps to apply it. Sections 1–7 keep the
> original investigation; §3's "the shell has a doorway" reading was WRONG and §0 says why.**

Read `docs/navmesh-blockers.md` first — this file assumes that system and only describes what is different about
buildings. `docs/handoff-fences.md` is the fence-side history.

---

## 0. What was actually wrong, what was changed, and what is still owed

### The gap, confirmed from the prefab files

It is the **collider**, not the terrain, and it is the same gap fences had one layer down. Measured on the 26 shipped
proxy prefabs before the fix:

```
BoxCollider: 1   MeshCollider: 0   GameObjects on layer 7: 0
```

`StreamingNavMeshTileService.AppendNavMeshBlockerSources` collects blockers by **layer** (`Physics.OverlapBoxNonAlloc`
against `1 << 7`). A building's only collider was a root `BoxCollider` on **layer 0**, so no part of any building was
ever a NavMesh build source. Measured in the world: `colliders=4506 onBlockerLayer(7)=0`.

### The change

| # | Change | Where |
|---|---|---|
| 1 | A `ProxyShellBlocker` child carrying a **non-convex `MeshCollider` on layer 7**, referencing the shell mesh | `Assets/Editor/StreamedCityProxyGeometryHelper.ShellBlocker.cs` (new) |
| 2 | The bake calls it instead of `EnsureProxyRootCollider`, and **removes** the footprint `BoxCollider` | `Assets/Editor/BuildingProxyBaker.cs:175` |
| 3 | Same, for the second proxy path | `Assets/Editor/StreamedCityProxySwapTool.ProxyBuilder.cs:104` |
| 4 | An in-place pass over the existing 26 prefabs, so the 4,506 placed clones roll forward **without regenerating anything** | `Assets/Editor/StreamedCityProxyBlockerTool.cs` (new; menu `Tools ▸ World ▸ Buildings ▸ Apply Shell Blockers To Proxies`) |
| 5 | **`NavMeshCacheVersion` 2 → 3**, and the 286 stale cached tiles deleted | `StreamingNavMeshTileService.NavMeshCache.cs`; `Assets/Editor/NavMeshCacheInvalidationTool.cs` (new) |
| 6 | An unrelated spawn defect found on the way — see §0.5 | `Assets/01_Game/02_World/Bootstrap/PlayerSpawner.SpawnPipeline.Restore.cs` |

### 4 and 5 are both required, and 5 is the one that was missing

**A geometry change is not live until the cache version moves.** The service loads a baked tile from `Resources`
whenever one exists under the name it computes, and only runs Recast when that lookup MISSES. So with
`useBakedNavMeshCache = true` (the default), the collider fix had **no observable effect at all**: the player still
walked through houses, with the prefabs provably correct on disk. Measured before the bump:

```
286 cached tiles, two hashes on disk
tile_0_0 -> tile_0_0_a0_414935a8.asset   <- the hash the runtime computes TODAY
tile_1_1 -> tile_1_1_a0_414935a8.asset
tile_2_2 -> tile_2_2_a0_414935a8.asset
```

Every tile being stood on had a bake-time NavMesh cached **from before any building was a blocker**, and it was
being served instead of baked. This is the failure the fence fix hit at version 1→2, one turn of the same screw.

**Expect `NavMeshCacheSettingsHashTests.CacheHash_MatchesTheHashEncodedInTheShippedFileNames` to be SKIPPED, not
red**, until the next bake writes v3: the cache folder is now empty, and the test ignores an empty cache by design
(`Assert.Ignore`, not a pass). Once a bake runs it will assert again — and it is worth keeping an eye on, because a
folder holding TWO generations fails it and buries a real mismatch in expected noise. That is why the invalidation
tool deletes rather than only orphaning.

**Sequence to make any future blocker change live:**

1. Change the geometry (prefab, layer, collider).
2. Bump `NavMeshCacheVersion`.
3. `Tools ▸ World ▸ NavMesh ▸ Invalidate Baked Tile Cache` (deletes the now-orphaned files).
4. Re-run the world-build NavMesh stage, or let the runtime bake on a miss.


**Two details are load-bearing, and both are recorded because getting either wrong produces a silently identical
failure:**

- **The collider's GameObject carries no `MeshFilter`.** `TryBuildBlockerSource` reads a `MeshFilter` *before* it
  reads the collider. Attaching the collider to the shell renderer — the obvious place — would bake that renderer's
  mesh and leave the collider as decoration. A bare child has exactly one answer.
- **The shell mesh is readable.** Verified on all 26 (`isReadable=True`), which is what makes a `MeshCollider`
  possible at all. `_ProxyMeshes.asset` meshes are written through `AssetDatabase.CreateAsset`, so this is a property
  of that write, not a design choice — re-check it after any proxy re-bake.

### The box is removed, not kept alongside

It blocked the player from a building they are meant to walk into through the door, and it was on the wrong layer for
navigation anyway. The shell is now the building's collision **and** its bake shape — the same statement made once
instead of twice.

### Applying it: already done, and re-runnable

The 26 shipped prefabs were updated **in place**; the `World` scene does **not** need regenerating for the placed
proxies to gain collision and blocking, and the scene does not need saving. Verified on disk afterwards:

```
total=26  needingAttention=0     (0 BoxCollider, exactly 1 MeshCollider, >=1 GameObject on layer 7, in every prefab)
```

Regenerating the world also works — change #2/#3 are in the generator, so freshly baked proxies come out correct.
The in-place tool is idempotent; re-running it replaces the blocker rather than stacking a second one.

### 0.5 The spawn defect found on the way (fixed, unverified in a session)

`TryResolveProvisionalSpawnPose` fell back to `ResolveDefaultSpawnPosition()` whenever the city spawn was not ready,
which **bypassed `alwaysSpawnInCity` entirely**. Measured in a play session: `ResolveMainSpawnPosition` correctly
reported `waiting for a city spawn (CityTerrainNotReady)` and the provisional path then placed the player at
`(500.00, 64.69, 500.00)` on a world whose city spawn is `(9734.10, 31.58, 7973.00)` — **9.2 km apart, in wilderness**,
with nothing logged as a fault. The guard added there returns false instead, which
`GameManager.EnsureProvisionalPlayerRegisteredForWorldInit` already tolerates (it warns and continues). **Not yet
verified in a play session.**

### What is still owed

1. **A re-bake and a play session**, which is the only thing that proves any of this: units path *around* a building
   instead of through its wall, the player cannot walk through a wall, and the doorway is still usable. §0's
   sequence is the three steps — the collider fix is inert until the cache is re-baked.
2. **The bake cost.** Every blocker is its own build source per tile. Fences added 51,510 of them; buildings add
   4,506, but each is a ~18k-vertex shell mesh rather than a 12-triangle box, so this is more Recast work per source,
   not less. Watch `tileBakeSpikeWarningMilliseconds` (120 ms).
3. **The fully-assembled building, when it is swapped in.** `StreamedCityBuildingProxySwap` replaces the proxy with
   the full prefab within `proxySwapDistanceMeters` (10 m), and the assembled prefabs contain **no colliders at all**.
   The in-place pass does not touch them. On the shipped `World` scene this is inert (its 4,506 placed buildings are
   proxies with no swap component), but in a streamed session a swapped-in building has neither collision nor a
   blocker. If that matters, it is the same fix applied to
   `Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete` — see §5.

---

## 1. The cause is the same gap fences had, one layer down

`StreamingNavMeshTileService.BuildNavMeshSources` bakes the tile's **terrain** plus allowlisted tunnel floors, plus
static blockers **on layer 7 `NavMeshBlocker`**. The fence prefab is on layer 7. Nothing else is.

Measured with the new `structure-audit` probe against the regenerated world:

```
buildingsContainers=453 buildingInstances=4506
[blocker layer membership, ALL instances]
  colliders=4506 onBlockerLayer(7)=0 instancesWithAnyBlockerCollider=0
  ZERO: no building collider is on the blocker layer, so the NavMesh bake cannot be seeing buildings at all.
```

**And the source buildings have no colliders to move.** Every one of the 26 assembled prefabs under
`Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete` contains only `Transform` (10248),
`PrefabInstance` (8902), `GameObject` (1346), `MeshFilter` (900) and `MeshRenderer` (290). **Zero** `BoxCollider`,
**zero** `MeshCollider`, **zero** of any collider class.

So a building's only collision anywhere in the world is the proxy's single `BoxCollider`, added by
`StreamedCityProxyGeometryHelper.EnsureProxyRootCollider` at bake time. Measured: it covers the whole shell
(collider volume / shell volume = **1.000** on 120 of 120 sampled).

## 2. What each placed building actually is

```
renderers per building: 2=120          (every sampled building)
directChildren per building: 3=120
renderer child names: ProxyMesh_Interior=120, ProxyMesh_Shell=120
shadowCastingMode: Off=240
multiMaterialRenderers=240
colliderTypes: BoxCollider=120
footprint (larger of X/Z): mean=17.39m min=15.30m max=30.31m | mean height=14.24m
instances with a door anchor (StairSocket/Door/Entrance): 120 of 120
```

- **Shell and interior are separate merged meshes**, split by the generator's own hierarchy
  (`BuildingInteriorClassifier` reads `Floors/Floor_*`, `Ceilings`, `Walls/Internal`), so the interior's cull LOD
  is a real shell/interior split and not a material guess.
- **Every building has a `StairSocket_NN`** — recreated deliberately by `BuildingProxyBaker.RecreateStairSockets`
  because *"door-path generation still finds path origins on proxy prefabs"*. That is the door anchor.
- Only 2 renderers per building, because the proxy collapses every part into one submesh per material (8 shell
  submeshes, 7 interior submeshes on the models sampled).

## 3. The shells are NOT watertight solids — measured, and this reading was WRONG

> **CORRECTED 2026-10-01.** The measurement below is real (a 2.60 m bare run in the wall ring at 1.2 m) but the
> CONCLUSION drawn from it — "that gap is the doorway" — is not. `building-shell-geometry` swept the same ring at
> 0.15 m, 0.6 m, 1.2 m, 1.8 m, 2.4 m, 3.0 m and 4.0 m and found a gap of **2.5–3.0 m at every one of them**, on all
> 26 proxies, with a residual that tracks height almost exactly (2.50 / 2.00 / 2.60 / 1.40 / 1.40 / 2.00 / 3.00 m).
> A doorway closes above the door head; this does not. It is a full-height opening — an arch or recess — and the
> distance from the StairSocket door anchor to the gap is 2.65–19.77 m depending on the model, so on most of them it
> is not the door either.
>
> **It does not change the fix.** A shell blocker leaves whatever openings the model has, exactly as intended; the
> question of whether a 2.5 m opening should be walkable is a level-design question, not a blocker one, and
> `DoorBlocker` remains the mechanism for closing a door. What the correction does change is the claim: this file
> previously asserted the opening WAS the door and that baking the shell therefore leaves the house enterable
> *through the door*. Unproven. **Confirm it in the play session.**
>
> `artifacts/probes/building-shell-audit.txt` also concludes "every shell presents a UNIFORM wall ... the geometry has
> no doorway", and that reading is **wrong too** — its rays hit COLLIDERS, and a proxy's only collider was the
> full-footprint box, so it measured the box. Two probes answered the same question with opposite results because one
> measured colliders and the other measured mesh vertices, and neither said which. Read the units before the verdict.

`BuildingShellDoorwayTests` cuts each proxy's shell mesh with a horizontal plane at 1.2 m and measures the longest
stretch of the footprint perimeter with no wall crossing on it:

```
tested=26 withOpening=26 closed=0 unreadableOrSkipped=0
  CityCore_SkyScraper_6x4_2_b9c99265_Proxy  perimeter=60.0m crossings=536 longestGap=2.60m  <- OPENING
  Commercial_4x4_07be3647_Proxy             perimeter=48.0m crossings=448 longestGap=2.60m  <- OPENING
  ... all 26 report longestGap=2.60m
```

**A 2.60 m gap against a domestic doorway of ~0.9 m.** The uniform figure across every model is the tell: this is
the door hole plus the wall ends around it, not a random modelling accident. A closed wall ring would show well
under a metre.

This is why "bake the shell as a blocker" is the RIGHT shape of fix and the earlier caution against it was wrong:
the opening the player is meant to walk through is genuinely there in the geometry, so baking the shell leaves the
doorway open instead of sealing it.

## 4. The door itself already has a blocking mechanism — it just has no NavMesh to act on

There is a complete door-open/close navigation system in the project:

| Piece | Role |
|---|---|
| `DoorController` (on a `DoorPanel`) | the door leaf's open/closed state |
| `DoorBlocker` | sits on the door leaf, toggles a `NavMeshObstacle` in **carve** mode on a sibling `DoorBlockerNode` — closed door carves a hole so agents cannot path through; open door disables it and agents walk through |
| `DoorInteractor` | player-side interaction |
| `DoorHealth` / `DoorBlockerNode` | damage and the non-rotating carve anchor |

So the intended behaviour is already "solid walls, a door that opens". What is missing is not the door — it is that
**buildings were never in the NavMesh at all**, so there was nothing for a closed door to block and nothing to stop
a unit walking through a wall.

## 5. Where the fix belongs — the source, per the generator owner

The world is regenerated from the building generator, so a scene-only patch is throwaway. The chain is:

```
assembled building prefab  (26, no colliders)
   └─ BuildingProxyBaker.TryBuildProxy
        ├─ StripToVisualHierarchy
        ├─ StreamedCityProxyGeometryHelper.TryCollapseMeshRenderersSplit   -> ProxyMesh_Shell / ProxyMesh_Interior
        ├─ AddInteriorCullLod                      (60 m)
        ├─ RecreateStairSockets                    (door anchors)
        └─ RemoveAllColliders + EnsureProxyRootCollider   <- the full-footprint BoxCollider
```

### Recommended change (one place, both representations)

> **DONE 2026-10-01** — see §0. Implemented as `EnsureProxyShellBlocker` rather than by changing
> `EnsureProxyRootCollider`, because the collider's GameObject must carry **no** `MeshFilter` (the bake reads a
> `MeshFilter` before it reads the collider) and the footprint box had to go rather than be kept.

In `StreamedCityProxyGeometryHelper.EnsureProxyRootCollider` (or its call site in `BuildingProxyBaker.TryBuildProxy`):

1. **Replace** the full-footprint `BoxCollider` with a collider on the **shell geometry**, on layer 7
   `NavMeshBlocker` — the shell renderer already carries the merged mesh, so a non-convex `MeshCollider` gives Recast
   the walls, the roof and the door hole exactly as modelled.
2. Keep the interior mesh **out** of the blocker layer: it is floors and partitions, and blocking it would wall off
   the inside.
3. Do the same for the **fully-assembled buildings**, which replace the proxy within
   `proxySwapDistanceMeters` (10 m, `StreamedCityCatalog.proxySwapDistanceMeters`) — that close range is where the
   player actually walks into a wall, so a proxy-only fix would leave the near case broken. **NOT DONE** — see §0,
   "what is still owed". The assembled prefabs under `Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete`
   contain zero colliders, so the same two-line rule applies there, once per shell renderer.

### Two risks, both testable before a rebuild

- **Thin walls and Recast erosion.** `NavMeshBlockerMinThicknessMeters` (0.6 m) currently applies only to box
  sources; a mesh source is taken as authored. A wall thinner than the agent radius can be eroded away and leave no
  obstacle. If the carve comes out patchy, the fix is a box source per wall run rather than a mesh.
- **Which wall is the door.** The 2.60 m gap was called the doorway here; §3's correction shows it is a full-height
  opening rather than a door head. A `MeshCollider` on the whole shell leaves whatever the model has, which is the
  intended behaviour, but **whether the result is a sensible way in is a level-design question that a play session
  has to answer, not an assumption to carry.**

## 6. Tools added for this

| Question | Use |
|---|---|
| Is any building collider on the blocker layer? what does a building carry? how far is the NavMesh boundary from it? | Probe `structure-audit` → `artifacts/probes/structure-audit.txt` |
| What is the proxy made of, and is anything on the blocker layer? | Probe `building-shell-audit` → `artifacts/probes/building-shell-audit.txt` |
| Is the shell mesh READABLE (can it be a MeshCollider at all), where is its opening, and does that opening close above the door? | Probe `building-shell-geometry` → `artifacts/probes/building-shell-geometry.txt` |
| Does the shell geometry have a door opening? | Test `BuildingShellDoorwayTests` (EditMode, seconds) |
| Apply the shell blocker to the shipped proxies, in place | Menu `Tools ▸ World ▸ Buildings ▸ Apply Shell Blockers To Proxies`, or `StreamedCityProxyBlockerTool.ApplyToAllProxies()`; the report lands in `artifacts/probes/proxy-shell-blockers.txt` |
| Open the built world and run a probe against it, as a queued job | `SceneProbeJob.QueueOpenThenProbe("<probe>")` |

**`SceneProbeJob` exists because the editor is usually sitting on `Boot`, not the built world.** It opens the
1.87 GB scene inside an `EditorJobQueue` job — never through a direct MCP call, which the client would re-queue and
re-execute about ten times. It deliberately does **not** queue the probe from inside its own job: a job cannot queue
a job, and the attempt fails with *"An editor job is already queued or running"*. Call the probe straight afterwards
with `WorldProbeRunner.QueueProbe(...)`; the scene stays loaded.

## 7. Traps confirmed again in this session

- **A process listing that greps for its own command line matches itself.** Every "watcher" hunt in this session
  first reported phantom watchers, because the probe command contained the string it was searching for. Filter by
  `Name -eq 'powershell.exe'` **and** `-File <script>` **and** exclude `$PID`.
- **`BuildingProxyDoorwayTests`'s first version was wrong and proved nothing.** It sampled the NavMesh at a
  building's centre and read "a polygon is there" as "enterable" — true for all 26 proxies, including ones whose
  only collider is a solid box. `SamplePosition` snaps to the nearest polygon, so the reading was really "somewhere
  within the search radius there is walkable ground". Measuring the geometry (section 3) is what actually answered
  it.
- **A shell baked alone produces no NavMesh at all.** Walls are vertical, so Recast has no walkable surface to
  produce and every sample misses. Any test that bakes "just the walls" to ask whether a doorway exists will report
  a false negative; bake the interior too, or measure the geometry.
- **`mcp__unity__*` timeouts keep being cosmetic.** A `script-execute` that reported "Failed to invoke … after 10
  retries" had run, twice; a probe queue that timed out had queued. Always read `artifacts/jobs/last-job.txt` and
  `artifacts/probes/<name>.txt` before re-issuing.
