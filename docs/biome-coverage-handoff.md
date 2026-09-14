# Handoff — guaranteeing every biome on the 144 km² world

**Date:** 2026-09-14
**Goal:** at least one instance of **every** biome appears on the world map.
**Companion doc:** [`biome-paints-handoff.md`](biome-paints-handoff.md) — MicroSplat paint state, layer indices, and the "how to paint" rules. Read that first for paint mechanics.

---

## 1. TL;DR — the blocker

**82.5% of the map can never show a biome.** In `WorldSurfacePainter.Accumulate.cs:140-171`:

```csharp
var macroZonePainted = !UseFastPaintSampling && !decision.OnEdgeBeachBand &&
    TryApplyMacroZoneSurfaces(...);
if (macroZonePainted) return true;          // <-- biome paint is SKIPPED
if (!decision.ForceBeachSand) ApplyBlendedBiomeSurfaces(...);
```

Measured across a 750×750 sample at 16 m: **463,907 / 562,500 cells (82.5%)** have a macro-zone weight sum ≥ 0.04, so the 17-biome classifier paint never runs there. They get one of five hard-coded 3-layer stacks:

| Zone | Stack | Map share |
|---|---|---|
| NW Badlands | CliffRed / BlackDirt / CliffDark | 19.5% |
| NE Taiga | DryForestFloor / SparseGrass / SnowRock | 19.1% |
| Center Forest | JungleFloor / GrassGreen / Dirt | 16.5% |
| South Desert | DesertSand / Sand / SandCracks | 14.0% |
| SE Scrub | MeadowGrass / SparseGrass / BlackDirt | 13.3% |

Union = **13 distinct layers**. The other 19 terrain layers cannot appear as macro base paint.

The remaining 17.5% isn't clean either: with `UseMacroBiomeRegions` on, `TryApplyFastOrStrongDominant` (`WorldSurfacePainter.BiomeBlend.cs:50-53`) deliberately returns `false`, so it falls to a **soft blend** of every biome ≥ 0.08 weight — averaging biome identity away.

**Conclusion: no amount of classifier tuning fixes this. The paint path must change.**

---

## 2. It's 17 biomes, not 18

`CityArea` **can never be dominant**. `CollectNaturalBiomes` (`BiomeClassifier.cs:71`) filters out `IsCityAreaOverlay` records, so `BiomeField` holds **17** biomes with no `"CityArea"` key; the painter skips it too (`WorldSurfacePainter.cs:297`). CityArea exists only as the runtime city-overlay concept and already appears visually via city pads / lot meshes.

Target is therefore **17 field biomes**, and if Ocean + Shore are treated as the island ring exception, **15 land biomes** need area allocation.

---

## 3. Design direction agreed so far

Chosen route: **partition the map into randomised areas per biome** — a *replacement* for the macro-zone system, not an underlay.

Rejected: making macro zones an underlay. Not double the compute, but it doubles the *authoring* surface (two systems writing every texel → 5–8 layer blends, muddier Height Blended output, and the many-layer sparkle risk already documented in `biome-paints-handoff.md` §5.2).

Replacement deletes four hard-coded files rather than adding to them:

| File | Fate |
|---|---|
| `Terrain/BiomeMacroRegionLayout.cs` (5 radial zones) | replaced by data-driven region allocation |
| `Terrain/BiomeMacroZoneSurfacePaint.cs` (5 stacks) | replaced — palette already holds per-biome `SurfaceWeights` |
| `Terrain/BiomeMacroZonePriors.cs` (8 boosts) | replaced |
| `Terrain/BiomeMacroRegionBias.cs` (climate offsets) | replaced by each biome's own curves |

The painting primitive already exists: `ApplyExplicitSurfaceWeights(map, z, x, layers, WorldBiomeRecord, weight)` paints any biome's stack.

**Exceptions (agreed):** Ocean + Shore come from the existing coastal/beach path. CityArea comes from the city/lot system. Neither is part of the partition.

**Still open — needs a decision:**
1. **Area allocation policy** — equal 1/15 each, or authored min/max per biome with seeded randomisation?
2. **Suitability vs area conflict** — when a biome's natural niche can't hold its target area (Ashlands is the extreme case), do we (a) relax that biome's curves, (b) shrink its area, or (c) place it anyway in wrong-looking terrain?
3. **One authority or two** — does the partition also *set* the biome field (visuals and gameplay agree), or does the classifier stay authoritative for gameplay while the partition only drives paint?

Target world: **the editor / Hub-generated world** (confirmed).

---

## 4. How biomes are actually decided (short version)

`Score_b = Priority_b × TempCurve(T) × MoistCurve(M) × ElevCurve(E) × SlopeCurve(S)`, each factor ∈ [0,1] — a **product**, floored at 0 (`BiomeClassifier.cs:294-312`).

Then **additive** boosts applied after the product, before normalisation, then argmax:
- `ApplyForcedBiomes` (`BiomeClassifier.ForcedBiomes.cs`) — hard-coded per-cell threshold gates, amount × `BoostScale` (1.2).
- `BiomeMacroZonePriors` — macro-zone weight × base × 1.2.

Boost magnitudes are +3…+8 while curve products are ≤ 1, so **the boosts decide the winner; curves barely matter**. Argmax uses strict `>` (`BiomeClassifier.cs:411-417`) → ties go to the **lowest index**. All-zero weights fall back to `Weights[cell,0] = 1` → **Ocean on dry land**, and `Buildability ×= 0`.

Key input ranges (seed 12345, profileVersion 3, Large tier):
- `elevNorm = clamp01((elev + 20) / 720)` → saturates at 1.0 for elev ≥ 700 m, 0 for elev ≤ −20 m
- Temperature spans ≈ 0.09–0.90 and **never reaches 1.0** (elevation penalty `−0.55 × elevNorm`)
- Moisture **saturates at 1.0** anywhere near water (near-water bonus caps at +0.45)
- Slope curves see `slope / 45`, saturating at 45°
- `RadialZone = 1 − SmoothStep(0.35, 1, dist)` → zone maxima are **0.65, not 1.0**

---

## 5. Defects found (all unfixed — none applied yet)

Ranked by likely impact on biome presence:

1. **Slope double-counted.** `LandformFieldSampling.EstimateSlopeDegrees` (`:38-46`, `:96-109`) central-differences over ±1 cell but divides by `CellSize` instead of `2 × CellSize` → every reported slope inflated ~2×. Since `Mountains` gets `+5 × 1.2 = +6.0` whenever `slope > 25`, it is force-boosted over a large majority of the map and crowds out Hills, Badlands, Scrubland, Swamp and Ashlands. `EstimateSlopeDegreesBilinear` in the same file already passes `cellSize * 2f` — strong evidence this is a bug.
2. **Snow is starved by an early return.** `ApplyColdHighBiomeBoosts` grants AlpineSnow `+7` and `return`s when `ElevNorm > 0.74`, so Snow gets **no boost at all above 513 m**. Its only boost window is elev 480–513 m.
3. **Badlands' window is 29 m tall.** Its arid gate caps `ElevNorm < 0.32` while the Badlands branch requires `≥ 0.28` → a 0.04-wide band.
4. **Desert / Dunes / Badlands share one gate** (`T > 0.74 && M < 0.2 && E < 0.32 && > 200 m from water`) so they live or die together.
5. **Ocean cells lose their climate.** `TryClassifyOceanCell` returns before `SampleClimate`, leaving `Temperature = Moisture = Slope = 0` for every ocean-class cell — a latent trap for any future logic reading those fields.
6. **No validation exists anywhere.** `ClassifyBiomesAndBuildabilityStage` only checks that Plains/Ocean/Badlands exist *in the palette*. `WorldBiomePalette.asset` is confirmed to match the programmatic defaults exactly.

Also: **Ashlands' surface layers are painted nowhere** — `LavaRock` (slot 18) and `LavaGround` (19) have **0 painted cells across all 144 tiles**. Only its tertiary `BlackDirt` is painted.

---

## 6. What already exists (tooling built this session)

### Terrain paint snapshot — `Assets/Editor/TerrainSnapshot/`
Menu: **Tools → Zombera → Terrain Snapshot**
- `TerrainSnapshotCapture` — resumable Begin/Chunk/End capture of all terrains' alphamaps + heightmaps
- `TerrainSnapshotDiff` — per-layer weight deltas, change bbox in world coords, change PNG
- `TerrainSnapshotRestore` — restores alphamaps and/or heights, then re-syncs MicroSplat via `MicroSplatTerrainBinder.SyncControlTexturesOnly(terrain)`
- `TerrainSnapshotInventory` — per-layer coverage report
- `TerrainPaintMarkerAudit` + `TerrainPaintMarkerMenu` — reads `FIX_`-prefixed scene markers, samples actual paint + height/slope per marker

### Paint markers — `Assets/01_Game/02_World/Terrain/Markers/TerrainPaintMarker.cs`
`TerrainPaintMarker` component (issue / expected / layerHint / severity / notes). Convention: `FIX_` name prefix, zero rotation, scaled to cover the area, **collider deleted**. Menu: **Tools → Zombera → Terrain Paint Markers**.

### Biome coverage report — `Assets/Editor/CityPipeline/BiomeCoverage*.cs` ⚠️ unverified
`BiomeCoverageAnalyzer` (pure), `BiomeCoverageReport` (live field lookup + durable JSON/markdown), `BiomeCoverageMenu` (**Tools → Zombera → Biome Coverage**). Writes `artifacts/biome-coverage/<label>/coverage.{json,md}` with per-biome dominant cells, km², largest contiguous patch + world bounds, habitat ranges, and an ASCII dominant-biome map. Also `Assets/Tests/Editor/BiomeCoverage/` (own asmdef + 7 tests).

### Evidence on disk — `artifacts/terrain-snapshots/baseline/`
Full paint snapshot of all 144 terrains (290 files, 134 MB) plus reports:
- `inventory.md` — per-layer coverage across the world
- `biome-map.md` — macro-zone map measured from actual paint
- `biome-catalog.md` — the 18-biome palette cross-referenced against painted coverage
- `macro-zone-coverage.txt` — the 82.5% measurement
- `terrain-range-audit.txt` — elevation/slope distribution from all 144 heightmaps

---

## 7. ⚠️ Uncommitted / in-flight state (read before touching anything)

1. **One edit is on disk but NOT compiled or verified.** `BiomeCoverageAnalyzer.ClassifyPresence` was just changed to assign `entry.fragmented` (it was never set, so `fragmented` was always false). The `assets-refresh` that would compile it returned an MCP error (`-32001`), so **the current test result is 6/7 passing with `Analyze_IsolatedCell_IsFragmented` failing**. Re-run the refresh and the tests to confirm.
2. **The Unity MCP bridge keeps dropping.** Symptom: `Session not found` / `Failed to invoke RequestCallTool after 10 retries`. Fix (already used twice this session):
   `pwsh -File scripts\Repair-UnityMcpBridge.ps1` — needs write access to `~/.dsh` (outside the repo). It is **not** a code problem; do not edit game code or restart Unity.
3. **The formal test runner cannot run right now.** `tests-run` refuses when any open scene is dirty, and `World_Gen` is dirty. Tests were verified by reflecting over the `[Test]` methods from `script-execute` instead. **Do not save the scene** to work around this — see hazards below.
4. **Script compiles trigger domain reloads, which destroy the in-memory generation artifacts.** Already happened: `WorldBuilderService.Artifacts` is entirely NULL (`Plan`, `Landforms`, `Orogen`, `Hydrology`, `Biomes`, `Sites`, `CityPads`, `Roads`, `Crossings`, `Tunnels`). This is why the biome field cannot be inspected right now and why the coverage report returns "biome field is null".

---

## 8. Operational hazards

- **The biome field is never persisted.** It lives in a non-serialized private field on `WorldBuilderService`, is cleared by any domain reload, and nothing regenerates it. Per-tile *biome* composition cannot be recovered from disk — only per-tile *layer* composition (via the snapshot). Any biome inspection must dump to disk **in the same session it was generated**.
- **Regenerating the world rebuilds the terrain.** The baseline snapshot gives a restore path (alphamaps + heights), but verify a restore works *before* regenerating, not after.
- **The scene is dirty** with unsaved work. Do not save it casually — 144 runtime `TerrainData` objects would be serialised into the scene file (it is already 76 MB).
- Pre-existing MicroSplat shader errors (`geoNormal`, `ConvertNormalToGradient`, `sampler_objectshaderdiffuse`) are unrelated to this work; `biome-paints-handoff.md` §5.6 documents them as known package-patch fallout.

---

## 9. Suggested next steps

1. **Verify the pending edit** — refresh, re-run the coverage tests, confirm 7/7.
2. **Get real biome data.** The coverage report is written but has never run against a live field. Either run the WorldBuilder through `ClassifyBiomesAndBuildability` (needs a regeneration decision + restore verification first), or check whether the landform/hydrology/classify stages can be re-run in isolation without touching terrain paint.
3. **Answer the three open design questions** in §3.
4. **Then** implement the partition, fix the §5 defects, and lock it in with a coverage test on the real seed.
