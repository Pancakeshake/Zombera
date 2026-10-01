# Static NavMesh blockers — making fences something units path around

Written 2026-09-30, after measuring why "we are walking straight through the fences" was true. The fence-specific
history and the load-time context are in `docs/handoff-fences.md`; this file is the system reference.

---

## 1. The contract

```
Terrain (and allowlisted tunnel floors)  ->  the WALKABLE surface
Static blockers on the blocker layer     ->  NOT-walkable geometry cut out of it
```

A blocker only ever **removes** walkable area. It never adds a surface to walk on, so a misconfigured blocker can
close a route but can never invent one.

| Piece | Where |
|---|---|
| Collection + shape | `Assets/01_Game/02_World/Streaming/StreamingNavMeshBlockerSources.cs` |
| Called from | `StreamingNavMeshTileService.BuildNavMeshSources` (`StreamingNavMeshTileService.BakeSync.cs`) |
| Membership | layer **7 `NavMeshBlocker`** (`StreamingNavMeshTileService.NavMeshBlockerLayer`) |
| Server fields | `includeNavMeshBlockerSources`, `navMeshBlockerLayerMask`, `navMeshBlockerArea` on `StreamingNavMeshTileService` |
| Cache key | all three are folded into `ResolveNavMeshCacheSettingsHash`, and `NavMeshCacheVersion` is 2 |

## 2. Why membership is a layer

`Physics.OverlapBoxNonAlloc` over the tile's bounds with a layer mask is one call and needs no world walk. The
alternative - "every collider in the scene" - would silently bake buildings, street furniture and every parked car
into the NavMesh, which is a design change nobody asked for and is expensive into the bargain.

**A blocker belongs on layer 7 when it should stop a unit and should NOT be walked over.** A doorway, a low kerb,
a ramp or an enterable building interior must stay OFF that layer or the bake will wall it up.

## 3. Why the bake thickens a blocker, and the collider does not

Recast rasterises sources into voxels of roughly `voxelSize` (about 0.17 m at this project's agent settings) and
then erodes the result by the agent radius. A fence panel is authored **0.29 m** thick, which is thin enough that
its survival in the heightfield is an implementation detail rather than something to rely on.

So `ThickenedBlockerSize` widens the box along its **thinnest axis** to `NavMeshBlockerMinThicknessMeters`
(0.6 m) - and only that axis, so a chunky prop is never inflated for no reason.

**The physics collider is deliberately NOT thickened.** It stays at the authored 0.29 m, because a 0.6 m collider
would hold the player 0.15 m away from a fence they can see and are standing against. A bake shape has no such
consequence: it exists only inside Recast. Keeping the two representations separate is the whole reason blockers
read the `MeshFilter`/`BoxCollider` themselves instead of taking the physics collider as the navigation shape.

## 4. How it is verified

Two EditMode tests, both synthetic - no world session, no 1.78 GB scene load, no baked tile cache:

`Assets/Tests/Editor/WorldSessionLoad/FenceNavMeshBlockerTests.cs`

| Test | What it proves |
|---|---|
| `BlockerSource_RemovesWalkableAreaAtTheFence` | Bakes a flat ground box alone, then with the fence blocker, and asserts the fence's position is walkable in the first arm and **not** walkable in the second. It drives the production `AppendNavMeshBlockerSources`, so it cannot pass while the service does something else. |
| `BlockerSource_ThickensAPanelToASizeTheBakeCanUse` | The source that comes out is at least 0.5 m at its thinnest, i.e. the rework that made a 0.29 m panel usable is still there. |

Run them with `mcp__unity__tests-run` (`testMode: EditMode`, `testAssembly: Zombera.Tests.WorldSessionLoad`) after
`SceneDirtiness.ClearForTests(...)` - the Test Runner refuses to start while the open scene is dirty, and every
world build leaves `World_Gen.unity` dirty.

There is also `FenceNavMeshBakeCompare` (`Tools ▸ World ▸ Fences ▸ NavMesh Bake A/B`), which bakes one scoped tile
set twice - blockers off, then on - and compares aggregate NavMesh triangles. **It cannot run against the shipped
`World` scene**: its tile catalog is empty there (`catalogs=…=0`), so it reports `INCONCLUSIVE: an arm baked no
tiles`. Keep it for a scene whose catalog has ContentReady tiles; the synthetic test is what covers the behaviour.

## 5. Cost, and where to look if a tile bake gets slow

Every blocker inside a tile becomes its own `NavMeshBuildSource`, and Recast consumes all of them per tile. A city
tile holding a few thousand fence panels is therefore a few thousand sources. The collection itself is one physics
query; the bake is the cost.

- The query buffer is `BlockerQueryBuffer` (4096 colliders). **Overflow is reported, never silent** - a truncated
  blocker set leaves holes a unit walks through, which looks identical to "the blocker system does not work".
- Watch `tileBakeSpikeWarningMilliseconds` (120 ms) and `perAgentBakeSpikeWarningMilliseconds` (80 ms) in the
  console. If a tile bake crosses them, the fix is a build-time spatial index of blockers per tile, **not** a wider
  runtime scan.
- `useTileLocalTerrainSourcesOnly = false` is the tempting wrong turn. Adapting `NavMeshBuilder.CollectSources`
  with a layer mask would bake **buildings and every prop** as area holes - a design change well beyond fences, for
  a multi-second Recast pass.

## 6. Cache invalidation, and the one consequence to expect

The cache file name carries a settings hash that folds every geometry-affecting input, plus `NavMeshCacheVersion`.
`NavMeshCacheVersion` was bumped **1 → 2** when blockers were added, because a v1 tile was baked from terrain alone
and serving one would hand a session a fence-free NavMesh - a failure indistinguishable from the fix not working.

**Consequences, both expected:**

- `NavMeshCacheSettingsHashTests.CacheHash_MatchesTheHashEncodedInTheShippedFileNames` **fails** until the cache is
  re-baked. That is the test doing its job.
- The 143 v1 tiles are orphaned (they are not deleted automatically), and the next world-build NavMesh stage
  re-bakes all 144 tiles at ~2-2.7 s each.

## 7. Adding another blocker family

1. Put the prefab's collider GameObject on layer 7.
2. Make sure the collider is **enabled**, not a trigger, and **not on the terrain itself** (Unity refuses a
   `MeshCollider` on a terrain and warns once per terrain).
3. If the family is placed by the world-build pipeline, confirm the stage runs **before** the NavMesh stage in
   `WorldBuildStageRegistry` - the bake reads the layer at bake time, so a family placed afterwards is invisible to
   it.
4. Re-bake the NavMesh tile cache.
