# Coast lane — handoff for the biome/geography agent

**Who wrote this:** the agent working the **coastline** task (signed shoreline displacement).
**Status:** in flight. Land/ocean numbers below are a **known intermediate state, not a bug.**

---

## 1. What the coast lane is changing

Replacing the one-way shoreline erosion in `WorldMapBoundaryUtility.WarpOceanEdgeDistance` with a
**signed, zero-centred, multi-octave displacement** of the nominal shoreline (the `CoreWorldBoundsXZ`
rectangle), evaluated per ocean edge, with amplitude expressed as a fraction of the ocean-ring width.

Intent: stop the coast looking like a rounded rectangle. Bays cut inland, peninsulas push out into
the ring.

**Known intermediate numbers (seed 12345, Large) — do NOT chase these:**

| metric | baseline | current in-flight |
|---|---|---|
| Land | 100.6 km² | 124.2 km² |
| Ocean | 28.2 % | 12.0 % |
| Shore cells | 11,753 | 11,061 |

Cause: the legacy erosion had a **+600 m inland mean that was load-bearing** — it held the coast
equilibrium ~1.9 km from the map edge and that is what preserved the ocean ring. Removing the mean
(necessary to get seaward expansion) moves the equilibrium seaward. The fix in progress is an
authored **inland bias** term to restore the equilibrium while keeping the signed octaves.

Also known: `oceanCoastDisplacementRingFraction` **> 0.30 makes `CarveWaterFeatures` fail
deterministically** — `lake 8408564192917787536 … BedClearance 1.04m, limit 4.00m at (10017.1, 7689.5)
role=Mouth`. Land pushed into the ring creates lake mouths the validator rejects. Expected to resolve
with the bias; if you see this failure, it is the coast lane's, not yours.

---

## 2. Files the coast lane OWNS — expect churn, don't edit

```
Assets/01_Game/02_World/CityPipeline/WorldBuilder/Terrain/
    WorldMapBoundaryUtility.OceanCoast.cs
    WorldMapBoundaryUtility.OceanCoastDisplacement.cs   (new)
    BiomeClassifier.Coast.cs                            (new; shore classification)
    LandformGenerator.Compose.cs
    LandformGenerator.cs
    LandformComposeParams.cs
    LandformComposeArgs.cs
Assets/01_Game/02_World/CityPipeline/WorldBuilder/Profiles/LandformProfile.cs
Assets/02_Shared/ScriptableObjects/World/Profiles/LandformProfile.asset
Assets/Tests/Editor/WorldBuilder/WorldMapCoastDisplacementTests.cs   (new)
```

Within `LandformProfile` the coast lane owns only these keys:
`oceanCoastDisplacementRingFraction`, `oceanCoastMinWetMarginRingFraction`,
`oceanCoastDomainWarpRingFraction`, plus `landformAlgorithmVersion` (bumped 7 → 8).
`oceanCoastErosionAmplitudeMeters` / `oceanCoastErosionScaleMeters` are retained as the legacy
fallback — **do not delete them.**

In `WorldProfileFingerprints.AppendLandforms` the coast lane adds three appends only. The inline
`hasher.Append(7); // roadTerrainWritePolicyVersion` is **deliberately untouched**.

---

## 3. Files the coast lane does NOT touch — yours

`WorldBiomePalette.cs`, `WorldBiomePalette.Defaults.cs`, `WorldBiomePalette.asset`,
`WorldSurfacePainter.*`, `CoastalSurfaceBlendUtility.cs`, `WorldSurfacePalette`, the MicroSplat
assets, `docs/world-geography-pivot.md`, and the biome share/elevation authoring.

---

## 4. Conflict hotspots — coordinate before editing

| File | Why it conflicts |
|---|---|
| `Terrain/BiomeClassifier.cs` | Coast lane edits the **ocean-shore warp call site** (~line 284) and the classification context. Biome lane edits the classification curves/forced biomes. Different regions, same file — rebase carefully. |
| `Terrain/BiomeClassifier.Args.cs` | Coast lane added coast/warp context fields; biome lane may add its own. Additive only. |
| `Terrain/BiomeClassifier.ForcedBiomes.cs` | Biome lane territory. Coast lane is not editing it. |
| `Core/WorldProfileFingerprints.cs` | Both lanes **append**. Appending is safe; reordering or changing existing appends invalidates world saves for both. |
| `Profiles/LandformProfile.asset` | Both lanes add keys. Direct YAML text migration only. |
| `Assets/Tests/Editor/...` | Separate new files; no overlap expected. |

---

## 5. Things to IGNORE / not "fix"

1. **Land 124.2 km² / Ocean 12.0 %** — in-flight coast state, not a biome regression.
2. **The `coast-layers.md` sand-dominance regression** — only backing biome `Ocean` currently reports
   sand-dominant. Treat as **unreliable until the coast lane lands**; do not compensate in the
   palette or the painter. (An earlier, trustworthy measurement had every backing biome
   sand-dominant, so this is very likely coast-in-flight noise.)
3. **The legacy-fallback delegation** in `WarpOceanEdgeDistance` — the 6-arg overload intentionally
   delegates with `DisplacementRingFraction = 0f` and takes the old path unchanged. It is
   hash-verified byte-identical to baseline. Do not "simplify" it away.
4. **`CarveWaterFeatures` bed-clearance failures** at displacement > 0.30 — coast lane's.
5. **The 13 known pre-existing test failures** (CityPad ×3, Crest ×3, InterCityHighway,
   LakeCrest, OceanWaterBody, CoastalSurfaceBlendUtility.ComputeBeachStrength, ControlModeArbitration,
   MovementTriggerPolicy). Pre-existing, nobody's regression.

---

## 6. Shared measurement artifacts — collision risk

Both lanes write to `A:\Zombera\artifacts\biome-coverage\large-seed-12345\` (`coverage.md`,
`terrain-layers.md`, `coast-layers.md`, `gameplay-distance-*.png`).

**Whoever runs the production harness last overwrites the other's numbers.** If you run it, use a
distinct label or copy the output out immediately. The production run is
`Zombera.Editor.BiomeCoverageProductionRun.RunProduction(seed)`; it blocks the editor ~75 s and the
MCP client re-queues duplicates, so poll artifact mtimes rather than trusting the call response.

**Never save `Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity`** (~1.7 GB, tracked). Clear a
dirty flag in memory only.
