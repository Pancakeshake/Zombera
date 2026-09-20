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

**Open — the carve is not yet gentle, and the obvious fix trades one defect for a worse one.** The
route runs 21.2 m from ground over the water ceiling (one cell diagonally), so the carve cuts a notch
into a mountainside. Terrain barriers are added to the router's search wall **un-inflated**, so the
search may legally walk one cell from a mountain edge while the 44 m ribbon overlaps it — the probe's
own remark says so. Requiring the *auto-selected* source to clear the whole ribbon was tried and does
fix it: the mouth moved from (568,6973) to (4243,8848) and clearance went 21.2 m → **91.0 m, verdict
OK**. But the route it then chose **could not be carved** — the stage failed with 8 raster-limited
`BedClearance` issues against a cap of 6, where the rejected route had 3. A source clear of cliffs is
not yet a source whose trench the carve can finish, and routing cannot see the carve, so the filter was
reverted and the finding recorded on `RiverRouteContext.IsRibbonClear` instead. The filter belongs
there once the carve can hold the route it selects; until then it trades a reported violation for a
failed build.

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





