# World Builder — River Splines: handoff

Written 2026-09-18 for an engineer with no prior context on this subsystem. Everything below is
read from the code at the cited paths unless it is explicitly marked **MEASURED** (from a log) or
**UNCERTAIN**.

---

## 1. What the system does today, in one paragraph

The world is a 12 km Unity Terrain (Large tier, 144 terrain tiles) built by an ordered stage
pipeline. **Rivers are no longer generated — they are authored.** A single hand-shaped river course
is produced in code (`HydrologySolver.BuildAuthoredRivers`), carved as a ditch into the terrain, and
then rendered by Crest as a spline. Lakes are not separate objects: a lake is a **wide section of the
same spline**, so there is no basin record, spill outlet or waterline fitting. The earlier
flow-accumulation tracer and lake selector were **deleted** — see §7.

---

## 2. Pipeline stages that matter

Execution order is the **array order** in `WorldBuildStageRegistry`, not the enum value
(`Core/WorldBuildStageRegistry.cs:185-254`). The water-relevant chain:

| # | Stage | Line | Produces |
|---|---|---|---|
| 6 | `GenerateBaseLandforms` | `:188` | `LandformField` (heights) |
| 7 | `ReserveCityPads` | `:195` | `CityPads` (frozen flats) |
| 8 | `ErodeLandforms` | `:197` | eroded heights |
| 9 | `SolveHydrology` | `:199` | `HydrologyPlan` (rivers + lakes) |
| 10 | `CarveWaterFeatures` | `:201` | carved heights |
| 15 | `BuildOceanSurfaces` | `:217` | Crest ocean + edge `WaterBody`s |
| 16 | `BuildWaterSurfaces` | `:219` | **Crest river splines** |

Pads must precede hydrology: erosion freezes pad cores, hydrology solves over the already-stamped
flat, and the carve re-asserts the cores after digging (`:190-194`).

---

## 3. The data that flows

```
LandformField            one float[] WorldHeights, 801x801 @ 15 m, origin (-1000,-1000)
  -> HydrologyPlan       Rivers: RiverPolyline[], Lakes: LakeRecord[], plus per-cell
                         WaterClass / SurfaceWorldY / DepthMeters arrays
     -> InlandWaterFootprintPlan   Feature per river RUN: ordered control Points with
                                   CenterXZ, SurfaceWorldY, TargetWetHalfWidthMeters,
                                   BankShoulderMeters, RequestedBedClearanceMeters
        -> Crest spline roots      one GameObject per run, each with N SplinePoint children
```

`RiverPolyline` and `LakeRecord` are `[Serializable]` classes with **public mutable fields**
(`Hydrology/HydrologyPlan.cs:9-32`, `:41-60`) — it is easy to construct them by hand, which is how an
authored course is fed in.

---

## 4. Where the river course comes from

`Hydrology/HydrologySolver.cs`

- `Solve(...)` (`:31`) builds the ocean mask, pad masks, then calls `BuildAuthoredRivers`.
- `BuildAuthoredRivers` (`:120`) — **this is the placeholder authoring point.** It emits ONE straight
  river from map corner to corner along the longest axis, with the middle third widened to
  `LakeWidthMeters` over a ~700 m ramp either side.
- `Densify` (`:170`) inserts points so no two consecutive samples exceed **one cell (15 m)**. This is
  load-bearing: `RasterizeRivers` stamps a **disc per point**, so samples further apart than the disc
  radius leave the course undug and the river renders as a string of beads. This was a real bug.
- The stable id is currently a **constant**: `0x4155544852454452`. Root names are derived from it, so
  name-matching across rebuilds works — but two different rivers would collide. Replace with a hash of
  the source index when a second river exists.
- Pad avoidance: `SplitOnBlocked` (`:230`) splits the course into maximal pad-free runs and keeps the
  longest, reporting `"authored course split by city pads into N runs"`.

**Where a real editor-authored spline must plug in:** replace the body of `BuildAuthoredRivers` with a
read of scene `SplineContainer` knots → `RiverPolyline` (points in **world XZ**, `WidthMeters[]`,
`DepthMeters[]`, `HasOceanMouth`, `OceanMouthXZ`). Nothing downstream needs to change.

---

## 5. The carve

`Hydrology/CarveWaterFeaturesStage.cs` → `Hydrology/HydrologyCarver.cs` → the
`InlandWaterFootprintPlan.*` partials.

- `HydrologyCarver.Carve` (`HydrologyCarver.cs:46`): carve ocean → carve inland → `ApplyInlandBathymetry`
  → `footprint.FitToCarvedField` → refresh distance field.
- A bounded repair loop runs `ValidateCarvedField` / `ValidateCrestRibbon` / `RepairCrestRibbon`
  up to 4 passes (`CarveWaterFeaturesStage.cs:198-200`).
- **Depth model today** (`HydrologyProfile`): `followTerrain: 1` makes the water surface follow the
  ground, and `ditchDepthMeters: 5` is the uniform ditch depth. `EnforceRiverHeights` is **skipped**
  when `followTerrain` is set, because "monotonic descent" and "uniform-depth ditch" are mutually
  exclusive — you can have one or the other (`InlandWaterFootprintPlan.Core.cs`).
- `RasterizeRivers` stores `plan.SurfaceWorldY[i] = field.WorldHeights[i] - ditchDepth`, so
  `bed = surface - clearance` excavates exactly the ditch depth. Previously surface == ground and the
 2 m ditch depth only appeared by coincidence between two unrelated passes.

**MEASURED on the last build:** repair pass 1 reports **454 footprint issues** and needs all 4 passes
to converge. This is most of the carve's cost.

---

## 6. The Crest spline rendering — THIS IS THE FRAGILE PART

`Integration/Crest/`, driven by `CrestWorldWaterRenderer.BuildSurfaces` (`:31`).

### Components attached to every root

`CrestInlandSplineFactory.Build` (`:96`) adds, matching Crest's documented inland recipe:

| Component | Purpose |
|---|---|
| `Spline` | the course |
| `RegisterHeightInput` | water level from the spline |
| `RegisterFlowInput` | flow along the spline |
| `ShapeFFT` | waves propagating along it |
| per-point `SplinePointData` / `SplinePointDataFlow` / `SplinePointDataWaves` | radius multiplier, flow velocity, wave weight |

**CRITICAL INVARIANT:** each control point becomes **FOUR GameObjects**. So transform count ≈
`4 × control points`. See §8.

### Reconcile, do not rebuild

As of this session the renderer **does not clear and rebuild**. `CrestInlandWaterReconciler.Reconcile`
(`CrestInlandWaterReconciler.cs:54`) matches existing roots **by name**, updates them in place via
`CrestInlandSplineFactory.Update` (`:130`), creates only what is missing, and destroys only roots the
plan no longer wants.

- `CrestRiverSplineBuilder.BuildRiverSpecs` (`CrestRiverSplineBuilder.Specs.cs:28`) produces the
  desired roots as data, reusing the same `BuildOrderedPositions` the old spawn path used — so the two
  cannot drift.
- Root naming: `Run_XX_<runId>` using the **ordered** run index (stable across rebuilds, unlike a
  filtered counter).

### ⚠ Dead code that will mislead you

`CrestWorldWaterRenderer.SpawnRivers` (`:147`) is **no longer called** from `BuildSurfaces`.
`CrestRiverSplineBuilder.SpawnRivers` (`:64`) and `SpawnLogicalRiver` (`:103`) are now unreachable,
but both are **public/internal so they compile with no warning**. If you edit them expecting the river
to change, nothing will happen. Either delete them or wire them back deliberately.

### ⚠ Another trap

`CrestGeneratedInputCleanup.OnDestroy` (`CrestGeneratedInputCleanup.cs:9`) times and logs per-root
teardown — but the component is **never attached to anything** (zero references). Its `[CrestCleanup]`
log never prints. Do not rely on it for diagnostics.

---

## 7. What was deleted (do not go looking for it)

Removed this session, ~2,900 lines across 14 files:

- `RiverNetworkBuilder.cs` + `.Outlets.cs` + `.Presentation.cs` — outlet selection, upstream tracing,
  tributary attachment, meander
- `LakeExtractor.cs`, `ConnectedLakeSelector.cs`, `LakeOutlineBuilder.cs` — lake invention
- `HydrologyRiverFilter.cs`, `HydrologyRiverDiagnostics.cs`
- `RiverRoutePlanner.cs` + `HydrologySolver.SingleRiver.cs` — an earlier "longest single river" search
- 3 probe files (`river-route`) and the tests of the above

**Why:** all of it answered *"where should the water go?"*, which is now answered by authoring. The
carve never cared where the polyline came from.

`HydrologyProfile` went from **57 serialized fields to 6 authored ones**:
`seaLevelWorldY`, `cellSizeMeters`, `riverWidthMeters`, `lakeWidthMeters`, `edgeBurialMeters`,
`maxWaterSurfaceElevationAboveSeaMeters` — plus a carve/city group and the road-crossing gates.

---

## 8. Performance — solved and UNSOLVED

### Solved

The stage's cost was **destroying the previous build's water**, not building new water. The reconciler
plus building the spline hierarchy **inactive then activating once** removed it:

| | before | after |
|---|---|---|
| `clear` | 190,616 ms | 0 ms |
| `spawnRivers` | 197,574 ms | 327–421 ms |
| `BuildWaterSurfaces` | 197,913 ms | **577–766 ms** |
| whole build | ~215,000 ms | **22,497 ms** |

**Root cause of the 197 s:** Crest rebuilds its spline input data on every change while a spline is
active, so adding 70+ points to a live root paid that rebuild per point. Evidence that this is not
plain object cost: in the *same stage*, a full-map depth render took **144 ms** while creating ~283
spline transforms took **197,574 ms**.

### ⚠ UNSOLVED — and the most important open question

**The same stage, same code, same ~280 transforms, has measured: 577 ms, 24,677 ms, 94,465 ms and
197,574 ms.** A ~300× spread.

The reconciler is provably working (steady state logs `created=0 updated=1 removed=0`, `clear=0ms`),
and the point count is ~280 in every case. **Do not trust a single fast run** — the 94 s figure was
observed by the operator *with the reconciler already active*.

If you chase one thing, chase this variance. Candidates worth ruling out, none confirmed:

1. Editor/domain-reload state interacting with Crest's edit-mode LOD; the 197 s runs followed a
   domain reload.
2. GC pressure — `ResetGeneratedWorld` destroys **144 terrains** immediately before this stage.
3. `Spline.UpdateSpline()` or `EnableEditModeLodInput` doing a global rebuild whose cost depends on
   how many spline inputs are registered with the ocean renderer.
4. Something outside this code entirely (machine load).

The instrumentation to investigate is already in place — `[CrestWater] inland build …` and
`[CrestWater] reconcile: … points=N transforms=N pointSpacing=…` lines in `Editor.log`.

### Current whole-build cost (last measured, `ok=true`, 22,497 ms)

```
CarveWaterFeatures  10,856 ms   <- now the top cost
BuildOceanSurfaces   4,066 ms
ErodeLandforms       1,888 ms
AllocateTerrainGrid    827 ms
BuildWaterSurfaces     586 ms
```

---

## 9. Key config, and a gotcha that cost real time

`Profiles/WorldWaterProfile.cs`

| Field | Value | Notes |
|---|---|---|
| `minPointSpacing` | 300 | **the cost knob** — was 16 |
| `maxPointSpacing` | 500 | was 128; `EnforceSpacing` subdivides anything longer |
| `riverSplineRadius` | 40 | rendered width; must match the carve width |
| `riverHeightRadius` | 40 | also a width — how far the level surface is carried |

`Profiles/HydrologyProfile.cs` (asset `Assets/02_Shared/ScriptableObjects/World/Profiles/HydrologyProfile.asset`)

| Field | Value |
|---|---|
| `seaLevelWorldY` | 0 |
| `cellSizeMeters` | 15 |
| `riverWidthMeters` | 40 |
| `lakeWidthMeters` | 200 |
| `edgeBurialMeters` | 4 |
| `maxWaterSurfaceElevationAboveSeaMeters` | 950 |
| `ditchDepthMeters` | 5 |
| `followTerrain` | ON |

**GOTCHA — the one that wasted the most time in this session:** a `[SerializeField]`'s **class
initializer does nothing if the asset already holds the key**, and conversely an asset **without** the
key keeps the initializer. `minPointSpacing`/`maxPointSpacing` were absent from
`WorldWaterProfile.asset`, the initializers said 16/128, and the live value was 16/128 — while I was
editing a *different* constant (`InlandWaterFootprintOptions.PresentSpacingMeters`) that production
never reads, because `FromWater()` overrides it. **Always confirm the live value, do not infer it.**
The reliable way to read a live value is the `type-get-json-schema` / reflection tools over MCP, or
the profile's own inspector.

**Also note:** `bankShoulderMeters` and the other bank/bed knobs live on
`RiverCarveTuningProfile` (asset `RiverCarveTuning.asset`), which **overrides** matching
`HydrologyProfile` values. `HydrologyProfile.CarveShoulderWidthMeters` now resolves from that asset.
Editing the hydrology profile's old twin has no effect.

---

## 10. How to run and observe

The editor drives all of this. **Do not run real work inside an MCP call** — the client re-queues and
re-executes slow calls ~10×. Queue a job and read the artifacts:

```powershell
# MCP CLI is the transport; the DSH bridge must be re-stamped after every Unity restart
pwsh -File scripts\Repair-UnityMcpBridge.ps1

# queue a full build (returns immediately; job runs on EditorApplication.update)
unity-mcp-cli run-tool reflection-method-call --input-file <json requesting
    Zombera.Editor.CoastIterationLoop.QueueFullStep>

# read results
artifacts/jobs/last-job.txt        # ok=, totalMs=, per-stage ms, console problems
artifacts/coast-loop/last-step.txt # stage log
%LOCALAPPDATA%\Unity\Editor\Editor.log   # [CrestWater] and repair-pass detail
```

Useful queued entry points on `Zombera.Editor.CoastIterationLoop`:
`QueueFullStep()` (Reset→BuildWaterSurfaces), `QueueToCarve()` (stops before the expensive water
stage), `QueueLandformOnly()` (**7 s** — terrain shape only, ideal for iterating on carve geometry).

**A cheap iteration tip:** `QueueLandformOnly` builds the landform field in ~7 s versus ~22 s for the
full step. For carve/spline questions it is usually the whole answer.

---

## 11. Constraints the code enforces

1. **`HydrologyTopologyValidator` throws** unless every `MainStem` has an ocean mouth. An authored
   course therefore needs `HasOceanMouth = true` at its downstream end.
2. **Trench and ribbon must agree.** A Crest ribbon wider than its carved trench spreads over undug
   ground and the banks bury it (`CrestRiverSplineBuilder.cs:198-201`). Carve width and
   `TargetWetHalfWidthMeters` must match.
3. **`RasterizeRivers` drops any cell above `maxWaterSurfaceElevationAboveSeaMeters`** silently,
   narrowing the channel. With an authored course drawn over high ground this looks like a broken
   carve rather than a rejected course.
4. **Rivers currently force `uniformSplineRadius: true`**, so every point's `RadiusMultiplier` is 1 and
   the root radius IS the width. Crest's machinery *can* vary width per point
   (`CrestInlandSplineFactory` passes `settings.UniformSplineRadius` through to
   `ResolveRadiusMultiplier`) — lakes used to. Turning it off for rivers is what would let a single
   spline taper naturally rather than only stepping at the lake.

---

## 12. If you only read one section

River splines are authored, carved and reconciled in place. The pipeline is sound and the 197 s
pathology is fixed. **The open problem is the unexplained 300× performance variance on identical
work** (§8), and the most likely place to look next is the interaction between Crest's edit-mode LOD
registration and how many spline inputs are alive — because the *only* consistently cheap operation in
that stage is the depth render.
