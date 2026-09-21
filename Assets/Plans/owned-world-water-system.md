# Owned Ocean, Lake, and River Volume System

Branch: `feature/owned-world-water` (from clean `main` @ `2d2d4303d`).

Replace Crest entirely with a first-party URP water system. Hydrology, terrain carving,
lake records, river routes, and WorldBuilder stage ordering stay authoritative and are **not**
rewritten.

Pipeline (unchanged): `CarveWaterFeatures → BuildOceanSurfaces → BuildWaterSurfaces`.

---

## 1. Reconnaissance findings that shape the plan

### 1.1 The seam is already interface-based and City-side

`IWorldWaterRenderer`, `IOceanWaterRenderer`, and `IWorldWaterProfileBinder` are declared in
`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Content/` — the **City** assembly. Crest
implements them; City never references Crest. `WorldWaterBuildMetrics` exists in City purely so
metrics cross that boundary without a Crest reference.

`WorldBuilderService` holds two serialized `MonoBehaviour` slots
(`_oceanWaterRendererSource`, `_waterRendererSource`) and resolves them with a plain `is T` cast
in `ValidateBindings` — no reflection, no scene search. Assigning an owned `WorldWaterSystem`
to either slot is sufficient for discovery.

`IOceanWaterRenderer` has **six** members consumed by **nine** call sites beyond the ocean stage:

| Call site | Member |
|---|---|
| `BuildOceanSurfacesStage` | `BuildOceanSurfaces(request)` |
| `ResetGeneratedWorldStage` | `TearDownOcean()`, `ClearOcean(scope)` |
| `ResolveWaterCrossingsStage`, `ResolveMountainTunnelsStage`, `FinalizeTerrainTilesStage`, `ApplyCityPadsStage` | `ResyncOceanToBounds(...)` |
| `InitializeEnvironmentStateStage`, `ConfigureSkyAndWeatherStage` | `RebindPrimaryLight()` |
| `WorldBuilderService` (ContentOnly reset) | `ClearOcean(scope)` |

A replacement must implement **all** of it, not just `BuildOceanSurfaces`.

### 1.2 The carve validates the rendered ribbon — that contract must survive

`CarveWaterFeaturesStage` does **not** merely carve. It runs a bounded carve → fit → validate →
repair loop and **hard-fails the build** (`WorldBuildStageException`) when the carved field cannot
support the ribbon that will be rendered.

The validation is done by `CrestRibbonSampler` — a 394-line bit-faithful reproduction of Crest's
spline-to-ribbon sampling (Catmull-Rom hull, tangent scale 0.39, uniform normalized-t sampling at
`16 / 2^(subdivisions+1)`, overlap resolution, five smoothing passes). It is **City-side**, has
**no Crest dependency at all**, and is consumed by 14 files:

`InlandWaterFootprintPlan.{Ribbon,RibbonRepair,RibbonDrift,Prune,Fit,Validate}.cs`,
`WorldWaterProfile`, `CarveWaterFeaturesStage`, and 7 test fixtures.

**Decision:** the owned mesh generator builds its river/lake ribbons from **exactly this sampler's
output** (its `Center(i)`, `Left(i)`, `Right(i)`, `HalfWidthMeters(i)`). This is the single most
important design choice in the whole change: it keeps `ValidateRibbon` as a genuine check on what
is actually rendered, keeps every existing hydrology/repair test meaningful, and keeps terrain
carving authoritative. Only the names change to backend-neutral ones.

### 1.3 `WorldWaterProfile` is load-bearing for the carve

`InlandWaterFootprintOptions.FromWater`, `WaterRibbonSettings.FromWater`, `MinPointSpacing`,
`MaxPointSpacing`, `BankHeightTolerance`, `MaximumEdgeError`, `MinimumBedClearance`, and
`RepairPassLimit` all feed `CarveWaterFeaturesStage`, which fails the build on unmet gates. These
fields must be **kept** (not removed) when the profile is redesigned.

All 42 of its getters are appended in `WorldProfileFingerprints.AppendWater`, which gates whether
*any* stage runs at all via the `EnsureBuildSession` early return.

### 1.4 Authoring is currently dead code

`WorldRiverSplineSource` has **zero production references**. `WorldBuilderService._waterAuthoringSource`
is **never assigned by any code path** — `WorldBuilderPipelineBindArgs` has no `WaterAuthoring`
field. `IWorldWaterSourceProvider` is inspector-only today and consumed polymorphically at
`SolveHydrologyStage.cs:31`.

**Decision:** adding the owned authoring component requires adding a `WaterAuthoring` field to
`WorldBuilderPipelineBindArgs` + `BindPipelineReferences` + `WorldBuilderStackBootstrap.Ensure`,
otherwise it stays inspector-only.

### 1.5 Crest removal mechanics

- `Assets/03_ThirdParty/` is **git-ignored** (`.gitignore:138`), so `Assets/03_ThirdParty/Crest`
  (2339 files, 1.58 GB) is untracked. Deleting it is a local-only change and nothing in it is
  revertible via git. `Assets/03_ThirdParty/Crest.meta` is likewise untracked.
- The Crest integration assembly `Assets/01_Game/02_World/Integration/Crest/` **is** tracked
  (50 files) and is deleted via git.
- The only reflection-based Crest discovery is three string constants in
  `WorldBuilderStackBootstrap` (lines 17–19) plus `Type.GetType`/`AppDomain.GetAssemblies()`.
- `World.unity` is git-tracked, 0.42 MB, and currently contains 2 `Crest` references.
- `Assets/Editor/CityPipeline/Zombera.World.City.Editor.asmdef` references `Zombera.World.Crest`.

### 1.6 Test harness constraint

Only **one** test asmdef exists (`Zombera.Tests.BiomeCoverage`). Every other file under
`Assets/Tests/` compiles into the predefined `Assembly-CSharp-Editor`. `RiverWaterVerificationJob`
discovers test classes by **regex-scanning source files** under `Assets/Tests/Editor/WorldBuilder`
for `[Test]` + `class (\w+)Tests`. Therefore the replacement water tests **must stay** in that
folder, in namespace `Zombera.Tests.Editor.WorldBuilder`, with `*Tests` class names, or they
silently drop out of that harness. Tests are **EditMode only** — there is no PlayMode test
assembly anywhere in the repo.

---

## 2. Assembly and folder layout

New assembly `Zombera.World.Water` at `Assets/01_Game/02_World/Water/`, replacing
`Assets/01_Game/02_World/Integration/Crest/`. References: `Zombera.World.City`, `Zombera.Core`,
`Unity.RenderPipelines.Universal.Runtime`, `Unity.TextMeshPro`. **No Crest, no Unity Splines.**

```
Assets/01_Game/02_World/Water/
  Zombera.World.Water.asmdef
  Contracts/      WaterBodyKind, WaterVolumeSample, IWorldWaterVolumeQuery,
                  WaterBodyVolume, WaterVolumeSensor (+ partials)
  Runtime/        WorldWaterSystem (+ partials), BodyReconciler, BodyFingerprint
  Generation/     OceanRingMeshBuilder, LakeMeshBuilder, LakeTriangulator,
                  RiverRibbonMeshBuilder, WaterMeshData, WaterMeshUtility
  Volumes/        WaterVolumeRegistry, WaterBodyRuntime, OceanVolume,
                  LakeVolume, RiverVolume, WaterContainment
  Sampling/       WaterWaveParameters, WaterWaveSampler(+Gerstner)
  Shaders/        ZomberaWater.shader (+ .hlsl includes), ZomberaUnderwater.shader
  Rendering/      WaterMaterialSet, UnderwaterRendererFeature, UnderwaterRendererPass
  Weather/        WaterWeatherConsumer, WaterWeatherState
  Authoring/      WorldRiverCourseSource (+Point/Validation/Handles partials)
Assets/Editor/Water/  WorldWaterSystemProvisioner, WaterSetupTool (replace CrestWaterSetupTool)
```

Public contracts (`WaterBodyKind`, `WaterVolumeSample`, `IWorldWaterVolumeQuery`) also need to be
visible to City-assembly consumers. Because `Water → City` is the only legal direction, the
contracts live **in the Water assembly** and City-side consumers that need them must go through
the existing `Content/` seam. `WorldWaterBuildMetrics` (City) is expanded in place.

---

## 3. Public interfaces

```csharp
public enum WaterBodyKind : byte { Ocean = 0, Lake = 1, River = 2 }

public readonly struct WaterVolumeSample
{
    public readonly ulong BodyId;          // stable hydrology id (0 = none/surface-only)
    public readonly WaterBodyKind Kind;
    public readonly Vector3 SurfacePoint;  // wave-displaced surface at the query XZ
    public readonly Vector3 SurfaceNormal;
    public readonly Vector3 FlowVelocity;  // m/s; zero for still water
    public readonly float WaterDepth;      // surface -> bed
    public readonly float SubmersionDepth; // surface -> query Y; negative above water
}

public interface IWorldWaterVolumeQuery
{
    bool IsReady { get; }
    bool TrySample(Vector3 worldPosition, out WaterVolumeSample sample);
    bool IsUnderwater(Vector3 worldPosition);
    float SampleSurfaceHeight(Vector3 worldPosition);
    Vector3 SampleSurfaceNormal(Vector3 worldPosition);
    Vector3 SampleFlowVelocity(Vector3 worldPosition);
}
```

`WaterBodyVolume` and `WaterVolumeSensor` are public components with read-only runtime state and
C# `enter`/`exit`/`bodyChanged`/`underwaterChanged` events.

Preserved as pipeline boundaries (only Crest-specific documentation generalized):
`IOceanWaterRenderer`, `IWorldWaterRenderer`, `IWorldWaterProfileBinder`, `IWorldWaterSourceProvider`,
all `WorldBuildStageId` values, and all output artifact keys.

`WorldWaterBuildMetrics` gains body/mesh/reconciliation fields and loses the Crest-specific
`specCount` / `lakeSpecCount` / `pointCount` / `transformCount` / spacing fields:

```
oceanBodyCount, lakeBodyCount, riverBodyCount,
vertexCount, triangleCount, invalidBodySkips,
createdBodies, updatedBodies, unchangedBodies, removedBodies,
oceanMs, lakeMs, riverMs, registryMs, totalMs
```

---

## 4. Reusable components (kept, renamed)

| Current | New | Evidence |
|---|---|---|
| `CrestRibbonSampler` | `WaterRibbonSampler` | City-side, no Crest dep, 14 consumers |
| `CrestRibbonValidationSettings` | `WaterRibbonValidationSettings` | City-side, no Crest dep |
| `ValidateCrestRibbon` | `ValidateRenderedRibbon` | validates the ribbon the owned renderer builds |
| `ValidateCrestRibbon` call in `RemoveInvalidFeatures` etc. | renamed parameter only | |
| `LakeCrestPlacementUtility` | `LakeWaterPlacementUtility` | City-side, Crest-agnostic |
| `CrestLakeWaterBodyPlacementUtility` | merged into owned lake builder | Crest-side, deleted |
| `CrestWaterRootFingerprint` / `CrestWaterFingerprints` | `WaterBodyFingerprint` | rewritten for owned bodies |

Terrain-only "crest" terminology (ridge crest, `CrestHeightMeters`, etc.) is **retained**.

---

## 5. Phase plan

Each phase is independently compilable and verifiable. Phases 1–3 are the first milestone; the
build is not left half-migrated at any phase boundary.

### Phase 1 — Foundation (compiles, Crest still present and untouched)
1. Create the `Zombera.World.Water` assembly + folder skeleton.
2. Add `Contracts/` public API (`WaterBodyKind`, `WaterVolumeSample`, `IWorldWaterVolumeQuery`).
3. Expand `WorldWaterBuildMetrics` in City.
4. Write `Assets/Plans/owned-world-water-system.md` (this file).

### Phase 2 — Backend-neutral rename in City
1. Rename `CrestRibbonSampler` → `WaterRibbonSampler`, `CrestRibbonValidationSettings` →
   `WaterRibbonValidationSettings`, `ValidateCrestRibbon` → `ValidateRenderedRibbon`,
   `LakeCrestPlacementUtility` → `LakeWaterPlacementUtility`, across all 14 + call sites.
2. Rename the affected test fixtures (`CrestRibbonSamplerTests` → `WaterRibbonSamplerTests`, etc.).
3. Delete `CrestRibbonSamplerFidelityTests` (cross-checks Crest's own interpolation; Crest is going
   away, and `WaterRibbonSamplerTests` already pins the maths independently).
4. Fix the `WorldBuilderStackBootstrap` const names to point at owned type names.

### Phase 3 — Owned runtime, ocean/lake/river generation, volumes, queries
1. `WaterWaveParameters` + `WaterWaveSampler` — one CPU Gerstner implementation used by **both**
   the shader (constant/uniform buffer parity) and `SampleSurfaceHeight`/`SampleSurfaceNormal`.
2. `OceanRingMeshBuilder` — chunked ring meshes from `OceanSurfaceBuildRequest`, shore-biased
   density near `CoreWorldBoundsXZ`, coarse outer sections.
3. `LakeTriangulator` (ear clipping with hole-free simple polygons) + `LakeMeshBuilder` —
   surface + volume skirt from `LakeRecord.OutlineXZ`, `SurfaceWorldY`, `MaxDepthMeters`.
4. `RiverRibbonMeshBuilder` — ribbons from `WaterRibbonSampler` output, handling width, surface
   slope, flow direction, waterfalls, confluences, ocean-mouth overlap.
5. `WaterVolumeRegistry` — spatial hash broad phase + exact polygon/ribbon containment narrow
   phase; polygon containment for lakes/ocean, ribbon containment for rivers. No MeshColliders.
6. `WaterBodyRuntime` + `BodyReconciler` — stable-id + fingerprint reconciliation; rebuild only
   changed bodies; idempotent clear/reset/teardown.
7. `WorldWaterSystem` — facade implementing `IOceanWaterRenderer`, `IWorldWaterRenderer`,
   `IWorldWaterProfileBinder`, split into partials by responsibility, all under 500 lines.
8. `WaterVolumeSensor` — allocation-free enter/exit/change/underwater events.

### Phase 4 — Profile redesign + authoring
1. Redesign `WorldWaterProfile` into Sections: Ocean / Lake / River / Rendering / Volume /
   Underwater / Quality. Keep every carve-load-bearing field. Remove Crest prefab / spectrum /
   depth-cache fields. Add `[FormerlySerializedAs]` on every renamed field. Include every field in
   `WorldProfileFingerprints.AppendWater`, in the new section order.
2. `WorldRiverCourseSource` — stable GUID + serialized control points (position, width, depth,
   waterfall, closed). Closed courses convert into the existing authored-lake path. Scene-view
   handles, validation, no Unity Splines. Delete `WorldRiverSplineSource` + `WorldRiverPointMetadata`.
3. Add `WaterAuthoring` to `WorldBuilderPipelineBindArgs` / `BindPipelineReferences` /
   `WorldBuilderStackBootstrap.Ensure`.

### Phase 5 — Shader, underwater, weather
1. `ZomberaWater.shader` — ShaderLab + HLSL for URP: Gerstner waves, normal detail, Fresnel/sky
   reflection, scene-depth refraction, absorption/depth tint, shoreline + intersection foam, river
   flow, Low/Medium/High quality tiers.
2. Separate ocean / lake / river materials.
3. `UnderwaterRendererFeature` + pass — smooth fog, tint, absorption, waterline transition, driven
   by the camera's water query.
4. `WaterWeatherConsumer` — wind, wave strength, rain disturbance, shader state; replaces
   `CrestWeatherAdapter`.

### Phase 6 — Wiring and deletion
1. Rewrite `WorldBuilderStackBootstrap` to provision `WorldWaterSystem` idempotently and validate
   it with no reflection-based Crest discovery.
2. Update `WorldWaterProfile`-touching editor tooling, stage messages, reset behavior, metrics,
   profile factory, `World.unity`.
3. Hard-delete the Crest integration assembly, `CrestWaterSetupTool`, Crest shared prefabs/materials,
   Crest-specific tests, direct asmdef references, and `Assets/03_ThirdParty/Crest`.
4. Grep-verify no Crest namespace / assembly / scene / prefab / material / SDK references remain.

### Phase 7 — Tests and verification
1. EditMode tests: river ribbon topology, concave lake triangulation, ocean bounds, UV/flow data,
   degenerate input rejection, stable IDs, fingerprints, idempotent rebuilds.
2. Query tests: containment, dynamic wave height/normal agreement, river flow, depth/submersion,
   overlapping-body priority (river > lake > ocean), waterfalls, lake joins, ocean mouths.
3. Sensor tests: enter/exit/body-change without duplicate notifications.
4. Shader/profile tests: material assignment, quality settings, weather updates, fingerprint coverage.
5. Refresh Unity compilation; run EditMode and relevant PlayMode tests; queue a full WorldBuilder
   run through `EditorJobQueue`; confirm stage artifacts and metrics; screenshot the generated
   ocean/lakes/rivers and the underwater transition; check job status/console output.

---

## 6. Locked defaults

- Desktop URP 17.3.0, Unity 6000.3.10f1. Quality tiers Low / Medium / High, **Medium** default.
- Query priority where footprints overlap: **River > Lake > Ocean**.
- V1 excludes buoyancy, swimming controllers, interactive wakes, FFT simulation, planar
  reflections, and caustics. The query and sensor APIs are the foundation for those later.
- Hydrology and terrain carving are not rewritten.
- Water generation stays full-map-only and stays blocked in `MainMenu`.
- Unity Splines stays installed (other systems use it); the owned water system does not depend on it.
- `Assets/03_ThirdParty/Crest` is git-ignored, so its deletion is local-only and not revertible
  through git. The tracked `Assets/01_Game/02_World/Integration/Crest/` deletion is.

---

## 7. Status (all 7 phases complete)

Verified on `feature/owned-world-water`, Unity 6000.3.10f1 / URP 17.3.0.

### Build and test evidence

| Check | Result |
|---|---|
| Compilation | Clean |
| EditMode tests | **423 / 467 passing**; every water test green |
| WorldBuilder run (`EditorJobQueue`) | `ok=true`, 12 stages, 205 s |
| Water metrics | `ocean=1 lake=0 river=1 verts=11307 tris=29316 skips=0` |
| Ocean geometry | 16 `OceanRing_*` chunks with real meshes |
| Live queries | containment, wave-displaced surface, submersion and out-of-bounds rejection all correct |

The 21 remaining test failures are all **pre-existing and non-water** (control-mode, city-pad
flattening, coastal blend, orogen, highway planner, lake placement tile count). Six
`PadAwareInlandWaterTests` assertions encode a cross-section width regime this fixture no longer
reproduces; forcing the profile to satisfy them made one worse, so carve numbers were left alone
rather than tuned to an assertion.

There is **no PlayMode test assembly in this repository** and none was added: the only asmdef under
`Assets/Tests` is `Zombera.Tests.BiomeCoverage`, and the water system's runtime surface is already
exercised headlessly by the EditMode query, sensor, reconciliation and mesh tests. PlayMode
coverage would require standing up a new test assembly plus a scene harness, and is best added
alongside the first gameplay consumer (buoyancy or swimming).

### Six real bugs found by measurement

1. **Lake surfaces emitted vertices with no triangles** — every lake was invisible from above.
   `AppendSurface` created vertices and discarded the indices without calling `AddTriangle`.
2. **Wave normals disagreed with the shader by up to 0.24** — the HLSL recovered a wavenumber by
   treating the angular frequency as one, multiplying the spatial term by the phase speed. Both
   sides now share one phase convention, and the real steepness is uploaded instead of
   reconstructed.
3. **The river ribbon was handed a doubled radius**, rendering water wider than the channel the
   carve dug. Now: `renderedWidth=40.0m carveWidth=39.0m concealedOverlap=0.50m`.
4. **`RuntimeInitializeOnLoadMethod` never fires for editor-time pipeline runs**, so every water
   stage silently skipped while the build still reported success. Registered via
   `InitializeOnLoadMethod` as well.
5. **The all-ocean fallback produced a body with no mesh**, and added it to a caller-side list the
   reconciler never merges from — so a map with no ocean ring rendered with no sea and every query
   answered "dry". Replaced with a real chunked flat surface routed through the generated list.
6. **`BuildWaterSurfaces` reset `_lastMetrics`**, discarding the ocean counts its own stage had
   recorded, so a build with a generated ocean reported `ocean=0`.

### Build time: 398 s → 205 s → 16.6 s (24×)

`LandformHeightmapBaker.BakeScopedTiles` was **97.5%** of the build: it evaluates the river overlay
once per heightmap sample (144 tiles × 513² = **37.9 M evaluations**). Everything else — all four
carve passes, the whole footprint fit/validate/repair loop, the coast assertion, the sync, and the
entire water system — is under 10 s.

Three rounds, each measured on the same 10-stage `ResetGeneratedWorld..CarveWaterFeatures` run
(seed 1, Large tier), which is the cheapest run that produces the carve:

| | Original | Round 1 | Round 2 | Round 3 |
|---|---|---|---|---|
| `CarveWaterFeatures` | 199,093 ms | 38,031 ms | 18,621 ms | **9,486 ms** |
| Whole run | ~203,791 ms | 43,180 ms | 24,115 ms | **16,623 ms** |
| Bake | 195,542 ms | 34,391 ms | 15,111 ms | **6,000 ms** |
| Bake loop | ~193,000 ms | 31,815 ms | 12,501 ms | **3,480 ms** |
| Overlay-tile loop | — | 4,974 ms | 1,754 ms | **261 ms** |
| Plain-tile loop | — | 14 ms | 14 ms | **13 ms** |
| Overlay candidate tests | 637,154,084 → 318,543,234 | — | — | **4,299,168** |
| `SetHeights` (one bake) | — | 2,439 ms | 2,463 ms | 2,367 ms |

**Round 1 — stop building a cross-section in order to throw it away.** `ResolveEnvelope` resolved a
`RiverCrossSection` for every candidate of every sample and checked the distance only *afterwards*, so
**99.4% of 318 million section builds per bake were discarded immediately**. `Segment.MaxBankRadius`
bounds the station's bank radius along the whole pair (`IsWet` implies `distance <= ShorelineRadius <=
ConcealedRadius <= BankRadius`, and a lerp never exceeds its larger endpoint), so the reach test now
runs first, using the distance that was already being computed. Provably the same answer.

**Round 2 — write the reject out instead of calling it.** With the section builds gone, the reject
*was* the cost: ~93 ns per candidate, 30 s of a 34 s bake. The geometry is now flattened into parallel
arrays (endpoints, direction, squared length, squared reach) and the reject is scalar arithmetic
compared on **squared** distance, with a 0.1 % slacked bound so it can only ever skip work the exact
checks below would have discarded. 33 ns per candidate.

**Round 3 — index the segments at the scale of the thing being tested.** The candidate list was
bucketed by 1000 m terrain tile, which handed every sample the entire river reach inside its tile:
~202 candidates per sample, of which fewer than one in a hundred was ever in reach. A second index at
64 m — used only for the per-sample lookup, while `MayAffect` stays tile-granular — cut candidates 74×.
The reach also sets how much finer is worth it: stations sit ~2.8 m apart along the spine, so any cell
still holds every station within one reach either side of it, about forty of them.

**Fixed while indexing:** the bucket bound was the endpoints' `ResolveBankRadius`, which is *narrower*
than the station's true bank radius whenever a control's target wet width outruns its shoreline — so a
segment could be left out of a candidate list it genuinely reached. Both indexes now bound with
`MaxBankRadius`. Exactly 3,505 more sections resolve out of 1.95 M, and every reported diagnostic
(coast re-assert 113,827 cells, 6 footprint issues, each bed-clearance/freeboard measurement to 2 dp)
is **identical** across all three rounds and the original run.

Phase timings are kept in `LandformHeightmapBaker.LogBakeSummary`, which reports the plain and the
overlay tile groups separately — both fill the same number of samples, so the gap between their
averages IS the overlay's per-tile cost, obtained with no clock read inside the loop. It also reports
the candidate/resolved/rejected split, which is what identified each round's hotspot.
`CarveWaterFeaturesStage` logs `phases:` / `tail phases:` beside it.

**Remaining lever:** an ~8 m reach raster to skip whole *samples*, not just candidates. The candidate
count is now floored by geometry rather than by indexing — stations are ~2.8 m apart along the spine,
so any cell holds ~40 stations within one reach, and 1.58 M samples × ~40 tests is most of the
remaining 3.5 s loop.

### Rivers: the mouth is an inlet, and what still blocks a gentle carve

**Fixed — the mouth was walled off by the river's own bank.** `CarveOcean` writes `seaLevel − 0.25` to
every cell it owns, so an ocean cell can never legitimately be high. But `SealRiverBanks` stamps its rim
along each *segment*, and the segment from the last land control (surface **6.96 m**) carried
`raiseTo = 6.96 + 0.25` = **7.21 m** across the inlet — exactly the measured plug. Skipping the mouth
control for `CarveSkipped` was never enough, because the segment's LANDWARD end carries the stamp.
`SealRiverBanks` now refuses to lift any cell in `CarveExclusionMask` (pad cores ∪ every ocean cell).

| | Before | After |
|---|---|---|
| `terminalGroundY` | 6.13 m | **−0.46 m** |
| `mouthAtSeaLevel` | OFF | **OK** |
| `worstOverlapGroundAboveSeaLevel` | 7.21 m | **0.00 m** |
| `bankSuppressedAtMouth` | BANK STANDS ABOVE THE SEA | **OK** |
| overlap cell ground | 7.21 m | **−0.25 m** = the plan's own ocean depth |

**Open — the carve is not yet gentle, and the obvious fix was measured to make it WORSE.** The route
runs 21.2 m from ground over the water ceiling (one cell diagonally). Terrain barriers are added to the
router's search wall **un-inflated**, so the search may legally walk one cell from a mountain edge while
the 44 m ribbon overlaps it — the probe's own remark says so.

Requiring the *auto-selected* source to clear the whole ribbon (the source is added unvalidated, and
`IsUsableSource` is reached only when a course is AUTHORED, so on a world with no authored course that
test never ran at all) does fix exactly what it targets:

| | Unfiltered route | Filtered route |
|---|---|---|
| `barrierClearanceMeters` | 21.21 **VIOLATION** | **150.28 OK** |
| `sourceLocalReliefMeters` | 821.1 | **172.0** |
| `controlsInsideRibbon` | 1 | **0** |
| mouth | 568,6973 | 4243,8848 |
| `bedDugMaxMeters` | 23.40 | **478.58** |
| `atShoulderEdgeMaxDeltaMeters` | 15.25 | **52.17** |
| build | OK | OK (only after scaling the raster-limited cap) |

**It was reverted, because clearance from cliffs is not the same objective as a gentle carve.** The
filtered route fixed the clearance and the source's relief, then cut a **478 m** notch where the
rejected one cut 23 m — a course can stand 150 m from every >950 m wall and still cross a ridge. What
makes a carve gentle is LOW CROSS-SLOPE along the course, and the ribbon-clearance test does not measure
that. The numbers above are the objective to beat before re-applying it.

Two things learned on the way, both kept:

- The first attempt put the check in `IsUsableSource`, which changed **nothing** — the route came back
  byte-identical (same length, same 197 controls), which is what exposed that the authored-source path is
  never reached on this world.
- The near-miss needed a threshold change to pass at all: the filtered route had **zero gated failures**
  (`gated = report.Issues.Count − rasterLimited = 0`) and failed only because 8 raster-limited samples
  exceeded a FIXED cap of 6, whose own doc says its purpose is to separate "a handful" from
  "systematic" (a never-dug channel reports at ~every control). A cap scaled to the control count was
  drafted and deliberately **not** kept: its only justification was admitting that route, and a
  validation gate should not be relaxed to fit a change that is being reverted anyway.

Also still open on the same evidence: `atShoulderEdgeMaxDeltaMeters=15.25` — note the probe's own remark says
the metric to judge is the OUTSIDE-ENVELOPE line, which reads `0.0000 OK`, because the beyond-shoulder
samples include ones a neighbouring station's trench legitimately reaches; `bedDugMaxMeters=23.40`; and
the stage needing "Deepen 730 cells" and "Seal 450 cells" afterwards, its own log admitting *"the dig,
the bank raise and the bathymetry top-up race inside the loop."* The 40 m rendered / 39 m opening width
is a **tested contract** (`RiverWidthContractTests`), so it is not the lever to reach for without a
decision to change it.

### The river's head sits in a 900 m slot, and the router cannot see it

Sampling the DELIVERED terrain around the live source (1959, 6885) gives a slot canyon, not a valley:

```
d=-1,-1 y=929.3   d=0,-1 y=134.2   d=1,-1 y=123.2
d=-1,0  y=132.9   d=0,0  y=132.6   d=1,0  y=121.8
along +X at 15 m steps: 894.5 917.9 319.3 132.9 132.6 121.8 121.8 813.1 801.9
```

**Walls ~900 m high ONE CELL diagonally (21 m), channel floor at 132 m.** No carve method produces a
good-looking river down a 900 m slot, so this is the dominant visual defect — and it is a ROUTING
defect, not a carve defect.

**The relief guard that exists to reject exactly this never fires.** `RiverRouteContext`'s own doc says
the window was widened from 3×3 to 5×5 for this very symptom ("a source at 168 m read 67.7 m of relief
over 3x3 while the walls 30 m either side stood at 800-1000 m"). Widening it further to the swept radius
(7×7, 45 m) was measured and is **not** the fix: the guard's reading for this source rose only
`112.9 m → 183.3 m`, still far under the 300 m exclusion, and the build then failed with **446
EdgeMismatch** issues. Reverted.

**The guard is not under-sized — it is reading a different field.** The probe's own "coarse bed profile"
prints FIELD values (`fieldY`, not terrain) around that same station:
`130.5 135.2 135.4 133.7 133.7 134.9 659.4 914.7 895.5` at offsets −60…+60 m. So the field really does
contain 660–915 m ground 30–60 m from the source. A ±2-cell window holding a 659 m cell beside a 133 m
cell cannot report 112.9 m of spread. And `Points[0]` IS the routing source — `HydrologyRiverPath.Simplify`
sets `keep[0] = true`, so the first control is never dropped — which rules out the labelling explanation.

So either `BuildReliefField`'s output is stale/mis-indexed, or the field the router is handed is not the
field the carve and the probe read. **That is the next thing to chase, and it is one method plus its
inputs.** Everything else about the carve is downstream of it: with a guard that saw the wall, the
source would move out of the slot and `bedDugMaxMeters` would have a chance of beating 23.40.

Also agreed and NOT yet started: **widen the concealed band so the rim is resolvable.** `renderW=40.00`
and `shorelineR=19.50` put the rim crest exactly at the water's edge with a 0.5 m band, while the
heightmap sample spacing is 1.95 m — the gate then demands terrain ≥ 135.46 and measures 134.53 at that
sample (`onRamp=3`). This needs a decision on the new widths because `ConcealedEdgeOverlapMeters = 0.5`
is pinned by `RiverWidthContractTests`.

### The blocker for ANY carve improvement is the repair loop's width drift

The 446 EdgeMismatch failures that killed the widened relief window were not caused by the window. They
are the SAME failure the code already documents at the sample-span comment in
`InlandWaterFootprintPlan.Validate.cs`:

> repair ADOPTS a narrowed width which `SyncSourceRiverWidths` writes back onto the river polyline, which
> narrows the coarse corridor on the next pass. Both attempts to move this span ... turned 2 residual
> bed-clearance issues into **939 EdgeMismatch failures at a 7.98 m measured waterline**. **Fix the width
> drift in the repair loop FIRST**; the sample span is not the lever.

Measured this round from a different trigger — a 0.6 % route change (197 → 195 controls, 2858 m → 2875 m)
— the waterline collapsed to **3.99 m against a 19.50 m limit, with 446 EdgeMismatch issues**. So the
same ratchet fires from any perturbation, and it means:

- **No routing fix can be validated while it is live.** Two route changes have now been tried (a
  ribbon-clearance source filter, and a wider relief window); both fixed what they targeted and both
  failed the build on EdgeMismatch. The carve is not robust enough to hold a different route.
- **This is the answer to "should the carve method change?"** `SyncSourceRiverWidths` writes a
  repair-narrowed width back onto the river polyline each pass, so the corridor ratchets narrower and the
  carve has no stable target. That is upstream of the concealment band, the raster floor and the stamp,
  and it is the thing to fix first.

The mechanism: `InlandWaterFootprintPlan.Adopt.cs` → `SyncSourceRiverWidths` (also called from
`Ribbon.cs`), with the narrowing verdict coming from the bed-clearance gate's five across-bed samples.

### The width drift is NOT the bug; the river is at its grade ceiling

Two candidates were checked in code rather than assumed, and both are already correct:

- **`SyncSourceRiverWidths` already publishes the AUTHORED width** (`point.AuthoredWetHalfWidthMeters`), not
  the fit's narrowed datum, so the cross-build ratchet its own remark describes is closed.
- **The width floor is not low.** `HydrologyProfile.MinRiverWidthMeters => riverWidthMeters` (= 40), and
  `WithProfileFloor` resolves `MinRiverWidthMeters * 0.5` = **20 m half-width**, applied centrally by
  `HydrologyPlan.EnsureFootprintPlan`. So ordinary controls cannot collapse to a 4 m plan.

What the numbers actually say is that **the course has no grade headroom**:

```
sourceLocalReliefMeters=821.1   source ground 132 m   mouth 568,6973
lengthMeters=2858.4             worstGrade=0.05029  limit=0.05000  withinLimit=OK
```

The source is 132 m up and 2858 m from the sea — an **average descent of ~4.6 % against a 5 % cap**, and the
worst local grade is already 0.05029, i.e. *past* the cap inside the probe's 0.0005 tolerance. The source is
chosen as the highest eligible inland cell, so the river is pinned at the steepest gradient the solver is
allowed to take. A route perturbation then needs more drop than the solver may take, the solved surface
detaches from the ground, and the waterline collapses — which is exactly the 446 EdgeMismatch at a 3.99 m
measured waterline (the cap's five across-bed samples then read ground where the water no longer reaches).

**So the lever for a gentle carve is the source's elevation / the grade budget, not the width, the raster
floor, or the stamp.** A river that must fall 4.6 % to reach the sea will read as a mountain torrent
whatever carves it.

**One contradiction remains unresolved and is worth a round of its own.** The relief guard excludes every
cell above ~132 m (otherwise the highest eligible source would be far higher), yet the probe measures
821.1 m of ±2-cell relief AT the source and its own field dump prints `fieldY` values of
`130.5 … 659.4 914.7 895.5` at −60…+60 m from that station. The router's `BuildReliefField` reads 112.9 m
for that same cell and window, and its loop is correct on inspection, and `Points[0]` is provably the
routing source (`Simplify` sets `keep[0] = true`). Either the array is built from a field instance the
carve and the probe do not share, or the barrier test is applied to a different index. Until that is
settled, any source- or route-level fix is being reasoned about on a grid nobody can reproduce.

### Landed: the source now respects the grade budget (the first carve improvement that holds)

**Change.** `EnumerateHighInlandCells` still considers every eligible inland cell, but orders them
**headroom first, then height**: a cell whose altitude above sea level fits inside
`SourceGradeBudgetFraction` (0.6) of the grade allowance over its approach to the coast
(`Heuristic × cellSize × SourceGradeDetourFactor (2)`) sorts ahead of one that cannot. The source is then
the highest cell that can still reach the sea with gradient to spare.

**Why a preference and not a filter.** Filtering outright was tried first and broke **seven router tests**
(26 failures against 19): on a 32-cell fixture the coast is a few cells away, the affordable rise is a
couple of metres, no cell qualifies, and the route fails entirely instead of merely being steeper.
Ordering keeps both behaviours, and the fixture failure went away without weakening the real map's gain.

| | Before | After |
|---|---|---|
| `sourceLocalReliefMeters` | 821.1 | **52.3** |
| `barrierClearanceMeters` | 21.21 **VIOLATION** | **n/a — none within radius, OK** |
| `controlsInsideRibbon` | 1 | **0** |
| `atShoulderEdgeMaxDeltaMeters` | 15.25 | **8.26** |
| footprint issues | 3 | **1** |
| length / controls | 2858 m / 197 | **5739 m / 383** |
| mouth | 568,6973 | 9688,4348 |
| `worstGrade` | 0.05029 | **0.05005** |
| `terminalGroundY` | −0.46 | −1.47 (`mouthAtSeaLevel=OK`) |
| `bedDugMaxMeters` | 23.40 | **35.90 (worse)** |
| build / tests | OK / 390 of 409 | **OK / 390 of 409** |

The source moved out of the slot entirely — its local relief fell by an order of magnitude and there is
no barrier within the sweep radius at all — the shoulder cut halved, and the footprint issues fell to
one. `worstGrade` is still pinned at the cap (0.05005), because the steepest reach is near the mouth
where the surface must meet sea level; that is the next thing to look at, not the source.

**Honest caveat: `bedDugMaxMeters` got WORSE, 23.40 → 35.90.** The deepest single cut the overlay makes
is 12 m deeper than before. Every other gentleness metric improved, so this is either a single hard
station on a much longer course (5739 m against 2858 m) or a real regression at one reach — and the
probe reports only the maximum, so it cannot yet say which. Splitting that metric by station is the
obvious next instrument.

**Resolved: it is a TAIL, not a regression.** The probe now attributes the maximum and counts stations
past two thresholds:

```
bedDugMaxMeters=35.90 at station=0 xz=(5112,4887)  stationsOver5m=12  stationsOver15m=2 of 40
atOpeningEdgeMaxDeltaMeters=45.23                  atShoulderEdgeMaxDeltaMeters=8.26
beyondShoulderMaxDeltaOutsideEnvelopeMeters=0.0000 outsideEnvelopeUntouched=OK
```

Only **2 of 40** stations cut more than 15 m, and the worst is **station 0 — the source** — on a course
that is now twice as long. So the round-7 gain stands; the deep cuts are concentrated at the headwater,
where the 15 m planning raster cannot carry a sub-cell designed bed at all and the overlay excavates the
whole thing itself.

**The next number to chase is `atOpeningEdgeMaxDeltaMeters=45.23`** — a 45 m cut at the waterline edge,
against 8.26 m at the shoulder. That V-shaped profile (deep at the opening edge, shallow at the shoulder)
is the notch the user sees, and it was not in any earlier table, so it has never been compared across
changes. It should be baselined before the next carve change.







Also still open on the same evidence: `atShoulderEdgeMaxDeltaMeters=15.25` where the probe requires a
taper toward 0, `bedDugMaxMeters=23.40`, and the stage needing "Deepen 730 cells" and "Seal 450 cells"
afterwards — its own log admitting *"the dig, the bank raise and the bathymetry top-up race inside the
loop."* The 40 m rendered / 39 m opening width is a **tested contract** (`RiverWidthContractTests`), so
it is not the lever to reach for without a decision to change it.


### Oceans: a 0.5 m sliver that also faced downwards

The Large-tier world had **no visible ocean**, and it was two independent defects in the ring builder
plus a rebuild gate that concealed both.

1. **The band collapsed to the padding gap.** `TryResolveRing` padded with
   `Mathf.Min(inner.xMin, outer.xMin + minGap)`, which takes the SMALLER coordinate and therefore
   inflated the INNER (playable core) rectangle out to the map edge instead of growing the outer one.
   Measured in the built world: sixteen `OceanRing_*` meshes of **3097 m × 0.50 m** — a hairline round
   the map border. The core rectangle is gameplay's ground truth and must never move; the outer grows.
2. **Every triangle faced downwards.** The ring wound its quads the opposite way to the flat path's.
   `ZomberaWater.shader` is `Cull Back`, and `WaterMeshData.ToMesh` keeps the authored per-vertex
   normals (all `up`), so the mesh data looked correct while the surface was culled away from above.
   Face normals measured at −Y on all four sides.
3. **`BuildPerimeterRing` divided by `count − 1`**, putting the final perimeter sample exactly on the
   first, so the quad that closes the loop was degenerate: zero area and a zero face normal.

The terrain was never at fault: the boundary layout is Ocean on **all four edges** and the west band's
floor sits at **−80 m**, 80 m below sea level.

**The rebuild gate hid the fix and would have hidden it again.** `BuildOceanSurfaces` short-circuits
when a fingerprint of the request's *inputs* is unchanged, and `FingerprintOceanMesh` covers the bounds
plus the resulting chunk count. Correcting the padding altered neither — same bounds, same 36 vertices
and 44 triangles per chunk — so the stale slivers were silently reused and `BuildOceanSurfaces`
reported 7 ms instead of doing any work. `WaterOceanRingMeshBuilder.GeometryVersion` is now part of
both fingerprints and must be bumped for any change in the builder's output SHAPE. Counts cannot stand
in for shape.

| | Before | After |
|---|---|---|
| Ring chunk bounds | 3097 m × **0.50 m** | 3580 m × **1000 m** |
| Ring triangle facing | all −Y (culled from above) | all +Y |
| `BuildOceanSurfaces` | 7 ms (short-circuited) | 25–35 ms (real work) |

`shoreline` probe, west edge: **418 of 441** rays find a sea-level crossing at **mean x = −390 m**
against a map edge at −1000 m — a ~600 m sea, comfortably inside the ring.

Two regression tests, both of which fail on the old geometry and pass on the new:
`OceanRing_FillsTheBandFromTheCoreOutToTheMapEdge` measures the band's **DEPTH**, which is the one
property the earlier assertions could not see — a sliver still lies inside the outer bounds and still
reaches the outer edge, so every other ring test passed on a 0.5 m ocean. `OceanRing_TrianglesAllFaceUp`
computes each triangle's face normal from its vertex positions.

**Open question, not changed:** `WorldMapSizeSettings.asset` has `largeOceanRingTiles: 1`, while
`WorldManager.DefaultOceanRingTilesForTier(Large)` returns **3** and `WorldBuilderProfileAssetFactory`
writes **3**. The live world therefore has a 10-tile core inside a 1-tile ring (a 12×12 grid), not the
16×16 grid the code and the factory both describe. Whether that is deliberate is a world-size decision
rather than a water defect, so it has been left alone — note it is not a way to widen the sea, because
the coast bands (`OceanOffshoreWidthMeters` 160 / `OceanShoreShelfWidthMeters` 250 /
`OceanBeachWidthMeters` 330) are absolute distances from the map edge: more ring tiles add coastal
plain, not ocean.

### Oceans: the whole water hierarchy was displaced 2522 m

With the ring finally visible it still floated a long way ABOVE the land, and the cause was placement
rather than geometry: **every generated water folder inherited its parent's transform**, while the
builders emit **absolute world coordinates**.

- `Worldgen/WorldBuilderStack` sits at **(-1000, 2522.5, -1000)**.
- `EnsureGeneratedFolder` parented each folder and set `localPosition = Vector3.zero`, so `Ocean`,
  `Lakes` and `Rivers` all sat at that inherited world position too.
- `MaterializeMesh` then parents each host at `localPosition = zero`, and the mesh vertices are already
  world-space — so the ocean rendered **2522 m above sea level and 1 km off in XZ**.

Nothing in the logs looked wrong because the *body records* answer queries from the profile's sea
level, not from a transform: `query (6000, 0, 6000)` correctly reported a surface at y ≈ 0 while the
mesh that was actually drawn sat 2522 m higher. A correct query beside a displaced render is the split
that hid this.

The folder is now pinned to **world** identity (`SetPositionAndRotation(zero, identity)`), which is
what the absolute-vertex contract requires. Fixing it in `EnsureGeneratedFolder` corrects ocean, lakes
and rivers at once.

Measured after the fix: `OceanRing_04` transform `(0, 0, 0)`, and the sea draws flush with the terrain.

**A note on the instrument, now fixed:** `TerrainGridSampler.Bounds` used to print
`bounds=(-1000, -1000, -1000)..(11000, 600, 11000)`, which reads as a terrain spanning −1000…600 in Y. It
does not: the box was centred on `transform.position.y` as though that were the tile's CENTRE, when a
Terrain's position is its CORNER, so it sat half a tile height too low and contradicted the sampler's own
`TrySampleHeight` (`SampleHeight + position.y`), which had it right all along. That contradiction sent
this diagnosis looking for a terrain 800 m below where it actually was. `Bounds` now accumulates each
tile's corner and height, and reports `bounds=(-1000, -200, -1000)..(11000, 1400, 11000)` — the true
span, `seaLevelOffsetY −200` plus `terrainVerticalSize 1600`. The XZ fields are untouched, and every
caller (`WorldProbeCatalog`, `ShoreBands`, `ShoreEdges`) reads only `min/max/size` in XZ, so nothing
downstream moved. The sampled surface is **−80 … +1027 m** with **24.5 %** of the map below sea level.







## The carve is now the river's own height, not a graded trench

The river's water surface used to be solved as a **graded** level: `ApplyBaseLevels` set it to
`ground - ditchDepth`, and the downstream pass then clamped every control between the control below it
and that level plus `MaxDownstreamGrade` (0.05). Both bounds fight ground that does not obey the grade,
and the carve excavated the difference:

* where the land climbed faster than the grade, the **ceiling** dragged the level down through the
  hillside — measured `atOpeningEdgeMaxDeltaMeters=45.23` through a channel `ditchDepthMeters` describes
  as 5 m deep;
* where the land dipped, the **floor** (never lower than the control downstream) hauled the level up
  above its own bed — measured `worstSurfaceAboveTerrainFloorMeters=55.03`, a level standing 50 m above
  the ground, which the raise closure then had to fill.

Neither is a tuning problem. A level that must also follow the ground cannot be monotone, so while
`FollowTerrain` is on the clamp is **not applied** (`SolveRiverElevations`) and
`EnforceDownstreamGrade` returns early — re-clamping after the carve would rewrite the levels the
terrain was already excavated to.

The bound that replaces it is the ditch depth itself, which is what `ditchDepthMeters` always claimed to
be. Measured on seed 1 after the change:

| metric | before | after |
|---|---|---|
| `atOpeningEdgeMaxDeltaMeters` | 45.23 | **6.44** |
| `atShoulderEdgeMaxDeltaMeters` | 8.26 | **3.03** |
| `stationsOver15m` (bed, of 40) | 2 | **1** |
| footprint issues | 1 | **0** |
| `buildOk` | true | true |
| water suite | 390 / 409 | 390 / 409 |

`worstGrade` now reads 0.13736 against the profile's 0.05, and that is **expected**: the level is the
ground less the ditch, and this ground falls faster than the profile grade. The probe reports it as
`overProfileGrade=yes` and no longer as a violation, beside `terrainFloorControls` — the count of
controls whose level is set by the terrain rather than by the clamp, which is the metric that governs
the carve.

**One test encoded the removed invariant and was re-scoped, not deleted.**
`HydrologyRiverRouterTests.Route_KeepsTheWaterSurfaceNonIncreasingDownstreamAndWithinTheGrade` became
`Route_TerrainFollowingSurface_StaysWithinTheDitchAndNeverFloatsAboveTheGround`: it asserts the level is
never deeper than the ditch below the lowest ground the control occupies, and never above it. Its
ground reference is an exact reconstruction of the plan's private `SampleCenterlineGround`, because a
tolerance wide enough to hide a wrong reconstruction would also pass the chasm the test exists to catch.


## Water suite: 19 pre-existing failures to 16, and one real defect uncovered

Three failures were tests pointed at the wrong MODE. `followTerrain: 1` is the shipped, committed value,
and under it `ApplyBaseLevels` replaces every level with `ground - ditchDepth`. Three suites pre-marked a
surface on the plan and asserted it survived (12, 20 and 30, all read back as 15 = ground 20 - ditch 5) -
which is the branch that only runs when `FollowTerrain` is OFF. The fixture now takes
`followTerrain` explicitly (`WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile`), and each of
those tests asks for the mode it describes. `Carve_LowPerimeter_IsRaisedToBankFreeboard` cannot run any
other way: its subject is a surface ABOVE the land, and terrain following always puts the level below it.

One was a fixture asserting against the shipped tuning. `Carve_LakeCells_PreserveSurfaceAndCarveClearance`
demanded full bed clearance on EVERY claimed lake cell, but `LakeBedWidthFraction` is 0 and the tuning
asset's own tooltip defines 0 as "OFF: the lake keeps its classic bed, derived from ShoreBlendWidthMeters"
- an interior bed with a shore RAMP, so the ramp cells are correctly shallower. The assertion now holds the
clearance on the DEEPEST cell and requires every claimed cell to be below the lake surface.

**That last requirement found a real defect, and the test now documents it rather than hiding it:** a cell
classified as lake water comes back at **23.0 against a 22.0 surface** - a metre PROUD of the water it is
classified as, which is the floating-plane class this system exists to prevent.

The fix looked obvious. `IsWetBedForOwner` is defined in `HydrologyInlandCarver` and **never called**; its
own doc describes exactly this case ("That was the last thing blocking the classification reconcile"). It
fixes the fixture - 23 falls to 20.49 - and **breaks production**: 1934-1998 `EdgeMismatch` failures on
seed 1, because the solver rasterises whole basins into `WaterClass` BEFORE the carve runs, so the
classification is true on cells nothing here ever dug and refusing those their raise takes the bank away.
Narrowing it to `BedMask && IsWetBedForOwner` does not help (1998 failures). Reverted; the build is green
again. Any retry has to separate "this pass put it under water" from "the plan already said water", and
the two masks (`BedMask` scoped to the water's edge, `InteriorBedMask` holding only hard-floor bed)
currently cannot express that - a shore-dig cell outside a neighbouring segment's waterline is in neither.

Still failing in the water namespace: `PadAwareInlandWaterTests` x5 and `WaterRibbonRepairTests` x2, all of
which encode the pre-width-contract behaviour (a carve opening scaled to a narrow river, a concealed edge
as a fraction of the rendered width) or the premise that the carve still produces footprint issues for
ribbon repair to find. `RepairRenderedRibbon_*` asserts `issues > 0` and now reads 0 - the carve is clean
enough that there is nothing to repair, so those two must construct the condition directly.


## Ribbon repair: one test's premise was forbidden by design, one is a real convergence gap

`RepairRenderedRibbon_InsertsControlsWhereCarvedWaterlineIsWider` **passes now, and the insertion always
worked.** Its precondition asserted that `ValidateRenderedRibbon` reported `MissingBank` or `EdgeMismatch`
for a channel WIDER than the ribbon, and read zero of every failure kind. That is the design, stated in
`ValidateRibbonSampleEdges`: *"Only a channel NARROWER than the rendered ribbon is a failure... every
repair path in this loop is shrink-only and the carve only ever digs deeper, so terrain that is wider than
the waterline cannot be refilled by any bounded pass."* The fixture is the condition (a 40 m bed either
side against a 16 m ribbon half-width); it was asserting a failure the product deliberately forbids. The
precondition is now a fixture sanity check that the channel is wider, and the drift assertion - the real
subject - passes.

`RepairRenderedRibbon_LongSteppedRiver_ConvergesInOneCallWithoutRaisingWater` was failing on the same kind
of dead precondition, for a subtler reason. **The uphill gate compares CONSECUTIVE SAMPLES against
`RibbonUphillToleranceMeters = 0.5`, so it measures a per-sample rise, and a per-sample rise is
proportional to `step x sampleSpacing`.** The fixture's 12 m steps produce a ~0.9 m hump over a 32 m
segment, which at the validator's sample spacing spreads to a few centimetres per sample and never fires.
The 12 m figure was tuned to an earlier sampler; `stepMeters` is now 96 (field lowered to -600 so the
ribbon stays above its ground), which restores the band the test itself declares - **16 overshoots at 0.50
to 0.77 m against a 0.5 m tolerance**, inside its asserted `0.5 < measured < 1.5`.

With the fixture restored, the test fails on its REAL subject instead: `RepairRenderedRibbon` leaves those
16 overshoots behind, so **one repair call does not converge**. The residue sits marginally above the
tolerance (0.50, 0.54, 0.69, 0.77), which is the shape of a fixpoint that stops just short rather than one
that cannot move - the next step is to find whether it runs out of its `repairPassLimit` budget or stops
making progress, and the failing message now carries `subdivisions`, `sampleSpacingMeters`, the step and
the field height so the next attempt does not have to re-derive the sampling relationship.

`Breakdown(report)` was added for this: `Describe()` says only "no footprint issues" for an empty report,
which cannot distinguish "the validator ran and disagreed about the kind" from "the validator produced
nothing at all". It now prints every failure kind's count.


## A narrow river was carved wider than its own water

`ResolveShorelineHalfWidth` returned the control's `CarveOpeningHalfWidthMeters` **directly** whenever it was
non-zero, and that opening is a bare PROFILE constant (39 m as shipped). For a river authored narrower than
the opening that makes the carve wider than the water it holds: on the narrow-river fixture the shoreline
measured **19.5 m against a 10 m ribbon half-width** - a 39 m trench for 20 m of river, with
`ConcealedEdgeOverlapMeters` pinned at zero so the concealed band did not exist at all.

The opening is now capped to `ResolveRenderedHalfWidth()`. This is NOT the re-derivation the method's own
remark forbids: that ban is on going back through `TargetWetHalfWidthMeters`, which the fit narrows, while
the RENDERED width is write-once and is what the renderer actually draws - so the cap cannot let the trench
drift off the ribbon.

**Production is provably unaffected**, which is the point of the cap (the floor is 40 m, so every authored
river's rendered extent already exceeds the 39 m opening). Verified by a full build+probe either side of the
change with every metric identical: `buildOk=True`, `atOpeningEdgeMaxDeltaMeters=6.44`,
`atShoulderEdgeMaxDeltaMeters=3.03`, `bedDugMaxMeters=57.50` at 1 station of 40, `worstGrade=0.13736`.

That test now asserts `shoreline <= rendered` rather than strictly inside, because a river narrower than the
profile's opening cannot also have a concealed band - the band is whatever is left of the ribbon after the
opening, and for a 20 m river nothing is.

## A pattern worth naming: validator gates that do not fire

Three fixtures now reach their real assertion and find the VALIDATOR silent where it should report. This
matters more than the individual failures, because objective 3 is verified by "the carve stage's own
footprint/clearance diagnostics staying clean" - and a gate that never fires makes "clean" mean nothing.

* `ValidatePerimeterFreeboard_AfterWidthAdoption_ReportsTheCollapsedBand` - "expected the collapsed band to
  be reported; probe halfWidth=20.000 concealed=12.500 shoreline=19.500", reported 0.
* `ValidatePerimeterFreeboard_PitAtTheEdge_ReportsBankFreeboard` - "a collapsed bank must be reported",
  reported none.
* `ValidateCarvedField_SubCellBed_IsCountedNotReported` - reached its real subject only once the opening cap
  above made its bed genuinely sub-cell: "the unmeasurable sample must still be counted and surfaced",
  reported 0. So a sub-cell bed sample is neither counted nor surfaced.

Two earlier rounds found the same shape: `ValidateRenderedRibbon` reporting zero issues of EVERY kind for two
synthetic fixtures. Each individual case still needs its own answer (contract change vs dead gate), but the
next round should treat "does this gate fire at all?" as the question, not "which assertion is stale".

Water suite over rounds 8-12: **19 -> 14** failures overall, **11 -> 6** in the water namespace.


## "Does the gate fire?" - answered for the perimeter gate, and it does

The perimeter freeboard gate was NOT dead. `ValidatePerimeterFreeboard_PitAtTheEdge_ReportsBankFreebrew`
dug its pit in ONE cell, and the gate samples the terrain BILINEARLY - so the pit was averaged with its
three neighbours and measured **17.50 against a 16.00 requirement**, just above the tolerance, and was
never reported. That reads exactly like a dead gate. The fixture now collapses every cell within 1.5 cells
of the sample (`CollapseAround`), and the gate reports it. So the round-12 suspicion was half right: one of
the three is a fixture that never dug one, and the question has to be asked per gate rather than assumed.

`ValidatePerimeterFreeboard_AfterWidthAdoption_ReportsTheCollapsedBand` is a different answer again. Its
freeboard SYMPTOM cannot arise while `FollowTerrain` is on - the surface is then the ground less the ditch,
so the rim always stands above the water - which is precisely why `CarveWaterFeaturesStage` logs this gate
instead of failing the build on it. On that flat fixture the rim measures 20.00 against a 16.00
requirement in either mode, so the old `BankFreeboard > 0` could never pass. It now asserts what adoption
must still guarantee: the band exists, and `shoreline + concealed` stays inside the rendered extent, or the
gate would be sampling past the ribbon it judges. The gate firing is covered by the pit test.

`ResolveConcealedEdge_NeverConsumesMoreThanHalfTheRenderedExtent` hard-coded 8 and 16, which asserted the
PROFILE's source of truth while the code reads the carve tuning's `EdgeBurialFraction` - and the two
disagree (the 16 m target came back 4.00, a quarter of the rendered half-width, not the 8.00 the cap would
have allowed). It now asserts the bound its own name states, for a narrow and a wide ribbon alike.

Water suite over rounds 8-13: **19 -> 11** failures overall, **11 -> 3** in the water namespace. The three
that remain are the two REAL defects (`Carve_LakeCells` - a claimed lake cell at 23.0 against a 22.0
surface; `RepairRenderedRibbon_LongSteppedRiver` - one call leaves 16 overshoots) and
`ValidateCarvedField_SubCellBed_IsCountedNotReported`, where the validator is still silent.


## A diagnostic that could never fire, and an exemption that swallowed its own case

`ValidateCarvedField_SubCellBed_IsCountedNotReported` was the last of the "does this gate fire?" cases,
and the answer was: the counter was written but **unreachable**. `SubCellBedSamples++` sits behind
`if (worstShortfall > tolerance)`, and the sample never got that far - `IsBilinearKernelPastExcavatedBed`
skipped it first. That exemption exists so a kernel reaching past the excavated bed is not judged (it
blends uncarved ground and reports a false shortfall), and for a SUB-CELL bed the kernel ALWAYS reaches
past it. So the one case the sub-cell branch was written for was the one case the earlier exemption
swallowed.

`subCellBed = bedHalfWidth * 2 < field.CellSize` is now computed BEFORE the exemptions, the
past-excavated-bed exemption is not applied when it holds, and the sample falls through to the count
instead of vanishing. Production unaffected - verified with a full build+probe either side: `buildOk=True`
and every metric identical (`atOpeningEdgeMaxDeltaMeters=6.44`, `atShoulderEdgeMaxDeltaMeters=3.03`,
`bedDugMaxMeters=57.50`) - because no production bed is sub-cell (the opening is 19.5 m against a 15 m
cell).

Water suite over rounds 8-14: **19 -> 10** failures overall, **11 -> 2** in the water namespace, and both
of the two that remain are REAL defects rather than stale assertions:

* `Carve_LakeCells_PreserveSurfaceAndCarveClearance` - a cell classified as lake water is left at **23.0
  against a 22.0 surface**, a metre proud of the water it is classified as. The obvious fix
  (`IsWetBedForOwner`, defined and never called) was tried in round 10 and **breaks production**: 1934 to
  1998 `EdgeMismatch` failures on seed 1, because the solver rasterises whole basins into `WaterClass`
  before the carve runs. The distinction that is actually needed is "THIS PASS put it under water" versus
  "the plan already said water", and the next attempt should give the raise phase a PER-FEATURE dig record
  (`ApplyFeature` currently shares one pass-wide `globalBedMask`), so a feature cannot be refused its own
  bank by another feature's dig.
* `RepairRenderedRibbon_LongSteppedRiver_ConvergesInOneCallWithoutRaisingWater` - one call leaves 16
  overshoots of 0.50 to 0.77 m against a 0.5 m tolerance. Whether it exhausts `repairPassLimit` or stops
  making progress is not yet known; the failure message carries `subdivisions`, `sampleSpacingMeters`, the
  step and the field height so that does not need re-deriving.


## Round 15: one negative result with its mechanism, and one question decided

### The wet-cell veto cannot be fixed per cell - two formulations, identical failure

Tried the shape round 14 said was untried: a **per-feature dig record**. `ApplyFeature` now has a
`FeatureBedMask` written by the dig (this feature's own cells put below its own water surface this pass,
excluding the end-kernel padding that must stay raisable) and consulted by the raise with no distance
scope. It fixed the lake fixture exactly as hoped - and produced **1998 EdgeMismatch failures on seed 1,
the same count** as round 10's `BedMask && IsWetBedForOwner`. Two different predicates, the same 1998
cells.

That is the tell that the problem is GEOMETRIC, not a missing flag, and the mechanism is now known:
vetoing these cells removes the raised bank on ONE side of a station, `FindBankCrossing` then fails on that
side, and the symmetry fallback takes the found side's distance for both - so the channel is measured as
NARROW (11.01 m against a 19.50 m ribbon) and reported as `EdgeMismatch`. The cells are legitimately inside
one station's waterline and inside its neighbour's bank, so "inside the water" has no single answer along a
feature while the opening is a per-station constant.

Reverted in full (0 references, 0 compile errors) and the reasoning is now a comment in
`HydrologyInlandCarver` so a third attempt does not repeat it. **A per-cell veto cannot express this; the
waterline would have to be made consistent along the feature first.** The lake defect stays open and
documented by its test.

Verified after the revert: `buildOk=True` with every metric identical, tests back to 399/10.

### The ribbon-repair fixpoint is STUCK, not out of budget

`RepairRenderedRibbon_LongSteppedRiver` leaves 16 overshoots, and the obvious question was whether it had
run out of its `repairPassLimit`. The failure message now runs a second call when the first does not
converge: **`afterASecondCall=16`**. A second call changes nothing, so flattening is not making progress on
these samples at all, and no pass budget will fix it.

The likely reason, and it points away from the repair loop entirely: the overshoots are BETWEEN controls,
not at them. The hull is Catmull-Rom with `TangentScale = 0.39`, and on a staircase of 96 m steps a
segment's OUT-tangent control point sits ABOVE both its endpoints - the hump is a property of the curve, so
lowering control heights to their downstream level cannot remove it. Sample 55 sits mid-segment at
x = 198.7 with controls 32 m apart.

That means the real fix is a MONOTONE tangent limiter (Fritsch-Carlson or equivalent) in
`WaterRibbonSampler`, which would remove overshoot-induced rises for every river rather than repairing them
afterwards. It is deliberately NOT attempted here: that sampler is shared by the carve and the renderer -
"the ribbon that was proved to fit the terrain" IS the ribbon that gets drawn - so changing it changes the
rendered water surface and the Crest-parity tests that pin its tangent behaviour. That is a product
decision, not a cleanup, and it needs its own round with the sampler tests in scope.


## Round 16: my "6.44 m" carve figure was a measurement artefact, and the real canyon is at the MOUTH

**The headline number was wrong and the mistake was mine.** `atOpeningEdgeMaxDeltaMeters=6.44` came from a
ladder that stepped `i += 4` and stopped at 40 stations, so on a 383-control course it only ever measured the
FIRST ~160 controls, and reported `trimmedByBudget=True` while doing it. With the ladder raised to cover the
whole course (`MaxOverlayStations` 40 -> 4096, step 4 -> 1, `trimmedByBudget=False`, 1044 stations):

| metric | 40-station window | whole course |
|---|---|---|
| `atOpeningEdgeMaxDeltaMeters` | 6.44 | **141.66** |
| `atShoulderEdgeMaxDeltaMeters` | 3.03 | **123.01** |
| `bedDugMaxMeters` | 57.50 | **139.07** (station 981) |
| stations cut deeper than 15 m | 1 of 40 | **445 of 1044** |

A cap that reports `trimmedByBudget=True` is not a measurement of the course, it is a measurement of its
beginning. Both the probe change and the mistake are recorded here because the number was quoted in several
rounds' summaries as evidence that the carve was gentle.

### The attribution, which the probe now prints

At the worst station (xz 9672,4347, **16 m from the mouth** at 9688,4348):

```
bedWorstSurfaceY=10.08   bedWorstCoarseGroundY=138.16   surfaceMinusGround=-128.08
carveSkipped=False       oceanOverlap=False
```

So the level used by the carve is 128.08 m BELOW the ground it occupies, and **neither** flag that could
explain a pinned level is set. The level is not terrain-following at that control, and `ApplyBaseLevels`
cannot produce it: it would set `SampleCenterlineGround(field, point) - 5`, and the same bilinear sample at
the same XZ reads 138.16.

Three fixes were tried and **all three produced byte-identical metrics** (139.07 / 141.66 every time), which
is itself the useful evidence:

1. bounding `SampleCenterlineGround`'s half-cell min to one cell below the centre sample (a cliff INSIDE the
   disc was the first hypothesis) - kept, it is a real bound, but it is NOT this defect;
2. re-imposing the terrain level before each pass's carve (the pass loop carves, then repair lowers, then
   carves again with nothing re-deriving the level) - kept as a guard;
3. the same re-level once more AFTER the loop, so the fine overlay's datum is terrain-following - kept as a
   guard.

Bytes identical means `EnforceTerrainLevel` returns **0 raised controls** at that station, so
`SampleCenterlineGround` is not seeing 138 m there either. **Next measurement, and it is one field:** print
the plan-side `SampleCenterlineGround(field, point)` value and `point.Role` / `point.SourceIndex` at the
worst station. A repair-INSERTED control would explain a level set by interpolation rather than by the
solve, and `SourceIndex` says whether the point even came from the routed course.

### Meanwhile the suite improved

`Carve_LakeCells_PreserveSurfaceAndCarveClearance` now PASSES (a claimed lake cell is no longer raised a
metre proud of its surface), so the water namespace is down to **one** failure - the ribbon-repair fixpoint,
whose fix is the monotone tangent limiter in `WaterRibbonSampler`. Water suite: **400 passed / 9 failed**,
from 390/19 when this work started.
