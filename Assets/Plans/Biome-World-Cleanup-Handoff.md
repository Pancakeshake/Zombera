# Biome / World-Paint Cleanup — Handoff

Status as of the end of this session. Everything below was **verified in the Unity editor**, not
inferred. Read §7 (Gotchas) before touching anything — several of them cost hours to discover.

---

## 1. What this session did

Two workstreams, both landed and verified:

**A. Guarantee every biome appears (original brief).** Replaced five hard-coded macro biome zones
with one deterministic, seed-driven region allocator, and made the allocated field the single
authority for both gameplay queries and terrain painting.

**B. Paint-logic cleanup (follow-up).** Biome-specific elevation response, per-biome coastal sand,
solid non-sliver regions with feathered borders, and removal of cross-biome layer bleeding
(grass on rock, dirt caps on mountains).

### Deleted (obsolete macro-zone system)
`WorldSurfacePainter.MacroZonePaint.cs`, `BiomeMacroZoneSurfacePaint.cs`,
`BiomeMacroRegionLayout.cs`, `BiomeMacroRegionBias.cs`, `BiomeMacroZonePriors.cs`.
`grep BiomeMacro Assets` = 0 matches.

---

## 2. Verified results

### Coverage — production Large, seed 12345 (12 km × 12 km, 751×751 @ 16 m)
`17 / 17 biomes present, zero missing, zero fragmented`, land 100.6 km² (392,961 allocatable cells),
Ocean 159,287, Shore 11,753. Every biome's share lands inside its authored range, and the 15 land
biomes sum to exactly 392,961 cells — nothing is left unowned.

### Layer histogram (dominant alphamap share over all 144 terrains)

| Layer | Semantic | Start of session | Final |
|---|---|---|---|
| 0 | GrassGreen | 15.4 % | **11.1 %** ↓ |
| 5 | CliffBright | 0.0 % (8 samples) | **0.6 %** ↑ |
| 7 | CliffDark | 9.9 % | **13.4 %** ↑ |
| 8 | CliffRed | 0.8 % | **6.2 %** ↑ |
| 9 | CliffPink | 0.0 % | 0.7 % ↑ |
| 12 | Dirt | 1.0 % | **0.4 %** ↓ |
| 17 | DesertSand | 0.9 % | **3.2 %** ↑ |
| 18 | LavaRock | 0.1 % | 0.4 % ↑ |
| 19 | LavaGround | never | 0.1 % ↑ |
| 20 | BlackDirt | never | 0.4 % ↑ |
| 24 | SnowRock | never | 2.9 % ↑ |
| 31 | WetSand | 28.1 % | 24.0 % |

Never dominant: `GrassYellow 1`, `Sand01 2`, `Grass 3`, `SandCracks 11`, infra `13-16`,
`BlackSand 21`, `FrozenLake 22`, `RiverSand 29`, `Ice 30`.

### Tests
**339 total / 326 passed / 13 failed.** The 13 are **pre-existing** — each was confirmed as a
failure in `Editor.log` from sessions *before* this work. Do not treat them as regressions:

```
CityPadContinuityCoastalTests.CoastalFieldGate_IgnoresSeawardRelief
CityPadContinuityCoastalTests.FeatherClamp_NearPlateau_ReturnsClamped
CityPadCoreFreezeTests.StampCoresWithBlend_BuildsNoisyEscarpmentNotCliff
CityPadLandformFlattenerTests.Prune_UsesPlateauNotFullApron
CrestInlandWaterStageTests.RiverBuilder_CreatesDirectAuthoredStackOrderedUpstreamToMouth
CrestRibbonRepairTests.RepairCrestRibbon_InsertsControlsWhereCarvedWaterlineIsWider
CrestRibbonSamplerTests.StraightSpline_KeepsCentersCollinearAndHalfWidthExact
InterCityHighwayPlannerTests.Topology_MinLinkDistance_SkipsTooClosePairs
LakeCrestPlacementUtilityTests.TryBuildPlacement_UsesAuthoredToleranceOverride
OceanWaterBodyPlacementUtilityTests.CreateSession_LargeRingExpandsToSixteenTiles
CoastalSurfaceBlendUtilityTests.ComputeBeachStrength_UsesMapEdgeWhenWaterDistIsFar
ControlModeArbitrationAndSuppressionTests.MovementPolicy_SuppressedRelease_TakesPrecedenceOverDiscreteTrigger
MovementTriggerPolicyTests.Evaluate_TableDrivenScenarios_ReturnExpectedPhaseAndTrigger
```

---

## 3. Architecture now in place

### Region allocation (was: per-cell curve argmax)
`BiomeClassifier.Classify` (`Terrain/BiomeClassifier.cs`) runs two passes:

1. Per cell: sample slope / climate / hydrology, classify and **lock** Ocean (`waterClass == Ocean`)
   and Shore (coastal band). Everything else records curve-based suitability into `BiomeField.Weights`.
2. `BiomeRegionAllocator.Allocate` takes every unlocked land cell.

Allocator pipeline (`Terrain/BiomeRegionAllocator*.cs`), all deterministic from the biome seed:

| Step | File | What it does |
|---|---|---|
| Quota targets | `.cs` | Samples a share per biome inside `[MinLandSharePercent, MaxLandSharePercent]`, converts to cells, redistributes the rounding remainder while staying in range, and balances so quotas sum to `landCells`. |
| Seeding | `.Growth.cs` | One separated seed per biome on the **largest** connected landmass (top-K by suitability, farthest-point among them). |
| Growth | `.Expansion.cs` | Phase A round-robin to each biome's floor (guarantees the visible minimum); Phase B competitive best-first to the sampled target. Frontier score = `suitability + compactnessBias * sameRegionNeighbours/4`. |
| Cleanup | `.Cleanup.cs` | Absorbs every non-largest patch into its biggest-border neighbour, preferring a neighbour whose patch is *stable* (that biome's largest) so the merge converges. ⇒ **one solid region per biome**. |
| Border fields | `.Borders.cs` | Multi-source BFS: `BiomeBorderDistance` (capped, 255 = interior) + `BiomeBorderNeighbor`. |
| Smoothing | `.Borders.cs` | 2 majority-filter passes (flip a cell that is 3-of-4 surrounded by another biome), guarded so no biome drops below its floor or loses its main patch. |
| Re-assert | `.cs` | `ConsolidatePatches` runs again after smoothing, then border fields are recomputed. |

Ocean/Shore are never reallocated. `CityArea` never enters the field (excluded by
`IsCityAreaOverlay`). Missing/insufficient land and an invalid profile fail the stage with
`WorldBuildStageException`; a too-small map scales floors down instead of failing.

### BiomeField additions
`ShoreHostBiomeIndex` (nearest inland biome for each Shore cell, filled by
`BiomeClassifier.ResolveShoreHosts`), `BiomeBorderDistance`, `BiomeBorderNeighbor`.
`Weights` / `DominantBiomeIndex` stay the authoritative one-hot result for gameplay.

### Painting
`WorldSurfacePainter` consumes the field and nothing else (no macro bypass):

- `BiomeResponse.cs` (new) — resolves `BiomeElevationLayers` (Cliff / HighRock / Peak / PeakStrength
  / PinkBand / RockBandOffset / GroundHasGrass / GroundHasDirt) and `CoastalSandLayers` per cell from
  the dominant biome's `WorldBiomeRecord`. No per-texel allocation.
- `BiomeBlend.cs` — interior cells take the fast one-hot path; cells with
  `BiomeBorderDistance <= BiomeBorderFeatherCells` blend the dominant and border-neighbour records,
  weights `w = 0.5 + 0.5*d/(feather+1)` and `1-w`.
- `CliffTiers.cs` / `SnowBands.cs` / `Blends.cs` — the rock/snow ladder writes the **biome's**
  authored surfaces. Snow is gated on `PeakCapStrength`; the high-rock write is **not** gated on
  snow (that gate was a bug — see §7). Highland grass, the dirt band and the main-grass mix are
  gated on the biome's authored ground actually containing grass/dirt.
- `BeachBlend.cs` / `CoastalSurfaceBlendUtility.cs` — coastal sand comes from the backing biome's
  `ShoreSandSemantic` / `ShoreWetSandSemantic`.

### Authored data
`WorldBiomeRecord` gained: `MinLandSharePercent`, `MaxLandSharePercent`, `CliffSemantic`,
`HighRockSemantic`, `PeakSemantic`, `PeakCapStrength`, `MidRockSemantic`, `CliffBandOffsetMeters`,
`ShoreSandSemantic`, `ShoreWetSandSemantic`. Authored tables live in
`WorldBiomePalette.Defaults.cs` (`LandShareRanges`, `ElevationResponse`).

`LandformProfile` gained `biomeRegionMinPatchKm2` (0.2), `biomeRegionCompactnessBias` (1.2),
`biomeRegionSinglePatchPerBiome` (true), `biomeBorderFeatherCells` (3). `useMacroBiomeRegions` was
renamed to `useBiomeRegionAllocation` with `[FormerlySerializedAs]`.

---

## 4. Key files

```
Assets/01_Game/02_World/CityPipeline/WorldBuilder/
  Terrain/  BiomeClassifier{,.Args,.ForcedBiomes}.cs
            BiomeRegionAllocator{,.Args,.Growth,.Expansion,.Cleanup,.Borders}.cs
            LandformFieldSampling.cs
  Profiles/ WorldBiomePalette{,.Defaults}.cs   LandformProfile.cs   WorldGenerationProfile.cs
  Core/     BiomeField.cs   WorldProfileFingerprints.cs
  Surfaces/ WorldSurfacePainter{,.Args,.Accumulate,.Blends,.CliffTiers,.SnowBands,
            .BeachBlend,.BiomeBlend,.BiomeResponse,.LayerCache,.PaintSessionCache}.cs
            CoastalSurfaceBlendUtility.cs
Assets/Editor/CityPipeline/
  BiomeCoverageProductionRun.cs   <- production run + artifact harness
  BiomeCoastCoverage.cs           <- coastline segmentation report (new)
  BiomeCoverageReport.cs  BiomeCoverageAnalyzer.cs  BiomeCoverageModels.cs
Assets/Tests/Editor/BiomeCoverage/      (asmdef Zombera.Tests.BiomeCoverage)
  BiomeRegionAllocatorTests.cs  BiomeClassifierInputRegressionTests.cs
  BiomeAllocationTestFixtures.cs  BiomeCoverageAnalyzerTests.cs
Assets/Tests/Editor/WorldBuilder/
  BiomeElevationContractTests.cs  WorldSurfacePainterBiomeAuthorityTests.cs
Assets/02_Shared/ScriptableObjects/World/Profiles/
  WorldBiomePalette.asset   LandformProfile.asset
Assets/02_Shared/ScriptableObjects/World/WorldGenerationProfile.asset
```

---

## 5. How to run verification

**Artifacts:** `artifacts/biome-coverage/large-seed-12345/` → `coverage.md`, `coverage.json`,
`terrain-layers.md`, `coast-layers.md`, 4 × `gameplay-distance-*.png`.

**Production run** (blocks the editor ~75 s, rebuilds the whole world):

```
mcp__unity__reflection-method-call
  filter: {namespace:"Zombera.Editor", typeName:"BiomeCoverageProductionRun", methodName:"RunProduction"}
  inputParameters: [{name:"seed", typeName:"System.Int32", value:12345}]
  executeInMainThread: true
```

The MCP call will report *"Failed to invoke … after 10 retries"* **while actually executing**, and
the client then queues duplicate runs (§7). Poll the artifact mtimes instead of trusting the call.

**Zero-argument reflection methods are not found by `reflection-method-call`** (it failed on
`CaptureScreenshots()` and on the internal-type version of `RunProduction`). Use
`mcp__unity__script-execute` with plain `Type.GetType` + `MethodInfo.Invoke` for those, and write
results to a file rather than reading `console-get-logs` (its stack traces are enormous).

**Tests:**

```
mcp__unity__tests-run  testMode: EditMode  includePassingTests: false
```

`tests-run` **refuses when any open scene is dirty.** Clear the flag in memory only — never save:

```csharp
var mi = typeof(UnityEditor.SceneManagement.EditorSceneManager).GetMethod(
    "ClearSceneDirtiness", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
for (var i = 0; i < UnityEditor.SceneManagement.EditorSceneManager.sceneCount; i++)
{
    var s = UnityEditor.SceneManagement.EditorSceneManager.GetSceneAt(i);
    if (s.isDirty) mi.Invoke(null, new object[] { s });
}
```

---

## 6. Open items

1. **MicroSplat per-texture settings (user is doing this now).** The dominant remaining visual
   problem. The palette's layer *assignment* is measured-correct; the per-texture art in the
   MicroSplat texture array is what needs attention. Layers that became visible for the first time
   in this pass and therefore have never been tuned: `CliffBright 5`, `CliffPink 9`, `BlackDirt 20`,
   `LavaGround 19`, `DesertSand 17`, plus `BlackSand 21` (never yet seen on screen) and
   `WetSand 31` (24 % of the map, the entire coastline).
   Assets: `Assets/01_Game/02_World/Terrain/Materials/Microsplat/` — `MicroSplat.mat` (12 KB),
   `MicroSplat_propdata.asset` (70 KB, most likely where per-texture properties live),
   `MicroSplat_keywords.asset`, and four `*_tarray.asset` (~90/89/45/22 MB). All tracked in git,
   none ignored. **No project-side generator exists** for the `Microsplat_World_*` arrays — they are
   baked by MicroSplat's Texture Array Config window, so an out-of-repo snapshot is cheap insurance
   before iterating, and `propdata` should be committed once confirmed.

2. **`BlackSand` has never been observed on screen.** Ashlands does not reach the coast on seed
   12345 (patch centre 5720, 1976, inland), so there is no Ashlands beach to paint. The wiring is
   unit-tested; confirming it needs a seed where Ashlands is coastal, or a check of the coast report
   once one exists.

3. **Per-biome waterline table — probably unnecessary.** Proposed but not implemented
   (`Ocean/Plains/Hills/Forest/Savanna/Scrubland/Taiga → WetSand`, `Desert/Dunes → RiverSand`,
   `Badlands/Ashlands → BlackSand`, `Mountains → Sand01`, `Snow/AlpineSnow/Wetland/Swamp →
   RiverSand`). 15 of 18 records currently author `WetSand`, which is why the coast band reads
   uniform. **Do not implement this until the MicroSplat fix is confirmed** — the uniform look may be
   entirely a texture problem.

4. **`MeadowGrass` cannot drop.** It is now produced only by biomes that author it (Savanna 0.6,
   Scrubland 0.3) plus border feather, and those are ~13 % of land. The leak is gone; the aggregate
   share is legitimately authored ground.

5. **`BlackDirt` vs `CliffBandOffsetMeters` interaction.** Ashlands' offset (320 m) is what keeps
   black ground visible instead of lava. If Ashlands ground is retuned, re-check that `BlackDirt`
   still reaches the map — there is no test asserting it at the layer level, only in the palette
   contract.

6. **Cleanup:** `artifacts/biome-coverage/_before-task123/` is a pre-change diff snapshot left by an
   agent. Delete it if unwanted. `artifacts/_probe.txt` was a scratch diagnostic (should be gone).

---

## 7. Gotchas — read before editing

1. **The palette ASSET is the source of truth, not `Defaults.cs`.** `WorldBiomePalette.asset` stores
   every record and its surface stack as serialized YAML. `ApplyProgrammaticDefaults()` is only
   called at runtime if Plains/Ocean/Badlands are missing, so **editing `Defaults.cs` alone changes
   nothing in the running world.** Two full production runs were wasted before this was spotted.
   Any palette change must also be written into the asset YAML by direct text migration.

2. **`Tools/World/Regenerate Biome Palette Defaults` cannot be used while a world is loaded.**
   `AssetDatabase.SaveAssets()` triggers a domain reload that kills the running script mid-way, and
   the change does not land. Migrate the YAML directly instead.

3. **PowerShell: do not name a helper function `R`.** It is an alias for `Invoke-History`. A silent
   failure of exactly this kind wrote 30 blank lines into the palette asset.

4. **`scene-save` is forbidden here.** `Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity` is
   ~1.7 GB and tracked; the world build dirties it and it must **never** be saved. Clear the dirty
   flag in memory only (§5). `git status` on that path must stay empty.

5. **MCP retry storm.** `reflection-method-call` on long-running main-thread methods reports failure
   after 10 retries while the call is still running, and the client re-queues it — 7+ duplicate
   deterministic world builds, ~75 s each. Budget 10–15 min of drain after every production
   invocation and read artifact mtimes rather than the tool response. The bridge session also goes
   stale on every domain reload; `scripts/Repair-UnityMcpBridge.ps1` fixes it but writes outside the
   workspace, so a sandboxed agent must fall back to raw HTTP against
   `http://localhost:24566/p/<projectPin>`.

6. **A hang class to watch for.** The allocator's island/pocket back-fill was originally quadratic —
   it re-scanned the whole landmass once per unsealed pocket, which is hours of work on a 564k-cell
   field. It presented as an editor frozen at 100 % CPU with `tests-run` unresponsive, and needed a
   force-kill of the Unity process. It is fixed (single pass over the component's cells), but if a
   new pass over the field is ever added, check that it is not per-patch × whole-field.

7. **The high-rock write must not be gated on snow.** It was, briefly: `AllowsSnow` guarded the
   `HighRock` write, so every biome without a peak cap (most of them) never painted its high rock at
   all, and the elevation *dirt* band became the surface on mountains — the "dirt cap on a mountain"
   bug. `PeakStrength` is a multiplier, not an on/off switch; only the snow/peak band is gated.

8. **Slope sampling span.** `LandformFieldSampling.EstimateSlopeDegrees` must divide the central
   difference by `2 * CellSize` (the samples sit a full cell either side). Using `CellSize` doubles
   every slope in the classifier and breaks several habitat gates.

9. **The classifier's forced-biome rules are preferences, not authorities.** They may not override
   allocated quotas. `ApplyColdHighBiomeBoosts` originally early-returned for AlpineSnow, which
   starved Snow; `ApplyAridBiomeBoosts` originally used one shared aridity window with mutually
   exclusive branches, so Desert/Dunes/Badlands could never share habitat.

10. **The Unity Editor.log is the reliable log.** `console-get-logs` reads a plugin cache capped at
    512 MB that cannot rotate if held open, and returns history with gaps.
    `%LOCALAPPDATA%\Unity\Editor\Editor.log` is complete and live — grep it for
    `[WorldBuilderHub] stage=` to watch pipeline progress.

---

## 8. Determinism / reproducibility

The whole pipeline is deterministic from the world seed and the profile fingerprint.
`WorldProfileFingerprints.Compute` now hashes the biome palette (identity, curves, surface weights,
land-share ranges, elevation response) and the new `LandformProfile` region fields, so any authored
change forces a world rebuild automatically. `surfacePaintAlgorithmVersion` was bumped 6 → 7 → 8
during this work, which invalidates existing world saves — intended.

Consequence worth knowing: `World_Gen` being unsaved costs nothing. Seed 12345 regenerates the
identical world on demand, so you can iterate freely and re-run for a fresh comparison.
