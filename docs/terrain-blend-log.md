# Terrain blend log — WorldBuilder surface painting

**Purpose.** A running engineering log for the terrain surface-blend lane: what was measured, what
changed, what it did to the numbers, and what turned out to be wrong. Append a section per phase.
Never delete a negative result — three of them are already the most useful entries here.

---

## 0. START HERE (state as of P21m — read this before anything else)

**⚠️ `terrain-tile-seam-handoff.md` IS SUPERSEDED ON ITS MAIN CONCLUSION.** Its TL;DR says the tile seam is a
**vertex-normal** discontinuity and that the **paint is "RULED OUT"**. That is now **wrong**, and following it
will waste a session on a route that document itself says has no viable fix (normals are baked C++-side with no
setter). The measured truth:

> At the boundary between `Terrain_0_6` and `Terrain_1_6` (world **X=1000**), the alphamap steps by **0.678 of
> a layer in ONE 1.95 m texel** — layer 0 `GrassGreen` going `0.000 → 0.678` — in **94 of 512 rows**, in three
> contiguous runs (rows 74..84, 109..152, 448..486; world Z 6145..6164, 6213..6297, **6877..6951**). The last
> run is the one the camera sees. Reproduced identically across a dozen bakes. **It is a paint defect.**

**The same boundary is what the five loose cameras in the scene photograph** (`Camera`…`Camera (4)`), which sit
at X≈881–965 looking at X≈1000 from Z 6998, 7232, 7993, 9949, 11023. So the shape of the camera Z-sweep and the
shape of the defect are the same feature — that is established, not assumed.

### Excluded, each by direct measurement (do not re-test these)

| candidate | excluded by |
|---|---|
| Height stitch | residual **0.00 m** across the edge |
| Vertex normals | controlled inland transect: seam 0.40°/0.24°/0.59°/0.51° at 5/20/80/300 m — inside the inland range |
| Classification field / dominant biome | **same `dom` hash both sides** at the boundary; adjacent cells disagree in only **8 of 220** rows |
| Coastal session grid | smooth (`edgeDist` +**15.00 m** per 16 m cell), and `FromSession=1` on **640,000/640,000** cells |
| Coarse-grid world phase | `WEST col 255 → worldX 998.0469`, `EAST col 0 → 1001.9530` — ±1.9531 m as required |
| Biome-blend regime threshold | soft blend runs on only **1.5%** of texels (108,128 of 6,975,851) |
| `ForceBeachSand` | **0 on both sides** in all 220 differing rows |
| Beach/`GroundHasGrass` boolean | made continuous → **byte-identical** metrics |
| `TryApplyFeatheredBorder`, `TryResolveBeachFeather` | tagged in the census, **no tag ever fired** |
| The coastal sand system entirely | `ApplyCoastalBlend` is **never called** in the seam band (capture EMPTY, 3 bakes) |
| Soften / upscale stages | they read only their own tile's buffer and **cannot** create the difference — it is already in the coarse buffer |
| The **raster height sample** itself | **not excluded — MEASURED as the differing term.** `terrainSampleDiffers=128/128`, `max|dElevAbove|=1.8634 m`, `dSlope=0.0000`. P21m |

### Current state — the blur is the suspect, and the alpha metrics cannot settle it (P21o)

**No fix is applied.** The blur that P21n identified as the stage that creates the step was changed twice this
round and **both changes were reverted**; `AlphamapSoftBlendUtility.Soften.cs` is byte-identical to HEAD.

- **Reflect padding** — worse on the alpha (94 → 99, 0.678 → 0.780). On a linear ramp clamped and reflected
  samples average identically, so padding was never the bias.
- **Full-window divisor `2r+1`** — better on the alpha (94 → 81, 0.678 → 0.439) and **worse in the render**:
  seam-band `mean|dLuma|` 6.42 → 8.42, worst 1-px jump 125 → 167, off-seam unchanged. Reverted.

> **The gate is now `seam-frame` luma, not `rowsOverBar`.** P7 measured the correlation between alpha metrics and
> rendered boundary narrowness at r = +0.15; this round is that gap demonstrating itself on a change that looked
> like a 35% win. Any further blur change must be judged on the rendered frame.

**⚠️ The control moved during this session.** The identical current build measures
`rowsOverBar=80, worstStep=0.675 at row=157` — reproducible on two consecutive bakes — where the archived
`BASELINE-P21l` measures `94 / 0.678 at row=117`. Git confirms the blur is unchanged, so the paint itself
differs; the capture hooks added this session are the prime suspect (they change parallel-loop scheduling, and
P21j records that the coarse buffer's smallest deltas are schedule-sensitive). **Do not compare a metric from
this session against the `94 / 0.678` figures elsewhere in this document** — they describe the pre-P21m build.

**NEXT STEP:** a **cross-tile blur input** — at a tile's edge, use the neighbour's real column instead of a
clamped or reflected copy of the tile's own — judged on `seam-frame`. Two things to get right first: (1) the
bake-loop ordering, so a controlled before/after exists on ONE build rather than across two, and (2) the
`BOUNDARY-HEIGHT-ASSERTION FAIL` (`max|dElevAbove|=1.8634 m`) is still open: the two boundary texels still read
different ground, and the blur is merely the stage that amplifies it.

### How to run anything here

1. Queue a bake: `Zombera.Editor.CoastIterationLoop.QueueToPaintedSurfaces()` via `script-execute` (body-only).
   Queue a probe: `Zombera.Editor.WorldProbeRunner.QueueProbe("seam-detail")` (or `"seam-frame"`).
2. Wait ~90 s for a bake (~20 s for a probe), then read `artifacts/jobs/last-job.txt` — check `running=false`
   **before** trusting `ok`. A `collections must have exclusive access` failure is the known flaky bake: retry.
3. Reports land in `artifacts/probes/<name>.txt`. **Never** do real work inside an MCP call (AGENTS.md §9).
4. **Do not edit code between a bake and its probe.** `seam-detail` re-reads the bake's **in-memory** captures,
   and an `assets-refresh` recompiles and domain-reloads, which empties them — the report then says `EMPTY` while
   the bake was fine. Editing code costs a full bake, so batch instrumentation changes and read the current data
   before touching anything.

**The five traps that have each cost real time in this lane.** (a) Every capture is keyed with an **edge bit**;
a `(tile, row)` key without one silently compares two *east* edges **1000 m apart** and looks like a finding.
(b) A key without a **column** merges a tile's four boundary columns and reads as "the same record at different
scales" — P21k's retracted conclusion. (c) `seam-detail` is **pinned** to `SeamDetailPreferredPair` — to
measure elsewhere you must re-parameterise it. (d) The probe walks **alphamap** rows while the captures are
keyed on **coarse** rows; two sections of one report were being fed the same parameter in different spaces.
`BoundaryLedger` prints both grid numbers and its own row for exactly this reason. (e) A capture's `[same]`
verdict can be **presence-only** — see `SameComposition`, which is not a comparison of weights.

**Read with:**
[`biome-paints-handoff.md`](biome-paints-handoff.md) (paint mechanics, layer indices, MicroSplat state) ·
[`fixes/microsplat-terrain-shading-and-lod.md`](fixes/microsplat-terrain-shading-and-lod.md) (shading/LOD
root causes) · [`fixes/lot-terrain-hardscape-sharp-edges.md`](fixes/lot-terrain-hardscape-sharp-edges.md)
(why control maps render point-sampled) · [`world-builder-pipeline.md`](world-builder-pipeline.md) (stage DAG).

---

## 1. The problem in one paragraph

Natural biome transitions on the terrain read as hard, blocky, mottled regions rather than blends. The
mechanisms that could cause this live in different files — the paint classification, the soften pass, the
splat resolution, the shader's blend mode, MicroSplat per-texture settings — and a screenshot cannot tell
them apart. So the first job was measurement, and the measurement **refuted the leading hypothesis**.

---

## 2. How to measure (fixed rig — do not tune per run)

| Probe | Writes | What it answers |
|---|---|---|
| `paint-blend` | `artifacts/probes/paint-blend.txt` | Transition shape in the **alphamap**: 10-90% crossfade width, intermediate texels, per-texel layer census, writer signature, live painter mode, control-texture resolutions |
| `microsplat-pertex` | `artifacts/probes/microsplat-pertex.txt` | MicroSplat **per-texture** settings from the live terrain's `propData`, plus the authoritative layer→texture mapping |
| `surface-render` | `artifacts/probes/surface-render.txt` + `artifacts/surface/sparkle-<tile>.png` | What the **shader** produces on one fixed tile: luma statistics, **region-boundary width in metres**, and the framed region's alpha competition |
| `surface-sweep` | `artifacts/probes/surface-sweep.txt` | The same, across **12 tiles**, as a per-tile table so rendered boundary width can be correlated against alpha competition |

Queue one (they are mutually exclusive — the job queue refuses a second):

```csharp
// via MCP reflection-method-call, or Tools > World > Probes > ...
Zombera.Editor.WorldProbeRunner.QueueProbe("surface-render");
```

The render rig is **fixed and must stay fixed**: `Terrain_7_3`, 800x500, 240 m horizontal span
(0.300 m/pixel), orthographic top-down, camera 300 m above the sampled surface height, black clear colour,
no MSAA. Change any of it and the numbers stop being comparable.

### Metric definitions

| Metric | Meaning | Notes |
|---|---|---|
| `meanLuma` | frame mean | ~102.5 on Terrain_7_3 |
| `stdDev` | large-scale tonal variation | the broad dark/light regions |
| `meanAbsLumaDelta` | mean |Δluma| between horizontally adjacent pixels | **the edge-hardness measure** |
| `hard(>=25)` / `severe(>=40)` | share of adjacent pairs over the threshold | the tail that reads as a hard boundary |
| `sparkle(>215)` | share of pixels over 215 luma | ⚠️ **no headroom — reads 0.000% before and after every change so far. Not usable as a gate.** |

### Compare decoded pixels, not file hashes

A PNG's SHA **changed** between two renders whose decoded pixels were **identical** (encoder
nondeterminism). This produced a false "the change worked" conclusion once. Always diff pixels:

```powershell
Add-Type -AssemblyName System.Drawing   # then compare GetPixel luma per pixel, count |delta| > 1
```

`changed > 1 luma = 0` means nothing happened, regardless of what the hash says.

---

## 3. Baseline (recorded, Quality, 144 tiles, seed 1)

`paintTiming` is **summed CPU time across workers, not wall clock** — measured concurrency x3.92.

| term | ms (median of 3) | share |
|---|---|---|
| `paintLoop` | 41,916 | 43.2% |
| `upscale` | 27,345 | 28.2% |
| `soften` | 21,665 | 22.3% |
| `setAlphamap` | 4,802 | 5.0% |
| `bind` | 1,110 | 1.1% |
| **`sum`** | **96,998** | |
| stage wall (`PaintNaturalSurfaces`) | **24,761** | 36.2% of 68,491 total |

Sources: `artifacts/coast-loop/last-step.txt`, `artifacts/jobs/last-job.txt`, and the
`[WorldSurfacePainter] paintTiming` lines in `%LOCALAPPDATA%\Unity\Editor\Editor.log`.

`Balanced` and `Fast` have **never been measured** — `SurfacePaintBudgetGate` has no medians to act on.

---

## 4. Phase log

### P0 — measure transition shape *(no change; 2026-09-23)*

**Established.** Painter built the loaded world in `Quality`, `coarseRes=256` → **3.91 m** coarse cells.
Alphamap `512 x144`, 32 layers, `basemapDistance=20000 x144`.

**Closed a loose end.** All 144 tiles have exactly **one** control texture shape — `512x512 x8` — on both
`TerrainData.alphamapTextures` **and** the material's `_Control0..7`. The
`_Control0-3 @ 513 / _Control4 @ 2048` note in `CityLotTerrainPainter.ControlWipe.cs:12-13` is a legacy
MapMagic concern and does **not** apply. Control-map resolution is not a blockiness source.

**The result that reframed everything.** Across 589,824 texels:

```
transitions=5472   hardCuts=0   maxSingleTexelStep=0.11
```

**The alphamap has no hard edges anywhere.** 83% of "transitions" only resolve at >40 texels, and 1,113
never resolve at all. The paint is a **low-contrast mush**, not a mask.

Per-texel census — the mechanism:

| layers at partial weight (0.05-0.95) | texels | | most layers of **one family** partial | texels |
|---|---|---|---|---|
| **5** | **178,960 (30%)** | | **4** | **173,500 (29%)** |
| 4 | 84,383 | | 3 | 105,146 |
| 6 | 73,025 | | 5 | 55,254 |

Seven grass-family layers are co-present: `GrassGreen` 84.6%, `SparseGrass` 41.8%, `MeadowGrass` 32.2%,
`JungleFloor` 25.8%, `GrassYellow` 25.6%, `DryForestFloor` 25.2%, `Grass` 12.6%.

**Infrastructure (layers 13-16) presence = 0.00%** across all tiles — an urban-looking patch is *not*
alphamap paint.

**Refuted:** the three leading hypotheses. The blend is not too narrow, the coarse grid is not the cause,
and a wider box blur would change nothing — there is no gradient to widen.
**Initial (later WITHDRAWN — see P4):** the mush was read as the root cause of the hard boundary. P4
disproved the causal direction: the mush is the symptom of a smooth ramp, and thinning it makes boundaries
*harder*. What P0 actually established is the census itself — a typical texel blends **5 layers, 4 of one
family** — and that height blending has 4 same-family candidates to pick a per-texel winner from.
**Downgraded:** infrastructure/hardscape (0.00% present — latent, not current).

### P1 — MicroSplat per-texture audit *(no change)*

- **Per-layer blend sharpness exists and is switched off.** `interpolationContrast` (row 1 `.a`) =
  **0.000 on 31/32 layers**, `-0.590` on `CliffRed` only. With `_Contrast = 0.400`, every layer in the
  world blends at `cnt = 0.4`. `_PERTEXINTERPCONTRAST` **is** compiled in — the lever works, it is unset.
- **The seven grass layers are byte-identical in every tuned value** (tint, brightness/contrast/porosity/
  foam, saturation, height offset/contrast). Nothing in the propdata separates them.
- **Two levers are not settable at all:** `_NoiseUVParams` and `_HybridHeightBlendDistance` are **not
  declared** in the compiled shader. They are stale entries in `MicroSplat.mat`; enabling
  `_CONTROLNOISEUV` / `_HYBRIDHEIGHTBLEND` **and regenerating** is required before either can be written.
- `CliffRed` is the sole outlier: `interpolationContrast=-0.590`, the highest `heightContrast` (1.87) and
  the highest anti-tile strengths (2.00/1.86/1.18).

### P2 — Grass-family tonal convergence *(applied; small effect)*

Albedo statistics had to be computed **outside Unity** (`isReadable: 0` on every terrain texture) with
`System.Drawing`, against the paths from the probe's live `TerrainData` mapping:

| layer | meanLum | stdLum | p99 | pale>200 | meanSat | localVar |
|---|---|---|---|---|---|---|
| 0 GrassGreen | 62.5 | 21.1 | 121 | 0.00% | 0.551 | 22.7 |
| 1 GrassYellow | 77.7 | 36.9 | 210 | **1.36%** | **0.271** | 37.9 |
| 3 Grass | **103.7** | 36.2 | 190 | 0.43% | 0.618 | 36.3 |
| 4 SparseGrass | 74.9 | 28.4 | 160 | 0.00% | 0.432 | 29.7 |
| 23 JungleFloor | 73.7 | 22.6 | 128 | 0.00% | 0.381 | 21.5 |
| 26 DryForestFloor | 57.0 | 34.3 | 150 | 0.04% | 0.417 | 32.3 |
| 27 MeadowGrass | 66.2 | 28.6 | 123 | 0.00% | 0.486 | 32.2 |

Family mean luma spans **57.0 → 103.7 (1.82x)**. `Grass` (103.7, the locally-authored
`grass_albedo.png`) is the outlier; `GrassYellow` is both the palest (3x the others) and the least
saturated.

**Change.** `Tint` (row 1 rgb) is a verified multiplicative per-channel albedo scale
(`albedo.rgb *= ptTints0.rgb`). Absolute scales, band ±8% about the presence-weighted mean (69.3):
L0 1.021, L1 0.964, L3 0.722, L26 1.119 (L4/L23/L27 were already inside the band).
`interpolationContrast` preserved.

| metric | before | after | Δ |
|---|---|---|---|
| meanLuma | 102.59 | 102.52 | −0.07 |
| stdDev | 11.13 | 11.09 | −0.36% |
| meanAbsLumaDelta | 3.491 | 3.449 | **−1.20%** |
| hard (>=25) | 0.192% | 0.185% | **−3.6%** |
| severe (>=40) | 0.022% | 0.021% | **−4.5%** |

**Verdict: directionally correct, not decisive.** Luma held flat while edge hardness improved, which is
the signature of smaller tonal steps rather than a darker image. The dominant competition in frame is
L0 (45.7%) vs L1 (33.2%), whose albedo luma gap went 15.2 → 11.1 (**−27%**), but that dilutes to ~1-4% in
raster metrics because it is two of six contributors. **Visually it is still the same image.**
Frames for `Terrain_7_3` centre: L0 0.457, L1 0.332, L3 0.049, L4 0.024, L12 0.034, L27 0.104, **L26 0.000
(absent)**.

### P4 — same-family cap *(built, baked, measured, REVERTED — this is the most important entry here)*

**Hypothesis (from P0/P1):** the typical texel blends 5 layers, 4 of one family; that mush is the root
cause, so capping members-per-family should fix it.

**What was built.** `WorldSurfacePainter.FamilyLimit.cs` enforces an invariant on the finished weights: at
most `cap` members of one `SurfaceLayerFamily` may hold weight at a texel, the rest are zeroed and the texel
renormalized. Policy lives in `TerrainPaintProfile.sameFamilyLayerCap` (0 = off), set by
`PaintNaturalSurfacesStage` so a rebuild cannot inherit a stale value. Family comes from the palette semantic
via `SurfaceLayerFamilies` — one owner, shared with the probes.

**The splat responded exactly as designed** (`paint-blend`, cap=1 vs cap=0):

| census | cap=0 | cap=1 |
|---|---|---|
| most layers of one family partial | **4** (173,500) | **1** (402,997) |
| 5+ same-family partial | 178,960 (total-layer count) | 17,127 |
| distinct partial families, mode | 2 | 2 |

**The render got dramatically worse.**

| metric | cap=0 | cap=1 | Δ |
|---|---|---|---|
| meanAbsLumaDelta | 3.450 | 4.446 | **+28.9%** |
| hard (>=25) | 0.168% | 0.602% | **+257.6%** |
| severe (>=40) | 0.020% | 0.040% | **+106.4%** |
| meanLuma | 103.03 | 97.23 | −5.8 |
| stdDev | 11.085 | 11.282 | +1.8% |

94.9% of the frame changed, so this was a real global change and not noise.

**Why it backfired — and this inverts the earlier reading.** Dropping the lower-weighted same-family
members and renormalizing leaves the survivor holding MORE of the texel, so the splat moves *toward
one-hot* (the census confirms it: the modal partial-layer count fell from 5 to 2). A one-hot splat has no
ramp to blend along, so every biome crossover becomes a step between two whole layers.

**So the multi-layer mush was the SYMPTOM of a smooth weight ramp, not the cause of the hard boundary.**
The cause is downstream of the alphamap: height blending collapses that smooth ramp into a per-texel winner,
and the winner flips with texture noise rather than geography. Fixing it means changing how the ramp is
**rendered** — blend mode, per-texture interpolation contrast — not thinning the ramp out.

Reverted (`before=1 after=0`), rebuilt, and the `paint-blend` census returned **bit-identical** to the
original baseline (`transitions=5472 hardCuts=0 maxSingleTexelStep=0.11`, 4-family mode at 173,500). The cap
is retained as a **default-off diagnostic** only, with the negative result recorded in its own tooltips.

**Methodology finding: `paint-blend` is fully deterministic, but ms is not.** Identical configuration
measured `PaintNaturalSurfaces` at **24,761 / 24,047 / 26,219 ms** across three rebuilds — a **5.6% spread**,
wider than the ±4% assumed. The cap=1 build's −714 ms is therefore **within noise and must not be claimed as
a speedup**. Any ms claim below ~6% needs repeated runs, not one pair.

### P5 — per-texture interpolation contrast *(applied, measured, REVERTED)*

**Hypothesis.** `cnt = clamp(perTexRow1.a + _Contrast(0.4), 0.0001, 1)` scales how hard the height blend
picks a per-texel winner. Row 1 `.a` was 0.0 on 27 of 28 natural layers, so every layer blended at the same
`cnt = 0.4`. Lowering it should keep the weights near the smooth alpha ramp instead of collapsing them.

**Notable reframe:** `CliffRed`'s `-0.590` is **not an anomaly** — it clamps to `cnt ≈ 0.0001`, i.e. it is
the *one layer already configured for near-linear (soft) blending*. P1 read it as a stale edit; it is a
meaningful value.

**Change.** Row 1 **channel 3** (not `PerTexFloat.InterpolationContrast`, which points at `Tint.g`) set to
`-0.39` on all 27 natural layers → `cnt = 0.01`. `Tint.rgb` preserved (P2's values survived). Infrastructure
13-16 left at 0.0.

| metric | before | P5 | Δ |
|---|---|---|---|
| meanAbsLumaDelta | 3.450 | 4.070 | **+18.0%** |
| hard (>=25) | 0.168% | 0.486% | **+188.8%** |
| severe (>=40) | 0.020% | 0.025% | +25.6% |
| meanLuma | 103.03 | **94.91** | −8.1 |
| pale px (>140) | 466 | **58** | −408 |
| pale px (>170) | 8 | **0** | −8 |

**So the render-side softening ALSO made boundaries harder — and the −8.1 luma explains why.** Near-linear
blending lets every partial-weight layer contribute. The low-weight members of each biome stack are **dark**
(Dirt, WetRock, CliffDark at ~0.1), so letting them show darkens and dirties the ground, exactly as the
mirror case (pale grass) sparkled under `_NORMALIZEWEIGHTS`. **The mush is unrenderable in *both*
directions because the co-present stack members are visually far apart** — which is the strongest argument
yet for the P2 convergence approach rather than any blend-mode switch.

One genuine win worth keeping in mind: **P5 eliminated the pale specks** (466 → 58, and >170 → 0). If that is
ever wanted on its own, apply the softening **only to the layers that carry the pale speckle**
(`GrassYellow`, `Grass`) rather than all 27, which should avoid the global darkening.

Reverted: 27 natural layers back to `a = 0.0`, with `CliffRed (L8)` restored to its own `-0.590`.

### P6 — post-upscale soften *(applied, measured, REVERTED)*

**Hypothesis.** The transition probe reports a maximum single-texel alpha step of 0.11; at 1.95 m/texel an
11% weight swap between layers ~30 luma apart would indeed be the observed ~3.45 mean adjacent-pixel delta.
Quality deliberately softens on the 256 coarse grid only (`_softBeforeUpscaleOnly = true`), so the
512-resolution gradient survives. Enabling a full-resolution pass should attack it directly.

**Change.** One line: `_softBeforeUpscaleOnly = false` in `ConfigureQualityPaintIteration`.

| metric | before | P6 | Δ |
|---|---|---|---|
| meanAbsLumaDelta | 3.450 | 3.437 | −0.4% |
| hard (>=25) | 0.168% | 0.164% | −2.4% |
| severe (>=40) | 0.020% | 0.019% | −2.6% |
| stdDev | 11.085 | 11.028 | −0.5% |
| `soften` (CPU ms) | 21,665 | **130,451** | **+502%** |
| stage wall | 24,761 | **46,987** | **+90%** |
| whole build | 68,491 | 90,798 | +33% |

**2.6% of quality for +90% of the largest stage. Reverted.**

**The cost model was wrong and is now corrected:** the perf report's "+2.8 s wall per extra pass" was
measured on the **coarse 256 grid**. The 512-grid blur is ~**6x** more expensive per pass, because it has 4x
the texels and the active-layer plane copies dominate. Do not extrapolate coarse-grid soften costs to
full-resolution passes.

**And it kills the gradient theory:** blurring the full-resolution alphamap harder barely changed the
render, so the alphamap's texel-scale gradient is **not** the source of the visible hardness either.

### P8 — ROOT CAUSE FOUND AND FIXED: the splat weight curve

**How it was found.** The owner dropped a `Capsule` marker in the scene and asked for a straight-down camera
at it. That single act did what seven phases of aggregate probing had not: it reproduced the artifact.

Marker at **(1952.04, 227.68, 5699.83)** → `Terrain_1_5`, a wetland (`SwampMud` 41%, `WetSand` 21%,
`Dirt` 18%, `GrassGreen` 11%, `WetRock` 8%). Rendered at 240 m and 60 m spans: **a hard, axis-aligned
stair-stepped boundary with ~4.1-4.5 m steps** — the reported artifact, reproduced.

**Three measurements isolated it:**

1. **The boundary is not in the alphamap.** Reading the actual alpha over exactly that 60 m frame: the
   sand-family weight ranges **0.188 → 0.234** — total variation **4.6%**, largest single-texel step
   **0.003**. There is no region and no boundary in the alpha, yet the render shows a hard split.
2. **It is not lighting.** Rendering the same frame with **every light disabled** — the staircase *survives*.
   So it is an albedo/UV feature of the shader, not slope shading.
3. **`ptCurveWeight` (attribute row 19, channel `.r`) is `0.0010` on all 32 layers**, not the documented
   default. The shader evaluates:

   ```hlsl
   weights.x = lerp(smoothstep(0.5 - r, 0.5 + r, weights.x), weights.x, r * 2);
   ```

   At the default `r = 0.5` the lerp factor is `1.0`, so the smoothstep term is **discarded** and the weight
   passes through unchanged. At `r = 0.001` the lerp factor is `0.002` and the smoothstep window is
   `[0.499, 0.501]` — **a binary threshold on every splat weight, per pixel, before any blending.**

**The mechanism.** A uniform, smooth alpha whose weights all sit below 0.5 is thresholded into an arbitrary
per-texel winner, so a **4.6% alpha variation flips the visible surface**. The flip follows control-map
texel quantisation, which is why the steps are grid-aligned. And because the two sides show different
textures, the split survives with the lights off.

**The fix.** One value: `row19.r = 0.5` (neutral) on all 32 layers. Propdata-only, no shader regeneration,
no repaint, zero cost to the paint stage.

| frame | metric | before | after | Δ |
|---|---|---|---|---|
| 240 m | stdDev | 25.58 | **12.97** | **−49.3%** |
| 240 m | meanAbsLumaDelta | 4.802 | 3.839 | −20.1% |
| 240 m | hard (>=25) | 0.613% | **0.113%** | **−81.6%** |
| 240 m | pale px (>140) | 10,624 | **0** | −100% |
| 60 m | stdDev | 20.63 | **13.29** | −35.6% |
| 60 m | hard (>=25) | 0.204% | 0.161% | −21.1% |
| 60 m | pale px (>140) | 9,848 | 1,876 | −81.0% |

`AFTER-fix-240m.png` and `AFTER-fix-60m.png` show the staircase **gone**, replaced by a smooth organic
gradient. This is an order of magnitude beyond anything P2-P6 achieved (0.4-3.6%).

### ⚠️ P4, P5 and P6 must be re-evaluated — their verdicts are not trustworthy

The threshold is **upstream** of every knob those phases turned:

| phase | what it changed | why the verdict is void |
|---|---|---|
| P4 | number of same-family candidates | candidates are still thresholded at 0.5, so fewer candidates just means a different arbitrary winner |
| P5 | height-blend contrast `cnt` | applied **after** the weight threshold, to weights the threshold had already mangled |
| P6 | smoothing the alphamap | the threshold **discards** smoothness, so blurring the alpha first can only move the flip contour slightly - hence the observed 2.6% |

They were measuring the difference between two states of a signal that the shader throws away. Do not cite
their numbers as evidence about blending; re-run any of them that still matters now that the threshold is
gone. P0-P3 are unaffected — they measured the alphamap and the material, not the blended result.

### ⚠️ Correction to the P8 claim: P5 is CONFIRMED, not void

P8 asserted that P4, P5 and P6's verdicts were void because they were measured through the curve-weight
threshold. **That is wrong for P5, and it was tested rather than assumed** — see P11 below. P5's "softening
the blend makes it worse" reproduces *more strongly* now that the threshold is gone. P4 and P6 remain
untested post-fix and should not be cited either way.

The general lesson still holds (a downstream operation can hide an upstream change) — it just turned out not
to be what was happening in P5.

---

### P18 — rock-layer-only blend contrast *(applied, NEGATIVE, REVERTED)*

**The reasoning that motivated it.** Re-reading what `shore-paint` actually measures — the **dominant** layer
per sample, not weight — showed the coastal rock is a **low-weight accent** (cliff layers are dominant on
<1% of shore samples) yet covers ~63% of the owner's frame. So the rock is being *promoted to visibility by a
per-texel winner selection*: a craggy rock albedo has high local height variance and wins the height-blend
contest in patches against smoother grass and sand. That is the same class as P8, and it is the real "two
subsystems fighting".

**Change.** Per-layer interpolation contrast (row 1 `.a`) to `-0.25` on the **rock layers only** —
`CliffBright (5)`, `CliffDark (7)`, `CliffPink (9)`, `SnowRock (24)`, `WetRock (28)` — leaving grass, sand and
soil at `0.000` so the decisive blending P8 restored is preserved. `CliffRed (8)` already ships at `-0.590`
and was left alone; it is the precedent that some rock layers were *meant* to blend softly.

| metric | P17 | P18 | Δ |
|---|---|---|---|
| hard (>=25) | 5.469% | **7.592%** | **+38.8%** |
| meanAbsLumaDelta | 8.494 | 9.330 | +9.8% |
| stdDev | 32.71 | 35.95 | +9.9% |

**Negative.** Milder than P5 (which made *every* layer linear, +140%) but the same failure: the rock's craggy
high-frequency albedo becomes visible **everywhere at partial weight** instead of concentrating into patches.
Spreading a detailed texture is *busier* than confining it. Reverted.

### P19 — re-centre the shelter field *(mean, then median — NIL both times, REVERTED)*

P15 framed the 3:1 exposed/sheltered split as a zero-crossing bias, so shifting the field should rebalance it.

| attempt | shore-band split afterwards |
|---|---|
| baseline | sheltered 278 / exposed 839 |
| subtract the grid **mean** | **278 / 839 — byte-identical** |
| subtract the grid **median** (forces 50/50 by construction) | **278 / 839 — unchanged counts** |

**Both nil, and the two nulls together are the finding.**

- The mean-null says the field is **already mean-centred**, so the 3:1 is a **count** asymmetry from the
  magnitude distribution — many shallow recesses, few strong protrusions. A small shift cannot move a value
  across zero when the typical magnitude is much larger.
- The median-null is not a contradiction, it is the point: the median balances all **562,500** cells, and the
  map is overwhelmingly inland, so it says nothing about the ~**1,239 cells the design actually consumes**.
  **Centring a whole field cannot rebalance a coastal subset.**

Reverted, with a do-not-retry note left in the code beside `BuildShelter` so this is not attempted a third
time. Bake restored (`ok=true`, `PaintNaturalSurfaces = 24,894 ms`).

### The law this lane established

Now **five** independent confirmations, and it should govern any future attempt:

> **Reducing the decisiveness of layer selection makes this terrain look WORSE, every time.**

| change | effect on hard-pixel share |
|---|---|
| P4 same-family cap (fewer candidates) | **+258%** |
| P5/P11 all-layer blend contrast | **+140%** |
| P18 rock-layer-only blend contrast | **+38.8%** |
| P16 widen the shelter range | **+9.2%** |
| P14 smooth union (combine terms gently) | −4% |
| **P8 remove the splat weight threshold (restore information)** | **−82%** |

The one large win came from **removing a threshold** — restoring information the shader was discarding. Every
attempt to soften, grade, thin or smooth has gone the other way. The mechanism is consistent: this coast's
appearance is a per-texel winner contest, and an undecided contest is what reads as patchy.

### Final position

**The defect is fixed.** P8 was the reported artifact and it was a single value. Everything since has been
≤4% or negative, across nineteen phases.

**What remains at the owner's camera is design, not a defect.** Rock on exposed shore is intended and
documented; the exposed share is 68% because that is how this coastline's high-pass is distributed (P16/P19
ruled out saturation and re-centring as explanations). The rock arrives as a low-weight accent that wins
per-texel visibility (P18).

**The only un-tried lever that is neither "reduce decisiveness" nor field rebalancing is to paint less rock** —
reduce the coastal blend's rock coefficients (`shelf * 0.55/0.4`, `cliff * 0.55/0.25`, and their `WetRock`
terms at `CoastalSurfaceBlendUtility` lines 273-283). That is a direct magnitude change, it falls outside the
law above, and it is art direction on intended behaviour, so it is the owner's call rather than a defect fix.

### P17 — feather the beach-presence stack swap *(applied, NEAR-NIL, KEPT on principle)*

**Hypothesis.** `ResolveBeachlessShoreId` tests `presence >= _beachPresenceBareBelow` and swaps an **entire
biome stack** on the result (the coastal sand family against the inland host). A hard test on a continuous
noise field draws that swap along a contour — the same shape of defect as the splat weight curve (P8), whose
removal was this lane's only large win.

**Change.** `_beachPresenceFeatherBand = 0.15f` (serialized on the painter, 0 restores the hard swap). Inside
the band both stacks are laid down with complementary smoothstepped weights, the same construction
`TryApplyFeatheredBorder` already uses. **The threshold itself does not move**, so the design is untouched.

⚠️ One Unity trap avoided on the way: **`Mathf.SmoothStep(from, to, t)` interpolates BETWEEN from and to — it
is NOT a smoothstep of `t`.** Using it here would have returned a value in `[lo, hi]` rather than `[0, 1]`.
The smoothstep is applied explicitly to the normalised position.

| metric | start | P14 | P17 |
|---|---|---|---|
| meanAbsLumaDelta | 8.568 | 8.501 | **8.494** |
| hard (>=25) | 5.714% | 5.477% | **5.469%** |
| stdDev | 33.25 | 32.71 | 32.71 |
| meanLuma | 118.19 | 119.74 | 119.74 |

**Effectively nil (−0.08% / −0.15%).** The presence band is simply not crossed across that view: the coast
there sits inside one lobe of the 420 m presence noise, so the swap is not being made in frame. Kept, because
where the band *is* crossed it replaces a step with a gradient and it costs nothing — but it is not a fix for
what the owner is looking at. `_beachPresenceFeatherBand = 0` reverts it in one field.

### Where this lane actually stands

Seventeen phases. The honest summary, because the marginal return is now near zero:

| | |
|---|---|
| **One real defect found and fixed** | P8, the splat weight curve: **−82% hard pairs.** Everything else in this lane together is under 5%. |
| **The painted alpha was never the problem** | P0 established it (no hard cuts, 0.11 max step) and fourteen phases have confirmed it. |
| **What remains at the owner's coast is DESIGN, not a defect** | Rock on exposed shore is intended; 68% of the shore band classifies exposed, which is a property of that coastline's shape, not a bug (P15/P16). |
| **Four nulls and two negatives since P8** | P9 no effect · P12 no effect · P14 −4% · P16 +9% · P17 −0.1%. Threshold-hunting has stopped paying. |

**The one structural finding that is still unexploited: two subsystems disagree about what an exposed coast
is.** The `shore-paint` probe measured exposed shore's alphamap as **GrassGreen 50.4% / Sand 38.7% with no
cliff layer in the top six** — the biome stack does not consider exposed shore rocky. Yet
`CoastalSurfaceBlendUtility` adds `CliffPink`/`CliffDark`/`CliffBright`/`WetRock` on that same ground, and
P13 measured it as the **sole owner of `CliffPink`**. So the rock is an overlay fighting a grass-and-sand
base, decided per texel by a different set of terms.

**That disagreement, not any blend coefficient, is why the coast looks patchy.** Reconciling it — gating the
coastal blend's rock response by how rocky the ground actually is, rather than by shelter alone — is the
principled remaining fix, and it is design work, not a bug fix. The blunt alternative is to reduce the
coastal blend's rock coefficients directly.

### P16 — widen the shelter range *(applied at 0.5, NEGATIVE, REVERTED to 1.0)*

**Hypothesis (from P15).** `scale = 2/(radius*cellSize)` saturates the shelter field at ±32 m, making it
near-binary, so grading it should feed the design's `exposed` term a smooth signal and rebalance the 3:1
exposed/sheltered split.

**Change.** An explicit, revertible `ShelterRangeMultiplier = 0.5f` on the scale — ±64 m for full range,
touching no threshold and no blend coefficient.

**Result — it did neither of the two things it was supposed to do.**

| | before | after |
|---|---|---|
| sheltered / exposed / ambiguous | 22.4% / 67.7% / 9.8% | 20.4% / **64.2%** / 15.4% |
| exposed shore composition | GrassGreen 50.4%, Sand 38.7% | GrassGreen 50.9%, Sand 38.1% |
| **hard (>=25)** | 5.477% | **5.983%** (+9.2%) |
| meanAbsLumaDelta | 8.501 | 8.706 (+2.4%) |

The 3:1 ratio held, and the render got **worse than it started** (5.983% against the original 5.714%).
Reverted; bake restored (`ok=true`, `PaintNaturalSurfaces = 25,566 ms`).

**Two conclusions.**

1. **The skew is in the SIGN distribution of the high-pass, not in its saturation.** Doubling the range moved
   only 2 percentage points, so the coastline's deviation amplitude greatly exceeds 32 m and most of the shore
   band genuinely sits on the negative side of the local mean. Grading the magnitude cannot change which side
   a cell is on.
2. **Reducing decisiveness makes this coast busier, not smoother** — the same result as the same-family cap
   (P4, +258%), the blend-contrast softening (P5/P11, +140%), and (mildly) this one. Grading `exposed` down
   also reshapes the wet/dry sand bias it modulates, so the per-texel contest gets *less* decided, and an
   undecided contest is what reads as patchy.

### The pattern across the whole lane

Worth stating plainly, because it now has four independent confirmations and it should steer the next choice:

| kind of change | examples | outcome |
|---|---|---|
| **Removing a hard THRESHOLD** (restoring information) | **P8 curve weight** | **−82% hard pairs. The only large win.** |
| Smoothing how terms COMBINE | P14 smooth union | −4%, visually nil |
| Changing how many candidates compete | P4 same-family cap | +258% |
| Grading/softening a driver | P5/P11 blend contrast, P16 shelter range | +140%, +9% |
| Changing a contributor floor that is never read | P12 biome blend floor | 0% |

**So the productive direction is to find and remove the remaining hard thresholds, not to soften outputs.**
The strongest remaining candidate is `_beachPresenceBareBelow = 0.35` — a hard threshold on a noise field
that the docs call *"the ONLY input to the beach-region decision"*, and which `ResolveBeachlessShoreId` uses
to swap an entire biome stack (the sand family against the inland host). A hard stack swap along a noise
contour is exactly the shape of defect P8 turned out to be.

### P15 — the shelter field's calibration *(measurement; found the skew)*

**Ran the existing `shore-paint` probe**, which rebuilds the shelter field from the terrain with the same
`BiomeOceanDistance` algorithm the classifier uses and splits the shore band by it.

| shore band (0 < h <= 7m) | n | share | top layers |
|---|---|---|---|
| sheltered (shelter > 0.05) | 278 | **22.4%** | Sand 55.8%, GrassGreen 37.8% |
| exposed (shelter < -0.05) | **839** | **67.7%** | **GrassGreen 50.4%**, Sand 38.7% |
| ambiguous | 122 | 9.8% | — |

**Two findings.**

**1. The classification is 3:1 biased toward exposed.** The whole design rests on splitting a coast into
coves and points — "sand collects in coves, rock holds the exposed points" — but 68% of the shore band is
classed exposed. So the "rock on points" rule is being applied to two-thirds of the entire coastline, which
is why rock covers ~2/3 of the owner's camera frame.

**2. The probe's own acceptance test FAILS.** Its stated criterion is *"if sand sits in coves and rock on
points, SHELTERED should be sand-dominated and EXPOSED cliff-dominated."* Sheltered is sand-dominated (Sand
55.8%) ✓ — but **exposed is GRASS-dominated (GrassGreen 50.4%, Sand 38.7%)**, with no cliff layer in the top
six. So the biome stack does *not* paint rock on exposed shore; the rock in that view arrives as an
**overlay** from the coastal blend (P13: CliffPink 275,093, WetRock 514,190 deposits) fighting a grass/sand
base per texel. That mismatch is the patchiness.

**3. The calibration, quantified.** `BiomeOceanDistance.BuildShelter`:

```csharp
var blurred = BoxBlur(distance, width, height, radius);          // radius 4 cells = 64 m
var scale   = 2f / (radius * Mathf.Max(0.5f, cellSizeMeters));   // 2 / (4 * 16) = 0.03125
shelter[i]  = Mathf.Clamp((distance[i] - blurred[i]) * scale, -1f, 1f);
```

It is a high-pass of the ocean-distance field, and `scale` sets its range: **the field saturates at only
±32 m of deviation from the local mean.** On a 12 km map with 16 m cells that is a very small scale, so
`shelter` is effectively **binary almost everywhere** and exposed-vs-sheltered comes down to which side of the
local mean a cell happens to fall on. There is no graded "a bit exposed" — the design's `exposed` term is fed
a near-binary signal, and 68% of it sits on one side.

**This is the lever, and it is upstream of every blend coefficient.** Candidates, in order of how
design-preserving they are:

1. **Widen the shelter scale** so the field is graded rather than saturated (e.g. halve `scale` → ±64 m for
   full range). Feeds the existing `exposed` term a smooth signal instead of a binary one, changing no
   coefficient and no threshold.
2. **Centre the field** so the exposed/sheltered split is closer to balanced. 3:1 is not a coastline's shape;
   it is a bias in the zero crossing.
3. Only then revisit the coastal blend's rock coefficients — P14 showed that tuning the *arithmetic* there
   buys ~4%.

### P14 — smooth union on the coastal rock terms *(applied, KEPT — small but real)*

**Hypothesis.** The two rock terms in `CoastalSurfaceBlendUtility` were combined with `Mathf.Max`:

```csharp
var shelf = t * midSlope * Lerp(0.45f, 0.9f, detail);
shelf = Mathf.Max(shelf, t * exposed * Lerp(0.4f, 0.7f, detail));   // and the same shape for `cliff`
```

A max is continuous but its **derivative is not**: where the two terms cross there is a crease, and since
both terms are products of noise-derived factors (`detail`, `macro`) the crossing line wanders — a plausible
source of patchy rock-vs-sand edges.

**Change.** A quadratic smooth union, `SmoothMax(a, b, band)`, with `band = 0.15f`. At `a == b` it returns
`max + band/4`, so it **fills** the crease rather than shaving the peak; away from the join it converges to
`Mathf.Max` exactly. Both call sites changed (the `shelf` and `cliff` terms). Design preserved: rock still
holds exposed points and steep faces.

| metric | before | after | Δ |
|---|---|---|---|
| hard (>=25) | 5.714% | **5.477%** | **−4.1%** |
| meanAbsLumaDelta | 8.568 | 8.501 | −0.8% |
| stdDev | 33.25 | 32.71 | −1.6% |
| meanLuma | 118.19 | 119.74 | +1.6% |

Cost-neutral (`PaintNaturalSurfaces = 25,935 ms`). **Kept — a strict small improvement.** But **visually the
patches remain** (`SMOOTHMAX-camera-view.png` beside `RESTORED-camera-view.png`).

**So the crease was NOT the dominant mechanism.** The honest reading: the dark patches *are the rock*, and
rock covers roughly two-thirds of that coast because `exposed = Clamp01(-p.Shelter)` is high across most of
it. The blend arithmetic was never the problem — **`Shelter`'s calibration is**: if the field is near zero or
negative over most of a coast, the exposed/sheltered discrimination that the design depends on ("sand collects
in coves, rock holds the exposed points") is not resolving coves from points there, so nearly the whole
frontage reads as exposed and the surviving sand reads as blobs. That is the same "scatter of blobs" the
file's own comment describes.

**Next lever with real leverage: measure `Shelter`'s distribution across that coast** — the way
`WorldProbeCatalog.ShorePaint`'s `BuildShelterGrid` already rebuilds it from the terrain — and see whether the
field actually separates coves from points at this location, or sits near zero everywhere. If it is flat, the
fix is in the shelter/ocean-distance construction, not in the coastal blend.

### P13 — write attribution by CODE PATH *(instrumentation; complete census)*

**What was built.** The painter already tallied per-LAYER deposits (`TallySemanticWrite`,
`WorldSurfacePainter.ElevationBands.cs`), which cannot answer "who painted this". A path dimension was added
(`WorldSurfacePainter.WriteAttribution.cs`): a `PaintWritePath` enum, a `[ThreadStatic]` current-path field
(the tile workers paint in parallel, so a plain field would attribute one worker's writes to another), a
**static** `long[]` matrix incremented atomically, and a report written to **`artifacts/paint-attribution.txt`**.
The matrix is static and available in all builds because the hooks sit in runtime code (an editor-only API
would not compile); only the report file is editor-guarded. Paths are tagged at the five branches of
`AccumulateBiomeWeights`, and **`CoastalSurfaceBlendUtility.Add` and `CityPadSeawardSurfaceStamp` now call
`TallyExternalWrite`** so the direct-write painters are counted instead of silently missing.

**Result — the complete census.**

```
PATH BiomeStack       20 layers (authored biome stacks; Mountains x4 at 576,819 each, Scrubland x4 at 1,064,232 each)
PATH CoastalSand      (nothing)
PATH InlandWater      (nothing)
PATH ElevationOverlay (nothing)
PATH EdgeCoastal      (nothing)
PATH CoastalBlend     CliffBright 137,203 | Sand 452,213 | CliffDark 137,890 | CliffPink 275,093 | WetRock 514,190 | WetSand 388,305
PATH QuayStamp        (nothing)
```

**Two conclusions, both measured:**

1. **`CoastalSurfaceBlendUtility` is the SOLE owner of `CliffPink`** — the rock accent covering 63% of the
   owner's camera frame — and a major writer of `WetRock` (514,190 deposits) and `CliffDark` (137,890). The
   elevation/cliff overlay paths that P12 blamed **deposit nothing at all**.
2. At that location the counts from the biome stack and the coastal blend are **comparable in magnitude**
   (`WetRock` 893,108 vs 514,190), so the coastal blend is not a minor accent — it is half the surface.

**Is it a bug? No — it is documented art direction, tuned several times already.** `CoastalSurfaceBlendUtility`
lines 250-255:

> *"Shelter shapes the shore: sand collects in coves, rock holds the exposed points. Slope cannot express
> this - a flat exposed point and a flat sheltered bay have identical slope, which is why the beach band used
> to paint ~28% CliffDark regardless of shape... Shelter now biases the beach rather than vetoing it; the
> presence gate is what decides whether there is a beach at all."*

The file records several prior tuning rounds against the same family of symptom ("a scatter of blobs", "beads
of sand", "the 'all wet sand' measurement", "67% of the seabed painted WetSand"). **So the rock on exposed
points is intended, and the fix is an art-direction decision, not a defect to patch.**

**One hypothesis ruled out on the way:** the beach **cluster fill** (lines 291-300), which deliberately
overrides the per-layer cap so sand wins a cell, is *not* the hard edge — `BeachClusterAt` returns
`SampleBeachPresence`, a **420 m-scale noise field**, so its gradient is hundreds of metres wide.

**What is left that is genuinely a defect candidate:** the *hardness* of the rock-vs-sand transition, i.e. the
per-texel contest between a dark rock albedo and pale sand, and the `Mathf.Max(cliff, t * exposed * ...)`
terms (lines 272, 278) that give an `exposed` shore cliff rock **regardless of steepness**. Whether to widen
that ramp is the owner's call; the machinery is now instrumented well enough to measure any attempt.

### P12 — biome blend floor *(applied at 0.20, NO effect, REVERTED to 0.08)*

**The measurement that came first.** Before changing any biome data, the alphamap was sampled at the points
actually visible from the owner's camera (ray vs terrain, bisection, 960 samples). That measurement **killed
the planned fix**: `BlackSand` is **absent** from the view entirely, so removing `Shore`'s authored
`BlackSand 0.1` would have done nothing. What is actually there:

| layer | meanWeight | present |
|---|---|---|
| 6 Sand | 0.1673 | 79.2% |
| 29 RiverSand | 0.1429 | 80.6% |
| 23 JungleFloor | 0.1371 | 78.2% |
| 0 GrassGreen | 0.1306 | 75.1% |
| 7 CliffDark | 0.0790 | 67.0% |
| 26 DryForestFloor | 0.0715 | 58.1% |
| 28 WetRock | 0.0714 | 65.7% |
| 31 WetSand | 0.0695 | 49.5% |
| 9 CliffPink | 0.0605 | 62.9% |
| 12 Dirt | 0.0343 | 30.5% |
| 5 CliffBright | 0.0337 | 21.4% |

**Eleven layers, no dominant surface** — heaviest 0.167, the rest 0.03–0.14. With eleven near-equal
candidates any renderer must still pick per texel, and the pick is arbitrary. The dark patches are
`CliffDark` / `WetRock` — dark rock albedos present over two-thirds of a coastline.

**The lever, and its result.** `BiomeBlendMinWeight` was a `const 0.08f`; the repo already documented it
(`biome-coverage-handoff.md`: *"a soft blend of every biome &gt;= 0.08 weight - averaging biome identity
away"*). It was promoted to `TerrainPaintProfile.biomeBlendMinWeight` (plumbing kept) and set to **0.20**.

| | floor 0.08 | floor 0.20 |
|---|---|---|
| contributors above 1% | 11 | **11** |
| heaviest layer | 0.167 | **0.167** |
| every layer's mean/present | — | **bit-identical** |
| meanAbsLumaDelta / hard% | 8.568 / 5.714 | 8.550 / 5.689 |

**No effect whatsoever.** Reverted to 0.08 (the knob stays; the value returns to shipped). Bake cost-neutral:
`PaintNaturalSurfaces = 24,938 ms`.

**WHY it did nothing, and this is what localises the problem.** `ApplyBlendedBiomeSurfaces` **returns early**
through `TryApplyFastOrStrongDominant` whenever a dominant biome resolves — and with
`biomeDominantThreshold = 0.62` it does resolve here. `ApplySoftBiomeBlendLoop`, the **only** reader of
`BiomeBlendMinWeight`, is therefore never reached. The eleven layers come from **one biome's stack plus the
auxiliary overlay paths** — elevation rock bands, cliff tiers, the mid-rock accent (`CliffPink`), coastal
sand, and the inland-water river-sand path — none of which consult the biome blend floor.

**So the next place to look is the overlay/rock-accent paths, not the biome blend loop.** Candidates:
`WorldSurfacePainter.CliffTiers.cs`, `BiomeResponse.cs`, `SnowBands.cs`, `ElevationBands.cs`, and the
`MidRockSemantic` / `CliffSemantic` accents (`EvaluateMountainSurfaceWeights`). `CliffPink` and `CliffBright`
are painted over a beach 63% and 21% of the frame respectively, which is semantically wrong for a coastline
regardless of what it does to blending.

### P9 — control-map sampling: point → linear *(applied, NO measurable effect, KEPT)*

**Hypothesis.** After P8 the "squares" were suspected to be the 1.95 m control texels rendered as
nearest-neighbour blocks. The 2026-08-24 sharp-edge patch had switched all control sampling to
`shared_point_clamp_sampler`.

**Change.** The 16 control-map sites in `microsplat_terrain_body.txt` and the corresponding **96** sites in the
generated shader moved to `shared_linear_clamp_sampler`. **Precision mattered:** the shader has **156** pointsampler
sites, of which **54 sample `_PerTexProps`** — a *data* texture where every texel is one layer's property set,
so interpolating it would blend different layers' properties. Only the 96 `_Control0..7` / `_CustomControl0..7`
sites were changed. `HasErrors: false` after reimport.

| metric | before | after | Δ |
|---|---|---|---|
| meanAbsLumaDelta | 8.634 | 8.555 | −0.9% |
| hard (>=25) | 5.890% | 5.711% | −3.0% |
| meanLuma | 118.24 | 118.34 | — |

The rendered image is visually identical. **So the squares are NOT control-map point sampling.** Kept anyway:
linear interpolation is the correct filter for a weight field and is a prerequisite for any smooth blend, and
the patch it reverses existed to keep *hardscape* crisp — which is moot at 0.00% hardscape presence. Revert is
the inverse substitution on those same 112 lines.

### P10 — the tiling scale test *(diagnostic; reverted)*

**Change.** `_TriplanarUVScale` (1,1) → (0.25,0.25), i.e. 4× coarser tiling, then render.

| | (1,1) | (0.25,0.25) |
|---|---|---|
| meanAbsLumaDelta | 8.562 | **5.096 (−40%)** |
| the "shingle" quilting | present | **gone** |
| the dark crack patches | present | **present, and did not scale** |

**Two different things were being conflated in the render:**

1. **The shingle/scale quilting is the TEXTURE TILING.** At `_TriplanarUVScale = (1,1)` a texture repeats every
   **1 m**, so a beach-cobble albedo tiles once per metre and reads as an obvious regular pattern rather than as
   a beach. Scaling it 4× removes the quilting. This is a tiling/anti-tile configuration question, not a blend
   question.
2. **The dark crack patches are SPLAT-DRIVEN.** They did not scale with the tiling, so they are a layer winning
   in patches — see P11.

### P11 — P5 re-tested under valid conditions *(applied, measured, REVERTED — CONFIRMED NEGATIVE)*

**The dark patches.** The `Shore` biome's authored stack is
`Sand 0.6 / WetSand 0.2 / BlackSand 0.1 / Dirt 0.1`. `ApplyExplicitSurfaceWeights` applies **every** member at
`scale x entry.Weight` with no per-member floor, so two **dark** layers are painted at ~0.1 weight across the
whole coast. Under height blending they win in hard-edged patches; that is the dark crack pattern.

**Test.** The lever for that is per-layer interpolation contrast, i.e. exactly P5. Set row 1 `.a = -0.25` on the
28 natural layers (`cnt` 0.40 → 0.15) and rendered from the owner's camera.

| metric | before | after | Δ |
|---|---|---|---|
| meanAbsLumaDelta | 8.555 | 12.088 | **+41.3%** |
| hard (>=25) | 5.711% | 13.725% | **+140.4%** |
| stdDev | 33.44 | 43.56 | +30.3% |

**So P5 reproduces, harder, with the threshold gone. Softening the blend is NOT the fix for this** — it lets
those dark members contaminate everything instead of winning in patches. Reverted (`L8` back to its own
`-0.590`; curve fix verified still at `row19.r = 0.500`).

**The fix this points to is authoring/weight, not blending:** give `ApplyExplicitSurfaceWeights` a
**per-member weight floor** — skip members below a threshold and renormalize the record's remaining members so
the ground keeps full coverage. That removes invisible-but-dark low-weight members generically across every
biome, in one place, instead of editing art data. Needs a rebake.

### P7 — region-boundary metric + correlation sweep *(measurement; no terrain change)*

**Why.** Five consecutive changes moved a whole-frame variance number that could not be tied back to the
artifact (P4: +258% on that number, picture unchanged). Before another terrain change the metric had to
measure the thing being complained about.

**What was built.**
- `SurfaceRenderMetrics.cs` — **region-boundary width**, the metric that was missing. Scan lines take a
  multi-scale step `d(w) = smoothed[i+w] - smoothed[i-w]`; the width is the smallest window at which the
  step reaches 80% of full, reported **in metres** so it is directly comparable to the alphamap ramp width
  from `paint-blend`. One sample per crossing via local-maximum suppression.
- `surface-sweep` probe — renders 12 tiles with the fixed rig and reports, **per tile**, the rendered
  boundary width **next to the alpha competition measured in the same framed region**, so the same-family
  hypothesis could be correlated instead of assumed.

**A sampling bug was found and fixed.** `SortedTiles` is row-major (x then z), and `StrideSelect` uses a
stride of `count/max` = 144/12 = **12, exactly the row length** — so the first sweep sampled only
`Terrain_0_0, 1_0, 2_0 … 11_0`, the map's southern **edge row** (ocean, coast, sand), not the interior. The
sweep now walks a **coprime stride (13)** so it cuts across rows on the diagonal.

**Result (12 tiles, diagonal).** Pearson r against the share of boundaries narrower than 0.9 m:

| predictor | r vs narrow% |
|---|---|
| `partialLayers` (alpha mush) | **−0.744** |
| `sameFamilyPartial` | **−0.515** |
| the per-pixel `hard%` metric all five phases used | **+0.153** |

**Three conclusions, all quantified:**

1. **The alpha mush correlates with SOFTNESS, not hardness.** More simultaneous partial layers → *fewer*
   narrow boundaries, at r = −0.74. This is the inverse of the hypothesis that drove P0-P4, and it
   independently confirms P4's inversion on a representative sample.
2. **The per-pixel metric was measuring something unrelated** — r = +0.15 against actual boundary
   narrowness. So P4's "+258%" and P5's "+189%" were movements in a number that does not track the artifact.
   A concrete demonstration: `Terrain_6_6` has per-pixel `hard%` = 20.5 and `narrow%` = 18.8, while
   `Terrain_8_8` has `hard%` = 0.155 and `narrow%` = 19.8 — **the same boundary narrowness with a 132×
   difference in the metric.** Across the sweep `hard%` spans 0.155%..20.5% while `narrow%` spans only
   2.3%..24.4%.
3. **Rendered region boundaries are broad**: mean width **7.8-14.9 m on every tile**, with `narrow%` (≤0.9 m)
   mostly under 20%.

**So the paint side is exonerated, and the metric has been replaced with one that measures the complaint.**

### ⚠️ The remaining gap: the rig may not see the artifact at all

Every measurement above is a **top-down 240 m** frame. The two screenshots that started this are **oblique**
and cover a far larger area. At a grazing angle texel steps, triplanar behaviour and the distance-noise
features all render differently, so a top-down rig can legitimately report broad boundaries while an oblique
view of the same ground looks hard.

**Not one of the seven phases has reproduced the reported artifact.** That is the honest state, and the next
step is to obtain a frame that does — either the tile and world position from the original screenshots, or an
oblique rig variant — before any further terrain change.

### P3(b) — the pale specks *(3 probes, all NEGATIVE, all reverted)*

Visible in the render as isolated pale dots. Tested and **all produced zero changed pixels**:

| probe | hypothesis | result |
|---|---|---|
| `_TraxTextureBlend` 1 → 0 | trax albedo height-blended into every layer | **negative** (inert: it only scales `traxBuffer`, which is 1 with no trax painted) |
| `_TraxInterpContrast` 0.7 → 0 | trax pass residual | **negative** |
| `_NoiseHeightData` amplitude 0.15 → 0 | procedural FBM perturbing the blend winner | **negative** |
| `detailPrototypes` | terrain detail meshes | **ruled out** (`= 0`) |

All three restored; revert verified at **0 changed pixels** vs the P2-after baseline.

**The specks are a red herring.** Measured magnitude on a 400,000-pixel frame:
`px>140 = 466 (0.117%)`, `px>170 = 8`, `px>200 = 0`, against a mean of 103. They are ~+30-luma isolated
features. **They are not the artifact that matters** — the broad tonal regions are.

---

## 5. Traps (each cost real time; read before touching this lane)

1. **`MicroSplatPropData.SetValue` does not push the texture.** It writes only the internal `values[]`
   array; the shader samples `propTex`, refreshed solely by an explicit **`GetTexture()` / `Apply()`**.
   Without that call a per-texture edit is silently invisible. This produced a **false no-op
   measurement** (every metric identical to 4 dp) before it was caught.
2. **A PNG hash is not a change detector.** Two renders with identical decoded pixels had different SHAs.
   Diff pixels.
3. **`PerTexFloat.InterpolationContrast` is a trap.** It resolves to row 1 **channel 1**, which is
   `Tint.g` (1.150 on all layers). The shader reads row 1 `.a`. Writing blend sharpness through that enum
   accessor overwrites the green tint and leaves the blend unchanged.
4. **`GetVector` on a Float property returns all zeros**; `GetFloat` on a Vector property likewise.
   `_Contrast` is a Float. This reported a confident false `0.000` twice.
5. **`_NoiseUVParams` and `_HybridHeightBlendDistance` are not declared** while their keywords are off, so
   they cannot be written at all. Keyword + regenerate first. Use `Material.HasProperty` to check.
6. **`_TRAXSINGLE` and `_SNOWFOOTSTEPS` are coupled** — `#if _TRAXSINGLE || _TRAXARRAY ||
   _TRAXNOTEXTURE || _SNOWFOOTSTEPS` guards the whole `ApplyTrax` path, so snow-footsteps alone pulls in
   the trax sampling.
7. **Terrain textures have `isReadable: 0`**, so `GetPixels` fails. Compute pixel statistics offline with
   `System.Drawing` against paths from the live `TerrainData` mapping.
8. **`Terrain.transform.position.y` is the tile's BASE**, not its top, and `size.y` is the full vertical
   extent. A camera placed off the bounding-box top can look down into empty space and return an all-black
   frame — which the luma statistics will happily report as a perfect result (zero sparkle, zero edge
   hardness). The rig now samples `Terrain.SampleHeight` and **fails loudly** on an empty frame.
9. **The .mat asset and the terrain's runtime material are different instances**
   (`liveSharesTemplate=False`). Write both. 1 template + 144 terrains = 145 materials.
10. **There are 49 `microsplat_layer_*.terrainlayer` assets for 32 layers**, with two claiming the same
    trailing index. Resolve the layer→texture mapping from the **live `TerrainData.terrainLayers`**, never
    from filenames.
11. **Render safety.** `SceneDirtiness.ClearForTests` **before and after** any test run; never save
    `World_Gen.unity`. Queue probes via `EditorJobQueue` (one at a time, bounded, idempotent) — never put
    world-sized work in an MCP call.
12. **Make edits idempotent.** Write **absolute** values, not deltas: an MCP client retry re-runs a call,
    so a delta compounds (`0.748^n`).
13. **`paint-blend` is deterministic; ms is not.** Two rebuilds at identical configuration produced a
    **bit-identical** census — and `PaintNaturalSurfaces` at 24,761 / 24,047 / 26,219 ms, a **5.6% spread**.
    Never claim an ms change below ~6% from a single before/after pair.
14. **A paint-side change does nothing until the world is rebaked.** Editing `TerrainPaintProfile` or the
    painter changes only *future* texels; measure the render before AND after a
    `CoastIterationLoop.QueueToPaintedSurfaces()` rebuild (about 70 s).
15. **The pipeline default is `cap = 0` for the same-family rule and must stay there** — see P4. Its
    tooltips carry the negative result so it cannot be switched on by mistake.
16. **⚠️ `ptCurveWeight` (propdata row 19, channel `.r`) MUST be 0.5.** The shader computes
    `weights = lerp(smoothstep(0.5-r, 0.5+r, w), w, r*2)`. At 0.5 the lerp factor is 1.0 and the weight is
    unchanged; at ~0 it is a **binary threshold on every splat weight**, which discards the alpha entirely
    and produces hard grid-quantised region boundaries that no paint-side or blend-mode change can fix.
    This project had it at **0.001 on all 32 layers** and it was the root cause of the reported artifact.
    The `microsplat-pertex` probe now always dumps row 19 and warns.
17. **A downstream operation can make upstream changes unmeasurable.** P4/P5/P6 tuned the paint and the
    blend, all of it downstream of a threshold that threw the tuned signal away — so their negative verdicts
    are void rather than informative (see P8). Before trusting a negative result, check that the quantity
    being changed actually survives to the point being measured.
18. **Aggregate probes can miss a localised defect.** `paint-blend` averaged over 144 tiles and reported
    `hardCuts = 0`, `maxStep = 0.11` — all true, and all irrelevant: the artifact was a minority of
    transitions at specific places. One owner-placed marker found it in a single step.

---

## 6. What has been eliminated, and what the metrics cannot see

Five mechanisms have now been tested and struck out. This is the most useful table in the document.

| mechanism | test | verdict |
|---|---|---|
| Coarse paint grid / too-narrow blur | P0 transition probe | **refuted** — no hard cuts, 0.11 max step, 83% of transitions resolve at >40 texels |
| Control-map resolution | P0 control audit | **ruled out** — one shape everywhere, 512x512 x8 |
| Infrastructure layers unsoftenable | P0 census | **latent only** — 0.00% infill presence |
| Terrain detail meshes | P3(b) | **ruled out** — `detailPrototypes = 0` |
| Trax / snow-footsteps / noise-height FBM | P3(b), 3 probes | **refuted** — zero changed pixels each |
| Too many same-family layers | P4 cap=1, full bake | **refuted, inverted** — hard pairs **+258%** |
| Height-blend winner pick (blend contrast) | P5, `cnt = 0.01` | **refuted** — hard pairs **+189%**, and it darkened 8 luma |
| Alphamap texel-scale gradient / blur width | P6 full-res soften | **refuted** — −2.6% for **+90%** stage cost |

Sanity check on the first and last rows together: the alpha is smooth (P0) **and** blurring it harder changes
almost nothing (P6). The weight field is not where the visible hardness lives.

### P20 — the tile boundary itself: three mechanisms tested, all struck out

The report that opened this phase was *"stop the tiling cutting the painting, make the paint flow into the
next tile."* That is a claim about TILE BOUNDARIES specifically, so it is testable in a way the general
"blending looks bad" complaint is not. Three candidate boundary mechanisms exist. All three are now excluded.

| # | mechanism | how it would show | result |
|---|---|---|---|
| B1 | Height/geometry break at the join | stitch residual > 0, a gash or slit | **ruled out** — worst residual **0.00 m over a 1000 m edge**; all four tiles at the corner report `h = 130.4` |
| B2 | Paint/alpha discontinuity at the join | alpha step at the edge ≫ the same step inland | **ruled out** — `seam-detail` ratio profile: edge **0.50**, rising to **3.00** only 48 texels inland. The edge is the SMOOTHEST part of the profile |
| B3 | Normal discontinuity at the join | kink at the seam ≫ kink inland at the SAME separation | **ruled out** — controlled transect below |

**B3 is the one that needed care, and an earlier number in this session was WRONG.** A first pass measured
the angle between terrain normals 0.8 m apart at the seam and got **21.60°**, against **1.20°** at the tile
centre, and reported a 18x ratio. That comparison is invalid: it changes the SUBJECT (rough mountain ground
at the edge vs. smooth ground at the centre) rather than holding it fixed, so it measured terrain roughness,
not a seam.

The valid test holds the separation fixed at 0.8 m and slides the PAIR inland along the same border:

| offset from seam | mean kink over 0.8 m | worst |
|---|---|---|
| 5 m | 0.40° | 1.17° |
| 20 m | 0.24° | 0.79° |
| 80 m | 0.59° | 3.12° |
| 300 m | 0.51° | 1.37° |

The seam is **inside the inland range**, and the single worst value in the whole transect (3.12°) is at
80 m inland. There is no normal seam.

#### The measurement itself was wrong twice — read this before trusting any seam number

The first `seam-detail` was disqualified, and finding out why is the most useful result of the phase.

- **It never touched the boundary.** It measured a WORLD offset of 1.5 texels on each side, which lands on
  left texel 510 and right texel 1 — comparing `A[510]` against `B[1]` while **skipping `A[511]` and `B[0]`**,
  the only two texels that actually touch. It reported "edge ratio 0.50, the smoothest row" about a boundary
  whose touching texels differ by up to **0.678**. A step count cannot straddle a boundary: it must compare
  the last texel of one tile with the first of the other. The probe now reads by **texel index**, not by world
  offset, which also removes any dependence on world→texel rounding.
- **It judged the wrong place.** Its pair selection was "lowest-indexed tile with a right neighbour", so it
  measured `Terrain_0_0`/`Terrain_1_0` while the reported camera stands on `Terrain_0_6`/`Terrain_1_6`. It now
  **pins the reported pair** and only falls back if that pair is not loaded.
- **Its denominator could be zero.** The ratio divided by a pooled "typical adjacent step", which is 0 on
  one-hot ground, producing ratios of 0.00 or 6.28 for neighbouring rows. It now reports an **absolute
  per-pair step bar (0.25 of a layer)** alongside the ratio, so a one-hot neighbourhood cannot make the
  answer undefined.
- `Terrain_0_6` reports `meanPartialLayers=0.000 / presence 0:GrassGreen=100%`, which reads as a saturated
  tile. It is not: `MeasureFrameCensus` always reads the tile's **centre window**, and this tile's middle is
  uniform grass while its shoreline corner holds **eleven** layers. The report line is now labelled as a
  centre window so it cannot be misread as a whole-tile census.

Re-measured correctly on `Terrain_0_6` → `Terrain_1_6`, 64 stations, texel pair by texel pair:

| texel pair | medianStep | maxStep | over 0.25 bar | ratio |
|---|---|---|---|---|
| **boundary straddle** | **0.0000** | 0.6784 | 12/64 | 0.00 |
| one texel out | 0.0000 | 0.6941 | 12/64 | 0.00 |
| two texels | 0.0000 | 0.6941 | 12/64 | 0.00 |
| six texels | 0.0000 | 0.8784 | 14/64 | 0.00 |
| 24 texels | 0.0039 | 0.9882 | 21/64 | 0.06 |
| 48 texels | 0.4431 | 1.0000 | 49/64 | 6.28 |
| 96 texels | 0.8510 | 0.8980 | **64/64** | 12.06 |

**This is the opposite of a seam: the step GROWS with distance from the boundary.** The boundary straddle is
the smallest row in the table, and 96 texels inland every station clears the bar. At the boundary itself 52
of 64 stations step exactly 0.000; the 12 that do not (0.53-0.68) are the same phenomenon that dominates the
interior, just rarer at the edge. A join defect would decay outward — this strengthens inward.

The render agrees: the edge-centred frame for this pair is continuous across the seam, same water shade
either side, with the stipple running straight through it.

> **Trap, added to section 5 below:** a probe that compares "at the seam" against "somewhere inland" is
> measuring two different places, and terrain varies between places far more than a seam does. Every
> boundary claim must hold the SUBJECT fixed and vary only the DISTANCE TO THE EDGE. `seam-detail`'s
> profile does this; the ad-hoc checks that produced 21.60° and 18x did not.

**Consequence for the lane.** Every mechanism by which a tile boundary could cut the paint is now excluded,
and the same conclusion is reached independently from the camera frame: at the two real seams crossing the
reported screenshot, luma changes by **0.41** and **0.25** across the join while the largest jumps anywhere
in the same scans are **1.74** and **3.90**, both at unrelated screen positions. Whatever the user is seeing
in that frame, it is **not occurring at a tile boundary**, and no seam-directed fix can remove it.

One structural check that was previously assumed rather than verified: the ocean is a **single global Crest
`WaterBody`** sized from `WorldTerrainBoundsResolver` to the whole terrain footprint (not per tile), so water
cannot carry a per-tile seam either.

The remaining candidates are all MATERIAL-side and tile-independent — the same 11-layer mush
(`23=0.196 29=0.216 0=0.149 6=0.145 26=0.098 ...`, top-two gap **0.02**) that renders everywhere, plus the
MicroSplat per-texture height/contrast/triplanar settings. These were already listed in section 6 and are
where the next phase should go.

### P21 — THERE IS a real seam. Cause: the per-tile coarse paint grid has no cross-tile sample continuity

P20 above concluded "no seam" from a 64-station median. **That conclusion was wrong for this defect**, and
the user identified it first from the picture: *"it is a very hard cut ... only in certain spots."* A median
over 64 stations cannot see a cut that affects 17 of them. Reporting a median and calling the boundary clean
was the mistake; the per-station transect below is the measurement that counts.

**The defect.** `WorldSurfacePainter.CellResolutionPaint.cs` computes each tile's coarse paint grid from that
tile's OWN origin:

```csharp
var worldX = origin.x + (x + 0.5f) * invCoarseW * size.x;   // origin = THIS terrain's transform.position
```

With `coarseW = 256` over 1000 m the cell is 3.906 m, so the two samples that straddle a shared edge are:

| tile | last / first sample | world X |
|---|---|---|
| `Terrain_0_6` (west) | `x = 255` | 0 + 255.5 x 3.906 = **998.05** |
| `Terrain_1_6` (east) | `x = 0` | 1000 + 0.5 x 3.906 = **1001.95** |

**A full coarse cell apart, and neither tile has a sample ON the shared edge.** The bilinear upscale then
holds each tile's edge texels flat at its own nearest coarse value, so a transition that should be spread
over ~3.9 m is rendered as a **step at x = 1000**. Measured, `z = 116`, texel-by-texel (tile A cols 504-511,
tile B cols 0-7, layer 6 = the sand/ground layer):

```
A[504..511] 0.36 0.35 0.35 0.34 0.33 0.33 0.33 0.33   <- flat
B[0..7]     0.10 0.10 0.09 0.07 0.05 0.04 0.02 0.01   <- flat on the other side
```

and the same row in layer 0 (GrassGreen): `A = 0.03 ... 0.01`, `B = 0.68 0.70 0.73 0.77 0.83 0.88 0.93 0.96`.
A **0.67 step in one 1.95 m texel**, against **within-tile** smoothness of 0.004-0.020. That is the hard cut.

**Why it is only in some spots** (the observation that broke the earlier conclusion): the step appears only
where the two straddling coarse samples genuinely differ. On the same boundary, `z = 100 / 200 / 300` read
`1.00` on both sides and show **no seam at all**; the `Terrain_1_6` edge holds grass > 0.4 for rows
**76-483** (408 of 512, one contiguous run) and is absent elsewhere. So it is a real, broad, *intermittent*
seam — present exactly where the paint is transitioning, invisible where it is not.

**Ruled out along the way** (each measured, not assumed):

| hypothesis | result |
|---|---|
| Blur window clamped at tile edges | real but **immaterial** — `radius 2` on the 256 coarse grid is ~7.8 m, and the P6 calibration already showed alphamap soften barely moves the render |
| Biome classification is soft coverage / needs sharpening | **no** — the field is **99.3% one-hot** (17217 of 17341 sampled cells have `max >= 0.999`); only 124 cells are fractional |
| Border feathering is missing from the soft path | **inert** — `BiomeBorderDistance` is populated on just **7.5%** of cells, and at the reported camera EVERY cell reads `borderDist=255 INTERIOR, borderNeighbor=-1` even where the neighbour is another biome. A full bake with the feeder added came back **byte-identical**; reverted |
| Normals at the join | **no seam** — controlled transect (P20) |
| Height/geometry | **no** — stitch residual 0.00 m |

**The fix** is to give the coarse grid **cross-tile sample continuity**, i.e. paint one coarse cell of HALO
into each neighbouring tile so the upscale has a sample either side of the join and can interpolate across
it instead of clamping. That is Phase 2 of the original plan ("halo the soften"), and the halo belongs on
the COARSE PAINT GRID, not on the blur. A cheaper alternative worth trying first, because it needs no
structural change: choose a `coarseW` that divides the alphamap resolution so the two tiles' edge samples
COINCIDE on the shared edge (with `coarseW | 512` the last western and first eastern cell centres both land
on the boundary), which removes the half-cell gap at the cost of some paint resolution.

#### P21a — the halo was BUILT, BAKED, MEASURED, and REVERTED. The grid gap is not the whole cause.

Both candidate fixes above were implemented and run. Recorded because the negative result is the useful part.

**The "coarseW divides 512" idea is VOID — it was wrong arithmetic.** With `coarseW = D` over 1000 m the cell
is `1000/D`, so tile A's last sample is `(D-0.5)·1000/D` and tile B's first is `1000 + 0.5·1000/D`: a gap of
**exactly one cell for every D**. Coincidence would need `D·cell = (D+1)·cell`. At `D = 128` the gap doubles
to 7.8 m. There is no choice of `coarseW` that closes it.

**The halo was then built properly** — `CoarsePaintHalo = 1`, a `(coarseW+2) x (coarseH+2)` buffer painted
from the same continuous world formula (`worldX = origin.x + (xLocal + 0.5f) * cellX`), with `srcOffset`
threaded through `UpscaleBilinearPreserveWeights`, `CollectActiveNaturalLayers` and `LayerHasWeight` so both
the bilinear corners and the active-layer scan read the offset grid. It compiled, baked clean, and cost
**26091 ms against 25618 ms = +1.8%** — no speed problem at all.

**It made the blend WORSE, so it was reverted:**

| metric | reverted baseline | with halo |
|---|---|---|
| rows with a grass cut > 0.30 | **17** | **24** |
| worst cut | **0.322** (z=116) | **0.533** (z=120) |
| mean touching-texel step | 0.0917 | 0.0841 |
| stations over the 0.25 bar | 17/128 | 22/128 |

**Why it failed is the real finding.** The halo made the two tiles interpolate the SAME world position at
their shared edge — and at `z=116` they still read `A[511] = 0.01` against `B[0] = 0.47`. **A 0.46
disagreement between two tiles evaluating the same coordinates.** So the discontinuity is NOT the coarse
grid offset, and it is not the biome field (which is world-space and 99.3% one-hot). Something else in the
paint is tile-dependent.

**The mechanism, found by following the write path:** `BuildBeachDecision` (`WorldSurfacePainter.Accumulate.cs`)
computes a **binary switch**, not a weight:

```csharp
var forceBeachSand = onEdgeBeachBand && beachElevOk && args.Slope < 28f &&
                     (coastalT > 0.04f ||
                      snapshot.WaterDist < _oceanBeachMaxWaterDistanceMeters ||
                      warpedDist <= EffectiveBeachOuterMeters * 0.9f);
```

`ForceBeachSand` selects between the **coastal sand path** and the **blended biome path**, and
`TryReinforceMainGrass` only runs when the base is sparse. A threshold crossing in `warpedDist` (or
`WaterDist` / `coastalT`) therefore flips WHICH PAINTER writes the texel, between two regimes that have no
continuity with each other — sand+wet-sand on one side, grass on the other. That is a hard handover by
construction, and it matches the measurement exactly.

**Next step** is therefore not a seam halo but **making the beach switch soft**: ramp between the coastal-sand
and blended-biome paths over a band (the same `0.5 + 0.5·d/(band+1)` shape the border feather already uses)
instead of selecting one at a threshold. That is a paint-side change in `Accumulate.cs`, and the `warpedDist`
field it thresholds must be checked for continuity across tiles first.

**World state: RESTORED and verified.** After revert + re-bake, `hardRows=17, worst=0.322 at z=116` — exactly
the pre-experiment values. `PaintNaturalSurfaces` back to 25447 ms.

#### P21b — softening the beach switch was built, baked, measured INERT, and reverted

The P21a conclusion pointed at `BuildBeachDecision`'s binary `ForceBeachSand` switch. Two things were found
on the way in:

- `CoastalT` is **already** a smoothstep (`CoastalBlendFactor`: `InverseLerp` then `t*t*(3-2t)`), so the
  smoothness is not the missing piece.
- The sharpest step in the whole coastal path is in `TryApplyEdgeCoastalOverlay`:
  `if (overlayT <= 0.02f && decision.ForceBeachSand) overlayT = 0.45f;` — an unconditional **jump from ~0 to
  0.45 in one texel**, driven by no field at all, plus two hard floors (`Max(CoastalT, 0.55)`).

That was replaced with one continuous expression — the 0.55 floor reached by a `SmoothStep` ramp on
`CoastalT` instead of by a flag, and the 0.45 jump removed entirely. It compiled, baked clean, cost
**25961 ms vs 25618 ms (+2.0%)**, and changed **nothing**:

| metric | baseline | soft beach switch |
|---|---|---|
| rows with a grass cut > 0.30 | **17** | **17** |
| worst cut | **0.322** (z=116) | **0.322** (z=116) |
| the z=116 / z=130 transects | — | **byte-identical** |

Reverted. **`overlayT` does not control this value**, so the coastal sand overlay is not what writes the
grass side of the seam.

**Two more suspects eliminated by arithmetic while checking:**

- The grass side reads `L0 = 0.68 ... 0.96`, but `TryReinforceMainGrass` applies `ApplyMainGrassMix` at
  `Scale = 0.35f` — a single call cannot reach 0.68, let alone 0.96. So grass is not coming from the main-grass
  mix either.
- The sand side reads `L5=0.07 L6=0.37 L9=0.09 L31=0.44` (`CliffBright/Sand/CliffPink/WetSand`), which is the
  **coastal blend** layer set, not the biome stack.

> **Process note, and the reason the next step changes.** Three consecutive attempts (blur halo, biome border
> feather, beach switch) were each a guess at which code path writes the seam texel, and all three changed
> nothing or made it worse. Each cost a full bake. The measurements constrain the answer but cannot name it:
> we know the two tiles disagree by **0.46 at the same world position** (from P21a's halo run, which is the
> strongest single fact in this section), and we know the layer sets on each side. What is missing is **which
> write path owns each layer at those texels**. This project already has the right instrument for exactly this
> question — the `PaintWritePath` attribution census from P13, which enumerates BiomeStack / CoastalSand /
> InlandWater / ElevationOverlay / EdgeCoastal / CoastalBlend / QuayStamp per layer. It should be pointed at
> the `Terrain_0_6` / `Terrain_1_6` boundary at z=116 and z=130 and the per-layer owner read off, BEFORE any
> further change to the painter. Guessing has now cost three bakes for no result.

### P21c — RETRACTION: the seam-decisions file and the seam-attribution file were from DIFFERENT RUNS

**Read this before trusting anything P20/P21 measured with the capture.** The two artifacts that the P21
conclusions were read from do not describe the same bake:

| file | written | written by |
|---|---|---|
| `artifacts/jobs/last-job.txt` (the bake) | `09:31:15Z` | `ResetGeneratedWorld..PaintNaturalSurfaces` |
| `artifacts/seam-decisions.txt` | `19:31:50` local — **~24 s after that bake** | a subsequent *probe* run |
| `artifacts/seam-attribution2.txt` | `19:32:14` local | a further run |

`seam-attribution.txt` and `seam-attribution2.txt` are additionally **byte-identical in size** (236672), which
is consistent with the second being a stale copy rather than a fresh capture. Nothing in this repo resets or
stamps those files, and `ResetSeamCapture` did not exist — so a capture could also accumulate across bakes
without any indication that it had.

**Three concrete errors this produced, all now fixed at the source:**

1. **The "contradiction" was an artifact.** `CoastalBlend` writing a row whose recorded `coastalT` was `0.000`
   is impossible as stated: `ApplyCoastalBlend` itself returns on `CoastalT <= 0.02f`
   (`WorldSurfacePainter.BeachBlend.cs:115`), and there are exactly **two** callers, both guarded. The two rows
   simply came from different runs. There is no mystery to explain.
2. **The capture's "edge" is the wrong axis.** `AttributionEdgeBand` is keyed on `edgeDepth = height-1-cell`,
   i.e. distance from the **min-Z** row of each tile. The seam under investigation (`Terrain_0_6` →
   `Terrain_1_6`) runs along **X**. A row-indexed band cannot describe a column seam, so "edgeDist 997.5 vs
   2002.5 across a 3.9 m gap" was never a statement about this seam.
3. **The values were constant across 13 rows in a tile** (997.5 / 42.4 and 2002.5 / 163.5), which a real
   per-cell distance field cannot be. Reported but not questioned at the time.

> **The rule this earns.** A capture that does not stamp *when* it was taken, and is not reset by the thing it
> measures, will eventually be read across runs — and the result looks like a finding, not like an error.
> `DescribeSeamCapture` now writes `SEAM-CAPTURE v1 sampledUtc=...` in its header for exactly this reason, and
> `ResetSemanticWriteTally` calls `ResetSeamCapture()` so every paint starts clean.

**The replacement instrumentation (`WorldSurfacePainter.WriteAttribution.cs`, `AccCoastalCapture`):** it records
the **arguments that actually reached `ApplyCoastalBlend`** — which call site (`ocean` vs `overlay`), `coastalT`,
`edgeDist`, `waterDist`, `elevAbove`, world X/Z, the **landform column**, water class, `forceBeach`, `nearOcean`,
`preferWet`, and a `repeat` count — keyed on `(tile, COLUMN distance from the EAST edge, row)`, over a 4-column
band and every second row. It reads the real call rather than a decision that precedes it, which removes the
inference step entirely. The landform column is the field that would show two neighbouring tiles resolving
**different landform cells at the same world X**, which is what a hard intermittent cut between tiles would look
like numerically.

**Status of P20/P21 conclusions: UNVERIFIED.** P20 (three mechanisms struck out) and P21's "there is a real
seam" rest on measurements taken directly from the alphamap and remain the strongest facts in this section. What
is withdrawn is any conclusion drawn from the *capture files* — specifically the per-tile `edgeDist` reading and
the `WaterClass` reasoning that followed it. The seam itself is still real and still measured.

### ⚠️ The instrumentation WAS the bottleneck — now replaced


`meanAbsLumaDelta` / `hard(>=25)` measure **per-pixel luma variance over the whole frame**. That is not a
measure of "does the boundary between two regions look hard", and P7 quantified the gap: **r = +0.153**
against actual boundary narrowness, with tiles showing identical boundary narrowness and a **132×** different
`hard%`. P4's "+258%" and P5's "+189%" were therefore movements in a number that does not track the artifact.

**The replacement is `region-boundary width in metres`** (`surface-render`, and per tile in `surface-sweep`),
which is in the same unit as the alphamap ramp width from `paint-blend` and so can be compared directly.
Use that. Keep the per-pixel numbers only as a surface-busyness indicator.

### Candidate list (re-based after P9/P10/P11)

**The curve-weight root cause is fixed (P8).** What is left in the owner's camera view decomposes into
**three separate things**, only one of which is a blend problem:

| # | What is visible | Verdict |
|---|---|---|
| 1 | **Shingle/scale quilting** across the sand | **The 1 m texture tiling** (P10: it scales with `_TriplanarUVScale`). A tiling/anti-tile configuration question, not a blend question. |
| 2 | **Hard-edged dark crack patches** | **Dark low-weight biome-stack members winning per-texel** (`Shore` authors `BlackSand 0.1 / Dirt 0.1`). Confirmed by P11: softening the blend makes it **worse** (+140%). |
| 3 | Straight hard edges: sand↔green, and the sand↔water line | The sand↔green edge is the biome transition; the **perfectly straight** water line is near the map boundary strip (camera sits at z = 11040 of 12000). Not yet investigated. |

| Candidate | Why | Cost |
|---|---|---|
| **Paint less rock: reduce the coastal blend's rock coefficients** | **The one un-tried lever that is neither "reduce decisiveness" (which has failed five times) nor field rebalancing (failed twice).** Direct magnitude change on `CoastalSurfaceBlendUtility` lines 273-283. Falls outside the law above. Art direction on intended behaviour — the owner's call. | code + bake |
| **Tiling configuration for the shingle quilting** | P10: the 1 m texture repeat makes a cobble albedo read as a pattern. An art decision on intended cobble size. | propdata |
| **Investigate the straight water line** | Camera sits 960 m from the north map edge; the ocean edge barrier strip is documented. The one remaining genuine-bug candidate. | probe |
| **Re-test the same-family cap (P4) and full-res soften (P6) post-P8** | Both still untested with the curve-weight threshold gone — though the law above predicts P4 will be negative again. | profile + bake |
| ~~Curve weight~~ | **FIXED (P8)** — the reported artifact, and the lane's only large win. | — |
| ~~Control-map point sampling (P9)~~ · ~~biome blend floor (P12)~~ · ~~beach-presence feather (P17)~~ | all no-effect | — |
| ~~Elevation/cliff overlays as the rock source (P13)~~ | wrong — they deposit nothing; `CoastalSurfaceBlendUtility` is the owner | — |
| ~~Coastal blend arithmetic (P14)~~ · ~~shelter range (P16)~~ · ~~rock-layer contrast (P18)~~ · ~~shelter re-centring (P19)~~ | negative or nil, and see the law above | — |

### ⚠️ A flaky bake failure to know about

One bake in this session failed with:
`InvalidOperationException: Operations that change non-concurrent collections must have exclusive access.`
It died in `InitializeEnvironmentState` — **a stage nothing in this lane touches** — and an identical retry
succeeded. **A failed run does not rewrite the perf report**, so the timing block in `artifacts/coast-loop/last-step.txt`
was stale from the previous success and had to be ignored (checked `ok=` first). If a bake reports a
collection-corruption error, retry before investigating the change.

**Method note.** Six phases, one variable each; five of them were negative and the negatives are what
produced the current, much better-grounded understanding. Bake paint-side changes (`CoastIterationLoop.
QueueToPaintedSurfaces`, ~70 s) before measuring them; treat any ms delta under ~6% as noise.

---

### P21d — the seam, located and characterised. One fix tried, measured INERT, reverted.

**The boundary is now measured per row, not by median.** `seam-detail` gained a walk of every row of the
`Terrain_0_6` → `Terrain_1_6` boundary comparing the last texel of one tile with the first texel of the other
(`WorldProbeCatalog.SeamField.cs`). The result, reproduced identically on three consecutive bakes:

```
rows=512  rowsOverBar(0.25)=94  worstStep=0.678 at row=117  (L0 left=0.000 right=0.678)
runs: rows 74..84 (world 6145..6164m) | 109..152 (6213..6297m) | 448..486 (6877..6951m)
offending rows by layer: L0=93  L6=1
```

Four things this establishes that the median could not:

1. **The seam is real and it is 1.95 m wide** — 0.678 of a layer between two touching texels.
2. **It is segmented, not continuous.** 94 of 512 rows, in three runs. 418 rows agree exactly, which is why a
   median over 64 stations read 0.0000 and why the probe was right to call it "no seam" on average.
3. **It is one layer: L0 `GrassGreen` (93 of 94 rows).** Not a general blend problem — a grass/no-grass cut.
4. **The run the player actually sees is 448..486 (world 6877..6951 m).** The camera is at z≈6993. The whole
   "z=116 / z=130" line of investigation in P21b was measuring rows 116–130, i.e. **world z 6227–6254 — a
   different patch of ground, 750 m from the camera.** Any fix validated there could not have shown up on
   screen. This is the most useful fact in the section.

**Two hypotheses killed by measurement, not argument:**

- **`ForceBeachSand` as the gate.** Predicted `forceBeach` would differ across the boundary. The per-row ledger
  returned **0 on both sides for all 220 differing rows**. `ForceBeachSand` is not involved.
- **"The two tiles disagree about the same ground."** They mostly do not. The ledger shows the sampled texels
  are at `worldX=998.05` and `worldX=1998.05` — each tile's own east edge, **1000 m apart**. Comparing them row
  by row is meaningless. Only the ~1.95 m boundary straddle is comparable, and that is what the row walk
  measures. (This is the same class of error as P21c and is why the ledger now prints the world position.)

**The fix that was tried: a continuous grass weight.** `FillSparseNaturalBase` gated the whole grass base on
`args.ElevationLayers.GroundHasGrass`, a **bool read from whichever biome record is dominant** — so where the
dominant record flips between two records that disagree on that flag, the paint switches in one texel. That is
a binary gate producing a binary cut, and it matched the observation exactly. It was replaced with a weight:
the share of the texel's blended biome weights whose records carry grass, scaling the grass mix and the
specialty surfaces against each other, so neighbours that disagree a little differ a little.

**Measured INERT, and slower:**

| metric | baseline | continuous grass weight |
|---|---|---|
| rows over bar | **94** | **94** |
| worst step | **0.678** | **0.678** |
| offending rows by layer | **L0=93, L6=1** | **L0=93, L6=1** |
| the three runs | 74..84 / 109..152 / 448..486 | **identical** |
| `PaintNaturalSurfaces` | 25447–26091 ms (4 runs) | **27257 ms** |

Reverted, and the revert verified: the next bake measured **25380 ms** and `ok=true`.

> **Timing caveat, recorded so the numbers are not over-read.** Later builds with no paint-behaviour change at
> all measured 27048, 73350 and 75299 ms total. So `PaintNaturalSurfaces` varies by roughly ±8% run to run
> here, and the 27257 ms reading above sits *inside* that spread rather than clearly outside it. The
> revert decision stands on the stronger ground that the change was **byte-identical in every paint metric** —
> an inert change is worth reverting whether or not it also cost time. Do not treat the +1877 ms as a measured
> regression; it was not cleanly separated from noise. **The reason it could not work is structural, and it is the same wall P11 hit:** the biome field is
**~99% one-hot**. A blend cannot be continuous *through* a boundary where only one biome ever has weight, and
here the two sides are not two partial weights that meet — they are `1` and `0` of different records. Weighting
them by grass share gives 1 and 0 again.

> **So the next attempt must not be another painter-side softening.** Four of those have now been tried
> (biome border feather, beach switch, blurred halo, grass weight) and all four were inert or worse, for the
> same reason each time. The seam is `GrassGreen 0.678 → 0.000` in one texel; it can only be removed by making
> the thing that DECIDES grass continuous — the biome field or the classifier that writes it — not by
> re-weighting paint that has already been decided.

**Instrumentation kept from this pass** (all reverted-safe, none of it changes paint):

- `WorldProbeCatalog.SeamField.cs` — the per-row boundary walk, the run report, the per-layer blame, and the
  boundary-texel dump with the classification field.
- `CaptureDecisionRow` / `DescribeDecisionRows` — the per-row beach-decision ledger, including world position
  and landform column, printed by `seam-detail`. **Found the world-position error above.**
- `CaptureSeamCall` — the arguments actually passed to `ApplyCoastalBlend`, with the call site named. It
  returned **EMPTY**, which is itself the finding that the blend is not what paints this boundary.

### P21e — it is a TWO-SIDED sand/grass swap, not "missing grass"

**The correction that matters, and it is the owner's.** P21d called this "grass is missing on one side". The
full 32-layer dump at the offending rows shows that is the wrong framing. Reading `L0`=GrassGreen,
`L6`=Sand, `L31`=WetSand, `L25`=SwampMud, `L5`=CliffBright:

```
--- row 462 (in the camera's run), texels inward from the boundary ---
  +0   L(Terrain_0_6): L5=0.110 L6=0.306 L7=0.047 L9=0.102 L28=0.067 L31=0.369   <- L0 ABSENT: sand stack
  +0   R(Terrain_1_6): L0=0.678 L5=0.031 L6=0.098 L7=0.016 L9=0.027 L28=0.027 L31=0.125   <- grass
  +4   L: L5=0.114 L6=0.310 ... (L0 absent)          R: L0=0.824 ...                <- step GROWS
  +16  L: L0=0.588 L6=0.133 ...                      R: L0=0.984                   <- swap
  +64  L: L0=1.000                                   R: L6=0.294 L29=0.267 L25=0.157 L31=0.161
```

**Both tiles contain BOTH patterns, and they swap roles within ~125 m.** At the boundary A carries the sand
stack while B carries grass; 64 texels in, A is *pure grass* and B is the *sand stack*. So:

- the user's reading is right: **one side is arguably sand, and it is not "grass missing"** — the boundary is
  `sand-stack ↔ grass`, and which tile is which flips with depth along the same row;
- this is the same thing as the "eleven-layer mush with no dominance" seen under the camera — a stack with
  `L6/L31/L25` and `L0` all present and none dominant;
- it also explains why every paint-side softening was inert. Softening a blend cannot help when the two sides
  are *different authored stacks*, not two weights of the same stack.

**Field phase, established from source (not guessed):** `plan.CellSizeMeters` is
`HydrologyProfile.cellSizeMeters`, a serialized **16 m** (`CreateGlobalWorldPlanStage.cs:29`), and the plan is
built with `origin = (bounds.xMin, bounds.yMin)` (`:37`). The landform and biome fields are constructed from it
(`LandformGenerator.cs:45`, `BiomeClassifier.cs:23`). With `bounds.xMin = -200`, the seam at X=1000 satisfies
`(1000 - (-200)) / 16 = 75.000` — **exactly a field cell edge**. So the last A texel samples field cell 74 and
the first B texel samples cell 75.

**But that alone is NOT the bug, and must not be reported as one.** A 16 m cell edge occurs everywhere in the
world; a seam landing on one is unremarkable. What remains unproven is whether cells 74 and 75 genuinely hold
different biome classifications. That is the next measurement, and it is cheap: record, per boundary texel, the
field cell index and that cell's dominant biome, then count how many of the 94 offending rows sit on a
field-boundary disagreement (cell 74 vs cell 75 differ) versus how many agree. If they agree, the field is
exonerated and the fault is in the painter's sampling; if they disagree, the field is the owner.

**Note on what the probe could NOT read:** `service.Artifacts.Biomes` and `.Landforms` are **both null** at
probe time while `Hydrology` survives, so no probe can currently sample the classified field directly. That is
why the phase above was derived from source. Any future field measurement either records from inside the bake
(as the decision ledger does) or first makes the field survive into `Artifacts`.

### P21f — the classification field is EXONERATED: the painter owns the seam

Corrected field-phase measurement (`FIELD-PHASE v2`, comparing the pair that actually touches — tile A's
**east** texel against tile B's **west** texel):

```
rows compared=220   sampledSameFieldCell=0   dominantBiomeDIFFERS=8   meanCellGap=1.00
```

- `meanCellGap=1.00` is correct and expected: the boundary texels are ~1.95 m apart on a 16 m field, so they
  always land in **adjacent** cells. (The seam at X=1000 sits exactly on a cell edge, as P21e derived.)
- **Only 8 of 220 rows have adjacent cells that disagree about the dominant biome — against 94 rows that
  exceed the paint step bar.** So the classification field cannot account for the seam. It is the painter.

> **The first version of this measurement was wrong and would have been believed.** It compared two tiles'
> east edges, which for west-east neighbours are 1000 m apart, and returned `dominantBiomeDIFFERS=220/220` —
> a clean-looking 100% that meant "the field owns it" and was pure artifact. The tell was `sameCell=0` on
> every row. A capture that can only report a dramatic answer is not evidence; v1 had no arm that could have
> said "these are not neighbours". **Always check that the negative is reachable before trusting the
> positive.**

**The mechanism that is left, and it is testable in isolation.** The boundary texels land in adjacent field
cells, so each samples a bilinear neighbourhood offset by ~12% of a cell (1.95 m of 16 m). That tiny shift
matters because `BiomeBlend` is a **two-regime switch with no middle**: `max >= biomeDominantThreshold (0.88)`
paints the one-hot dominant stack, otherwise it falls to the soft loop over every biome `>= 0.08`. A ~12%
movement of the sample position across that 0.88 threshold flips the texel between "one stack at full weight"
and "a blend of several", which is exactly the `sand-stack ↔ grass` swap P21e measured. The field is 99.3%
one-hot, so the interpolated `max` sits near 1.0 almost everywhere and crosses 0.88 only in a narrow band —
which is why the defect is 94 of 512 rows and not all of them.

That is a genuine discontinuity in the painter, independent of the tile boundary, and it is the next thing to
attack: make the dominant/soft choice continuous instead of a threshold flip. Note this is NOT the same as the
four failed softenings — those softened *weights inside* a regime; this is the *switch between regimes*.

**Corrected statistics for the boundary walk:** 94 of **512** rows exceed the bar (P21c/P21d quoted 94 over
512; the field-phase rows 60..500 covers 220 compared rows, of which 74 are over-bar — the two counts are over
different row ranges and must not be compared directly).

### P21g — the regime census kills P21f's mechanism. Two more fixes tried, both inert, both reverted.

The branch between the two blend regimes was instrumented
(`RecordBiomeRegime`/`DescribeBiomeRegimeCounts`, printed by `seam-detail`). Over a full bake:

```
biome-regime dominantPathTexels=6,867,723   softBlendTexels=108,128
```

**The soft blend runs on 1.5% of texels.** P21f argued the seam came from a texel flipping between the
dominant path and the soft loop as the sampled max crossed 0.88. That cannot be right: a branch taken on 1.5%
of texels does not produce a defect present in 94 of 512 rows along the boundary. P21f's mechanism is
withdrawn. It was a plausible story fitted to two numbers, and the census is what falsified it.

**Two fixes were built, measured, and reverted:**

| change | rowsOverBar | worstStep | L0 | verdict |
|---|---|---|---|---|
| baseline | **94** | 0.678 | 93 | — |
| threshold test on the bilinear sample instead of the raw per-cell value | **94** | 0.678 | 93 | inert |
| + apply the dominant record at the sampled weight instead of `1f` | **96** | 0.678 | 93 | **worse** |

Both reverted; the revert was verified back to `94 / 0.678 / L0=93 / L6=1` with the same three runs and
`PaintNaturalSurfaces=26525 ms`. The bilinear-sample change is *kept* as a correctness improvement — choosing a
regime from a discrete lookup while the blend uses a continuous one is incoherent, and it measured harmless —
but it is explicitly **not** a fix and is recorded as such in the code.

**What the census establishes, and it is the real conclusion.** 98.5% of texels take the dominant path, which
paints **one authored record at full weight**. So the map's ground is, essentially everywhere, a
*per-cell selection of a single authored stack*. A boundary where the selected record changes is therefore a
hard cut by construction, and it is not soften-able from the paint side at all: there is no second weight to
blend with, because the path never produces one.

> **This is the fourth consecutive painter-side attempt to fail (border feather, beach switch, blurred halo,
> grass weight) plus two more in this pass (threshold data source, dominant weight). Six for six.** The pattern
> is not bad luck; it is that the paint pipeline's dominant path is *designed* to select one record per cell,
> and the seam is exactly where that selection changes. **The fix has to make the SELECTION continuous — in the
> biome field or the classifier that fills it — and no change confined to `WorldSurfacePainter` can do that.**
> Stop trying.

**Concretely, the next step is a field change, and it should be stated as such:** the biome field is ~99% one-hot
(P20), and the bilinear sampler then produces a 16 m gradient that the paint cannot represent because the
dominant path replaces it with a stepped selection. Making the classifier emit *blended* weights in a band
either side of a biome boundary — rather than one-hot cells — is what would give the dominant path something
continuous to select from. That is a `BiomeClassifier` change with a map-wide effect, so it needs its own
before/after on more than this one seam.

### P21h — the camera suite, a calibrated frame, and two bugs in my own instrumentation

**The camera suite is a Z-sweep of one tile boundary.** All five loose cameras look at **X≈1000** from
Z = 6998, 7232, 7993, 9949, 11023. That is the `Terrain_*_6`/`Terrain_*_7` east seam at five distances, and the
screenshots from them show hard, axis-aligned rectangular patches along it. So the reported artifact and the
seam measured here are the same feature. **This is no longer an assumption.**

**A calibrated frame now exists** (`seam-frame` probe, `WorldProbeCatalog.SeamFrame.cs`): orthographic,
top-down, 400 m over 1000 px = **0.4001 m/px**, world bounds printed (X 800–1200, Z 6716–7116), so a distance
measured in pixels on the png converts to metres. Register it before any further visual claim — no previous
picture in this lane had a known scale, which is why "is that grid 1000 m or 16 m" was unanswerable.

**Two bugs in my OWN instrumentation, both of which produced believable wrong answers:**

1. **`DescribeDecisionRows` keyed by `(tile, row)` with no edge bit.** Both writers — the west edge
   (worldX≈998) and the east edge (worldX≈1998) — overwrote the same slot, so the "comparison" printed A's
   east edge against B's east edge, **1000 m apart**. It duly reported `worldX=998.05 vs 1998.05` and I read it
   as a finding. This is character-for-character the same error as P21c and the first field-phase version. Both
   captures now key on an edge bit and compare **A's east edge against B's west edge**.
2. **`LandformColumn` returns `args.Cell % landforms.Width`**, and reports **66 and 67** for two texels 1.95 m
   apart spanning worldX 998→1013. At a 16 m field cell those should be ~75 and ~75. So this column is NOT a
   field cell index and any inference drawn from it is unsound. It was printed in three captures and read at
   least twice.

> **The lesson, now three occurrences deep.** Every wrong turn in this lane has been a comparison between two
> things that were not the pair being asked about — different runs, different axes, different edges. A capture
> must print enough context to prove its two samples are adjacent, and "the numbers differ, therefore X"
> is only valid after that. `meanCellGap` and the edge bit exist for exactly this reason.

**What the corrected ledger shows at the boundary (rows 74–133 and 448–488, i.e. the defect runs):**

```
A (east edge, worldX 998.05): lfCol=66  wd=0  ed=998   grass=0  dom=562703213
B (west edge, worldX 1013.67): lfCol=67  wd=0  ed=1013  grass=0  dom=562703213
```

**Identical dominant biome hash, identical water distance, identical grass flag** — and the paint still differs
by 0.435 in L0. Combined with P21g's census (98.5% dominant path) this narrows it to: *the same record, resolved
from the same dominant, is being painted differently on the two sides*. The remaining candidate inputs that
differ are `lfCol` (66 vs 67 — but per bug 2 above that number is not trustworthy) and `ed` (998 vs 1013 —
**15 m apart for texels 1.95 m apart in world space, which is itself anomalous and needs explaining**).

**Also established:** the coarse-grid world mapping is CORRECT. `WEST col 255 → worldX=998.0469` and
`EAST col 0 → worldX=1001.9530` straddle X=1000 by ±1.9531 m as they must, and both land in field cell 74 at
bilinear lerp **0.3779** and **0.6221** — symmetric about 0.5. So the two texels sample the same field cell
through a symmetric window and differ by only ~0.06 in sampled weight, while the paint differs by 0.435. **The
field is not the cause and the coarse-grid phase is not the cause.** Both of those were plausible and are now
excluded by measurement.

**Next, and it is specific:** explain `ed` 998 vs 1013. `EdgeDistMeters` comes from
`TryGetSideAwareOceanEdgeDistance(center.x, center.y, bounds, layout, …)` on the **session grid**, which is
world-space and cell-indexed, so two adjacent texels cannot legitimately differ by 15 m in it. Either the
session grid is not being used (the `FillLiveCoastSnapshotFields` fallback is live), or the grid is indexed
inconsistently between tiles. Either would make every coastal decision tile-dependent — which is exactly the
symptom. **Capture the snapshot's own `EdgeDistMeters` per boundary texel and compare, before any further paint
change.**

### P21i — the coastal session grid is EXONERATED, and my "anomalous" number was arithmetic

Captured the snapshot's own coast fields at the source, for every landform cell, plus which branch produced them
(`CaptureSnapshotCoast`, cell-keyed, dumped by `seam-detail`).

**Both of P21h's remaining hypotheses are dead:**

| question | answer | how |
|---|---|---|
| Is the session grid actually used, or is the live fallback live? | **session grid, always** | `FromSession=1` on **640,000 / 640,000** cells |
| Is the grid tile-dependent? | **no, it is smooth** | see below |

Snapshot fields across the seam cells at the camera's latitude:

```
cell(72,430) edgeDist=1087.50 waterDist=15.00 shoreW=1.0000 nearOcean=0
cell(73,430) edgeDist=1102.50 waterDist=21.21 shoreW=0.0222 nearOcean=0
cell(74,430) edgeDist=1117.50 waterDist=36.21 shoreW=0.0000 nearOcean=0
cell(75,430) edgeDist=1132.50 waterDist=51.21 shoreW=0.0000 nearOcean=0
cell(76,430) edgeDist=1147.50 waterDist=66.21 shoreW=0.0000 nearOcean=0
```

`edgeDist` advances by an **exactly constant 15.00 m per 16 m cell** with no step anywhere, and `waterDist`
advances smoothly too. The grid cannot be the source of a 0.435 paint discontinuity.

**And the "15 m anomaly" I flagged as needing explanation was my own arithmetic error.** `EdgeDistMeters`
tracks X at roughly 1 m per metre (15 m per 16 m cell), so two columns 15.6 m apart in X *must* differ by
~15.6 m: 998 + 15.6 = 1013.6, which is exactly what was printed. **Nothing was wrong with it.** I invented an
anomaly by comparing two quantities without checking the 15.6 m of X that separated them - the fourth time in
this lane that a difference-of-two-unequal-things has been read as a finding.

> This is now the dominant failure mode of the whole investigation, and it is worth stating plainly: the
> measurements have been sound, but the *comparisons* have repeatedly been between samples that were not the
> pair in question - different runs (P21c), different axes (P21c), different edges (P21h), different columns
> (P21i). Every capture added since prints an edge bit or a cell gap to make adjacency checkable, and that is
> the reason the last two rounds produced exclusions instead of false leads.

**What is now excluded, each by direct measurement rather than argument:**

| candidate | status |
|---|---|
| Height stitching | excluded (residual 0.00 m, P20) |
| Normals | excluded (controlled transect, P20) |
| Classification field / dominant biome | **excluded** - same `dom` hash both sides (P21h) |
| Coarse-grid world phase | **excluded** - `998.0469` vs `1001.9530`, ±1.9531 m as required (P21h) |
| Biome-blend regime threshold | **excluded** - soft blend is 1.5% of texels (P21g) |
| Coastal session grid + its source branch | **excluded** - smooth, uniform, session-sourced (P21i) |
| Record-authoring `GroundHasGrass` boolean | excluded - making it continuous changed nothing (P21d) |
| `ForceBeachSand` | excluded - 0 on both sides in all 220 differing rows (P21d) |

**What is left, stated as narrowly as the evidence allows.** Two texels **3.9 m apart**, sampling the same
landform cell, the same dominant biome, the same field weights to within ~0.06, and the same smooth coast grid,
are painted `L0=0.259 L6=0.251 L31=0.263` and `L0=0.694 L6=0.102 L31=0.114` respectively. Everything the
decision reads is identical; only the output differs. That points at **state that is not per-texel** - a
per-tile or per-worker cache or scratch buffer that leaks across the boundary - rather than at any field.

The strongest remaining lead is therefore the **coarse paint buffer and its soften/upscale stage**
(`RentCoarseAlphamapBuffer`, `SoftenCoarseMapBeforeUpscale`, `UpscaleBilinearPreserveWeights`): those are
per-tile scratch grids, they are allocated and soft-blurred **independently per tile**, and a blur whose kernel
clamps at the tile edge rather than reading the neighbouring tile's coarse row would produce exactly this -
smooth within each tile, discontinuous at the join, and one-sided in composition. P6 dismissed the tile-edge
blur as "~7.8 m, immaterial" but that was a **width** argument, not a **value** argument, and the 0.435 jump is
a value defect, not a width defect. **That reasoning needs re-opening, and it is the next thing to test:
compare the coarse buffer's boundary column before and after the soften, on both sides.**

### P21j — the coarse buffer: same layers, same total, DIFFERENT distribution

Captured the coarse paint buffer's boundary columns (last column of A, first column of B) at the point the
paint loop finishes and **before** the soften and the upscale (`CaptureCoarseBoundary`, called from
`PaintCellResolutionCore` between `PaintCoarseMap` and `SoftenCoarseMapBeforeUpscale`).

Two results, and the second is the finding:

```
coarse rows compared = 98
layer PRESENCE          : identical on 98/98 rows
max |sumA - sumB|       = 0.0000          <- total weight identical
max per-layer |A - B|   = 0.2969 at L31   <- individual weights differ badly
```

So the two sides hold **the same set of surfaces, at the same total weight, distributed differently between
layers** — up to 0.297 of a layer. Neither a missing surface, nor a renormalisation seam, nor a
different-stack swap. The paint is *blending the same stack differently* across a 3.9 m gap.

**This also excludes the soften and the upscale as creators of the defect**, which is worth stating because
both were live suspects:

- `UpscaleBilinearPreserveWeights` → `SampleSrcAxis` at the last destination texel gives `srcF = srcSize − 0.5`,
  `i0 = i1 = srcSize − 1`, `t = 0` — it reads **only that tile's own last source texel** and never a
  neighbour's, so it cannot invent a difference.
- The soften is a local blur over the same buffer.
- Therefore a difference in the final alphamap must already be present in the coarse buffer. **It is**, at 0.297
  per layer, so the two stages are downstream carriers, not causes.

**A trap worth recording.** The first version of this comparison checked layer PRESENCE only and reported
`identical=98/98, differing=0`, which read as "the coarse buffers agree — look at the soften instead". It would
have sent the next round at the wrong stage. Presence is not enough to compare two weight vectors, and the
comparison now reports sums and per-layer deltas for exactly that reason.

**Where this leaves the mechanism.** The two boundary texels sample the same landform cell (74), the same
dominant biome (`dom=562703213`), and snapshot fields that are smooth in X (`edgeDist` +15.00 m per 16 m cell,
`waterDist` smooth). The only input that legitimately differs is the **bilinear fraction**: 0.3779 vs 0.6221.
So the remaining question is precise and small: *which term in the accumulation turns a 0.244 change in bilinear
fraction into a 0.297 redistribution between layers at constant total?* Candidates are `SampleWeight`-driven
scaling inside `ApplyBiomeRecordWithElevation` (the soft loop scales by `args.Weight`) and any term that mixes
two records whose stacks overlap in the same layers — since the two sides hold the same layer SET, the records
in play are the same ones, and only their relative contribution can be moving.

**Not yet fixed.** No paint behaviour is changed by this round; every capture added is measurement only. World
verified: last bake `ok=true`, `totalMs=74171`.

### P21k — same record, different SCALE. The coastal sand system is not involved at all.

Two conclusions, one from the user's hypothesis and one from the record census.

**1. The sand guard the user suspected is real but switched OFF here.** `BeachClusterAt` has exactly the guard
described — `if (edgeDistMeters > _beachMaxInlandDistanceMeters) return 0f`, plus `ComputeBeachStrength`'s own
`onMapEdgeCoast` gate (`NearOceanCoast || EdgeDistMeters <= strip`, else `return 0f`). And the measurements say
it is closed at this seam:

- `nearOcean = 0` on every boundary cell (snapshot capture, 640,000 cells, all `FromSession=1`)
- `edgeDist ≈ 1117 m` at X≈1000, against a coastal strip of a few hundred metres
- `coastalT = 0.000` on both sides
- **`ApplyCoastalBlend` is never called anywhere in the seam band** (SEAM-CAPTURE EMPTY, three bakes running)

So the coastal sand machinery contributes **nothing** at X=1000, in either direction. Sand and grass here are
both coming from the **biome stack**, not from the coastal blend. That also means the inland guard cannot be
causing this particular artifact — it is off, correctly, because 1117 m inland is not coast. **But the same
guard is worth revisiting for the beach-looking patches nearer the water, which is a separate defect at a
separate location.** `_beachMaxInlandDistanceMeters` and `OceanCoastStripWidthMeters` are the levers.

**2. The mechanism is a per-record SCALE difference, not a record difference.** The record census
(`CaptureRecordApply`, hooked into `ApplyBiomeRecordWithElevation`) shows both sides applying **the same
record id**, at different scale:

```
row 61   A: -1826566912@1.000 -1826566912@1.000 -1826566912@1.000 -1826566912@1.000
         B: -1826566912@1.000 -1826566912@0.664 -1826566912@0.336 -1826566912@0.521 -1826566912@0.479 ...
row 493  A: 17741710@1.000 x4        B: 17741710@1.000 x4
row 499  A: 17741710@1.000 x4        B: 17741710@1.000 x3 17741710@0.612 17741710@0.388 ...
```

The scale is `ComputeBiomeSurfaceScale(effectiveId, ElevAbove, Slope, InteriorMask) * args.Weight`, and on the
dominant path `args.Weight == 1f`. The record id is identical. So the term that differs is one of
**`ElevAbove`, `Slope`, or `InteriorMask`** — and `InteriorMask` is `1.000` on both sides per the snapshot
capture. **That leaves `ElevAbove` and `Slope`, both of which come from the landform height field.**

**This is the first time the evidence has pointed at the height/slope sample rather than at paint logic**, and
it is consistent with `ComputeBiomeSurfaceScale` being a smooth function of elevation: a small difference in
sampled height at the boundary becomes a different scale, which renormalisation then spreads across the whole
stack as the 0.297-per-layer redistribution P21j measured at constant total.

**Two instrumentation defects found and fixed on the way, both mine:**

- `CaptureRecordApply` keyed on `(tile, row)` with **no column and no edge**, so the four columns of the band
  shared one slot. The printed lists are therefore a mix across columns, not one texel's — which is why they
  came back in groups of four. Fixed at the source by resolving the edge from the paint column.
- Feather branches were **tagged** (`borderDominant:`/`borderNeighbour:`/`featherHost:`/`featherCoast:`) so the
  census can name the writer instead of showing a bare id. Result: **no tag ever appeared**, which is how
  `TryApplyFeatheredBorder` and `TryResolveBeachFeather` were both eliminated in one bake rather than argued
  about. `TryResolveBeachFeather` was already suspect because it is gated on `args.NearOceanCoast`, which is 0.

**Next step, precise:** capture `ElevAbove` and `Slope` at the two boundary texels alongside the record scale.
If they differ across the join for texels 3.9 m apart, the landform height field is grid-quantised at the seam
and the scale difference is a symptom of that; if they are identical, then `ComputeBiomeSurfaceScale` has an
internal branch and the input to compare is whichever field that branch reads.

**Not fixed.** No paint behaviour changed; every addition this round is measurement. World verified:
last bake `ok=true`, `totalMs=77697`.

### P21l — documentation pass: no behaviour change, verified

Prompted by a review question ("does our code have a lot of notes explaining what each thing does?"). The
answer is yes overall — **13.9% comment lines across 421 WorldBuilder files** (9,952 comments in 71,618 lines,
7,651 of them XML doc comments), and the style is the useful kind: it records *why*, and what was already tried
and rejected, rather than restating the code. But the coverage is uneven, and the worst-covered file was the
one this investigation needed most.

**What was done, all of it non-behavioural:**

| file | before | after |
|---|---|---|
| `WorldSurfacePainter.CellResolutionPaint.cs` | 366 lines, **16 comments (4%)** | 355 lines, **77 comments (22%)** |
| `WorldSurfacePainter.CoarseSoftenUpscale.cs` | did not exist | 157 lines, **78 comments (50%)** |

- The grid/soften/upscale stage (the source of most wrong turns in this lane) now explains itself:
  that the coarse grid is per-tile with **no cross-tile read anywhere**, that `ComputeCoarsePaintDimensions`
  returns a square 256x256 because `maxResolution` is normally set (so the `tileSize / cellSize` branch is dead
  in practice and the grid does **not** follow the 16 m field cells), that `SampleSrcAxis` copies rather than
  interpolates at the last texel, and that `SoftenUpscaledMap` is dead by design with the measurements that
  put it there.
- **Split** `SoftenCoarseMapBeforeUpscale` / `UpscaleCoarseMap` / `SoftenUpscaledMap` into a new partial.
  This was necessary, not cosmetic: the added comments took the original file to **482 lines against
  AGENTS.md §2's 500-line hard limit**. Both files are now well clear (355 and 157).
- **Every bare `See P21x` cross-reference in code was replaced with a self-contained sentence.** There were
  four, and each one *failed closed*: "See P21d" explains nothing to a reader who does not open the log, so the
  message cost tokens and delivered nothing. The notes now state the finding and the number inline, and cite the
  log only as optional further reading. Verified: **zero** `See P2x` references remain.
- Fixed a genuine leak in my own `surface-render` probe: it released the RenderTexture **before clearing
  `camera.targetTexture`**, logging `Releasing render texture that is set as Camera.targetTexture!` twice per
  render — 71 times in the console cache. Now detached first; the following probe emitted **zero** new errors
  (latest log entry `23:18:23` against a current time of `23:23:16`).

**Verified unchanged.** Comment-only plus a pure code move, so the seam metrics are the control:
`rowsOverBar=94`, `worstStep=0.678` at row 117, the same three runs (74..84, 109..152, 448..486),
`L0=93 L6=1`, and `dominantPathTexels=6,867,723 / softBlendTexels=108,128` — all identical to before the pass.
World `ok=true`, `totalMs=77827`.

**Deliberately NOT done:** no commenting mandate was added to AGENTS.md. §2 already enforces <500 lines per
file and <15 cognitive complexity, and this session demonstrated why a "comment more" rule would fight that —
the reasoning that belongs in this lane simply does not fit in code. The `water-carve-regressions-and-dead-ends`
log alone is 3,339 lines. The durable split is: **decisions get a self-contained one-line reason at the code
site; measurements, dead ends and retractions go to `docs/`.** A rule worth adding later would be about that
form — that a code note must never depend on a `docs/` reference to make sense — not about volume.

### P21m — MEASURED: the differing term is the sampled HEIGHT. It is a tile-dependent grid gap, not a field defect and not a paint defect.

The measurement §0 asked for, taken at last, and it lands on the term the evidence pointed at — with one correction that changes what the fix is.

**What was actually compared.** A new capture (`WorldSurfacePainter.BoundaryLedger.cs`) records, per boundary texel, the whole decision signature under a key that names **tile + edge + column + row**: the classification cell and the bilinear window sampled, the dominant biome's own sampled weight, `ElevAbove`, `Slope`, `InteriorMask`, world position, and — attached to the same key — the biome record actually applied, at the scale and incoming weight it was applied with. Stable ids are stored as **strings**, not 32-bit hashes.

**First: the previous version of this capture could not have answered the question, and is now retracted.** `CaptureRecordApply` keyed on `(tileId, row>>1, edgeBit)` — **no column** — so a tile's four boundary columns shared one slot, and `row>>1` merged two adjacent coarse rows. The `[id@0.664] [id@0.336] [id@0.521] [id@0.479]` line was therefore a mix of four *different columns*, which is exactly why the weights came in complementary pairs summing to 1.0. P21k's inference ("the same record, applied at a different SCALE") is **not comparable evidence**, and the ledger shows why: at the rows that matter the two sides apply *the same record at the same scale* (`Wetland@1.000*1.000` on both).

**Second, and this is the result.** Over all 128 row-pairs the two boundary texels can form (settable odd rows 1…255), with the pair checked by machine rather than by eye:

```
PAIR ADJACENT: gap 3.906m            (A east col 255 @ worldX 998.0469  vs  B west col 0 @ 1001.9530)
rows compared=128   notAdjacent=0
sampledSameFieldCell=128/128   sameDominantId=128/128
sameRecordSet=126/128          sameScaleSet=125/128
terrainSampleDiffers=128/128
max|dElevAbove|=1.8634 m       max|dSlope|=0.0000 deg       max|dDominantWeight|=0.2591
```

So: **the same biome record, the same landform cell, the same bilinear window, the same slope, the same interior mask — and a height sample that differs by up to 1.86 m across a 3.9 m gap.**

**That 1.86 m is not an error, and it is not grid quantisation.** The landform field is sampled bilinearly in world space by design (`LandformFieldSampling.SampleElevAndSlopeBilinear`), so the two texels sample one smooth surface at two different points and get two different heights. The measured `t` values at the bilerp window confirm it: `t=0.036` on the west side of the cell and `t=0.297` on the east, i.e. the same corner pair with a 0.26 shift in interpolation fraction. At the seam the field's gradient is ≈ 0.477 m/m, and `0.477 × 3.906 = 1.86 m` — the number measured.

**Why that breaks the paint.** The elevation feeds `ComputeBiomeSurfaceScale` and, through it, the sampled dominant weight. A weight move of up to 0.259 is enough to carry the dominant across the **0.88** regime threshold — the switch between "paint one record at full weight" and "blend several records" — and the three rows where the ledger's verdict is not `TERRAIN` are exactly that, sitting right on the line:

```
wz=6107.42  A.domW=0.6032  B.domW=0.4402   SCALE
wz=6111.33  A.domW=0.8407  B.domW=0.6135   RECORD   (A: Wetland@1.000     B: Wetland@0.614+Wetland@0.386)
wz=6134.77  A.domW=0.5323  B.domW=0.6517   RECORD
```

The other 103 detail rows straddle 0.88 nowhere near it and read `TERRAIN` with identical records.

**And it is tile-dependent by construction.** The coarse paint grid is per tile with no cross-tile read (`WorldSurfacePainter.CellResolutionPaint.cs`): tile A's last sample sits at `x = 0 + 255.5·1000/256 = 998.0469` and tile B's first at `1000 + 0.5·1000/256 = 1001.9530`. **No tile has a sample on the shared edge**, and that gap is one full coarse cell for every possible `coarseW` (the P21a arithmetic that killed the "coarseW divides 512" idea was right). The bilinear upscale then holds each tile's edge texel at its own value and **collapses a 3.9 m ramp into one 1.95 m alphamap step**. Nothing in the field, the classifier, the coast grids, the regime threshold or the paint arithmetic is wrong: two tiles are correct to sample the ground, and they sample it 3.9 m apart because the grid gives them nowhere closer to sample.

**This is the mechanism behind every negative result in this section.** P21a's blurred halo, P21b's soft beach switch, P21d's continuous grass weight, P21g's two regime probes and P21f's sampling-window note were each an attempt to make *the paint* continuous, and no paint-side change can reconcile two different heights. It also explains P21a's strongest fact — "a 0.46 disagreement between two tiles evaluating the same coordinates" — which was a halo that extended each tile's own range rather than giving both tiles the *same* sample positions.

**Where the fix belongs, and the one thing to assert before believing it.** Either (a) the coarse grid gets **cross-tile sample continuity with shared sample positions** — a halo that both tiles evaluate at the *same world X*, not one that extends each tile's own range — or (b) the regime handover stops being a hard 0.88 threshold on a value that legitimately floats mid-range here. (a) is the smaller change and the one the evidence supports. Whichever is tried, the check is now cheap and exact: **`ElevAbove` must be identical at the boundary texels of the two tiles** before any render metric is trusted. If it is not identical, that attempt did not address this mechanism, whatever else it moved.

**Instrumentation kept** (measurement only, no paint behaviour changed):

| what | why it exists |
|---|---|
| `WorldSurfacePainter.BoundaryLedger.cs` | per-texel decision signature, keyed `(tile, edge, COLUMN, row)`, adjacency asserted by machine. `DescribeBoundaryLedger` is the reader the probe now uses. |
| record capture, corrected | attached to the same key as the texel's own sample, so a record can never be compared against a different texel; strings, not hashes; `scale` and incoming `weight` recorded separately |
| `RecordBoundaryLedgerTileIdentity` / `RecordBoundaryLedgerPaintGrid` | the tile's name, origin and grid numbers, stamped by the worker that painted it. A row index cannot be read without them, and Unity objects are off-limits on a paint worker. |
| `DescribeSnapshotBand` | the snapshot census windowed to the seam. The full 640,000-cell dump was **68 MB** of the job report and reduces to the same answer every run. |

**Two of my own defects found and fixed on the way, both of which produced believable wrong answers:**

1. **The ledger keyed its rows on the landform cell index, not the paint row.** The report came back `EMPTY - no row has BOTH an EAST sample...` while the ledger held **19,392 correct entries**, because cell 400 is paint row 1 at that tile's origin. Every other capture in this lane keys on the paint row, so the ledger was unreadable by construction. Found only by making the writer print `storedRow` beside the row it derived it from: `storedRow=400 paintRowZ=1`. **The lesson is the one this lane keeps relearning**: a capture must print enough for a reader to check its own indexing, and "the number I look up is missing" is not evidence about the world.
2. **I published two wrong conclusions about the row grid while chasing it** (that the grid was 256×128, and that `coarseW`/`coarseH` disagreed) by deriving the row from `alphaHeight / coarseH` arithmetic instead of reading it. The actual pair is `alphamap 512x512`, `coarse 256x256`, `upscaleFactor 2.000`, rows `1..511` at step 2, and it is now stamped per tile in the report.

**One flaky failure observed, matching the one already recorded:** a bake died with `InvalidOperationException: Operations that change non-concurrent collections must have exclusive access` — **twice in this session**, once in `InitializeEnvironmentState` as documented and once mid-paint. Identical retries succeeded. Check `ok=` before reading anything else.

**World state:** last bake `ok=true`, `PaintNaturalSurfaces=27,268 ms`; the previous verified bake measured 26,193 ms against a documented ±8% spread, so that difference is noise. Seam metrics after the pass: `rowsOverBar=94`, `worstStep=0.678 at row 117`, runs `74..84 / 109..152 / 448..486`, `L0=93 L6=1`, `dominantPathTexels=6,867,723 / softBlendTexels=108,128` — **all identical to the pre-change baseline**, which is what makes the new capture measurement-only.

### P21n — the SOFTEN creates the step. The paint at the boundary agrees.

Three experiments, one decisive, all on the same build family and all with the P21m ledger as the gate.

**1. The regime threshold is NOT the cause — falsified, not argued.** The seam was reported as a flip between
"one record at full weight" and "a blend of several" at the dominant threshold. That threshold is a serialized
field, `TerrainPaintProfile.biomeDominantThreshold`, and **the asset holds 0.62 — not the 0.88 this log has
quoted throughout** (`0.88f` is only the code fallback for a null profile). The decisive ledger rows have
`domW` 0.44–0.84, straddling 0.62 exactly. Driving the field to its floor of **0.50** moved the dominant-path
share from **6,867,723 to 13,735,446 texels — more than doubled** — and the seam did not move at all:

| | threshold 0.62 | threshold 0.50 |
|---|---|---|
| `rowsOverBar(0.25)` | **94** | **94** |
| `worstStep` | **0.678** at row 117 | **0.678** at row 117 |
| runs | 74..84 / 109..152 / 448..486 | identical |

Even at the floor the soft loop skips the dominant biome when it holds 0.44, because the intervening scale and
the 0.08 floor drop other members — so the two regimes stay distinct. **The regime switch is excluded.** Knob
restored to 0.62.

**2. Corner-anchoring the coarse columns makes it WORSE — built, measured, reverted.** Cell centres leave a
tile's last sample half a cell inside its own edge, so anchoring columns on the tile corners
(`origin + i * size/(coarseW-1)`) does put a sample exactly on the shared edge for both tiles. Measured:

| | cell centres | corner-anchored |
|---|---|---|
| `rowsOverBar` | **94** | **215** |
| `worstStep` | **0.678** | **1.000** |
| affected rows | 74..486 | **0..90 and 441..511** (the whole boundary) |

The reason is decisive and general: corner anchoring leaves the **edge cell double width with no sample in its
outer half**, so the edge texel is painted from a value evaluated a full cell inside the tile. Matched samples
are not worth a mis-evaluated edge. Reverted, with the negative result recorded at the constant itself.

**3. An odd coarse count changes nothing — built, measured, reverted.** The reasoning was that an odd count
makes a cell *boundary* coincide with the tile edge, so the two neighbouring cell centres are symmetric about
it. At `coarseW = 255`: every seam metric came back **identical** to 256 (`94`, `0.678`, the same three runs,
`dominantPathTexels=6,814,368`), and the boundary pair is still 3.922 m apart, still missing the edge. Parity
was never the variable. Reverted to the shipped 256.

**4. THE FINDING: the coarse buffer AGREES at the boundary and the soften creates the difference.** A second
capture was added on the other side of the blur, under the same row key as the pre-soften one (both now
round-trip through `CoarseRowKey`; getting that wrong once produced a comparison across two different row spans
that looked like a measurement). Same coarse rows 30..250, same bake:

| stage | boundary row 58 (world Z ≈ 6914 — inside the camera's run) | max per-layer |A-B| over 30..250 |
|---|---|---|
| coarse buffer, **before** soften | `A: L0=1.000   B: L0=1.000` — **identical** | 0.2969 at L31 |
| coarse buffer, **after** soften | the L0 identity is gone | **0.6768 at L0** |
| final alphamap, the touching texel pair | — | **0.678** (row 117, `left=0.000 right=0.678`) |

The renderer's 0.678 step is already present in the coarse buffer **after the blur** and is **not** present
before it. Post-soften 0.6768 against final 0.678 is a 0.2% agreement: the upscale carries it, the blur makes it.

**Why this contradicts what the code says.** `WorldSurfacePainter.CoarseSoftenUpscale.cs` states as
established fact that the blur is a *carrier, not a source*, "because at the tile edge the kernel effectively
repeats the edge value" — reasoning from `SampleSrcAxis`'s copy-at-the-last-texel behaviour, which is a comment
about the UPSCALE. The blur is a separate stage and that claim was never measured for it. It is now: the blur
runs per tile over a buffer whose boundary columns are numerically identical, and it still produces a 0.677
difference, because each tile's clamped kernel averages a different set of inside columns — two tiles whose
paint agrees pointwise can be blurred apart at their adjoining edges.

**Consequence for the fix.** The defect is a per-tile edge-clamped blur over two tiles that agree at the join,
so the fix belongs in the blur, not in the paint: make the edge-clamped kernel unbiased (reflect padding, and
renormalise the weights so the DC component survives), or blend the neighbour's column in at the seam. Neither
has been tried. Every previous attempt was aimed at the paint, and the paint is now measured to be correct here.

**Also corrected while instrumenting** — the pre-soften capture used `CoarseBoundaryRowStride = 2` while also
halving the row key, so two coarse rows collided on one key and the winner was arbitrary; the dump printed the
same row twice. Stride is now 1 and both captures share one key convention.

**State:** all three experimental knobs reverted (`QualityPaintCoarseResolution = 256`, cell-centre columns,
`biomeDominantThreshold = 0.62`). Verified against the archived baseline: `rowsOverBar=94`,
`worstStep=0.678 at row 117`, `L0=93 L6=1`,
`dominantPathTexels=6,867,723 / softBlendTexels=108,128` — **identical to P21l**.

### P21o — the blur fix improves every alphamap metric and FAILS THE RENDER. Reverted. Plus: the control moved.

P21n left the defect pinned on the per-tile edge-clamped blur. Two blur variants were built and baked; the
second looked like a 35% win on the alpha and is a **negative result** once the render is measured. The blur
ends this round **unchanged from HEAD** — `git diff` shows a comment block added, no code line.

**Variant A — reflect padding: NEGATIVE.** Reasoning: the window clamps its bounds *and* divides by the clamped
width. But read the code first — for a **linear ramp, clamped and reflected samples average identically**
(the reflected indices are symmetric about the edge), so padding was never the bias.

| | baseline | reflect padding |
|---|---|---|
| `rowsOverBar(0.25)` | 94 | **99** |
| `worstStep` | 0.678 | **0.780** |

**Variant B — divide by the full window weight `2r+1` instead of the in-bounds count.** It improved every
alphamap metric, and was reverted anyway:

| | baseline | full-window divisor |
|---|---|---|
| `rowsOverBar(0.25)` | 94 | **81** |
| `worstStep` (row 117) | 0.678 | **0.439** |
| `dominantPathTexels / softBlendTexels` | 6,867,723 / 108,128 | identical |

**…and the render says the opposite.** Measured on the calibrated `seam-frame` (400 m over 1000 px,
orthographic, seam at pixel column 500), both frames compared on an identical basis — every 2nd row, a ±10 px
band centred on the seam, and an off-seam control band 60–79 px away:

| | seam-band `mean|dLuma|` | seam-band worst 1-px jump | off-seam worst |
|---|---|---|---|
| before (clamped divisor) | **6.42** | **125** | 83 |
| after (full-window divisor) | **8.42** | **167** | 90 |

More of the image moves and the sharpest edge gets **sharper**, with off-seam features unchanged to within ~7%.
**Reverted.**

> **This is P7's r = +0.15 made concrete.** A change that improves the alphamap metric by 35% makes the rendered
> seam measurably worse. The alphamap is not the artifact, and no blur change in this lane may be accepted on
> alpha numbers again — `seam-frame` luma is the gate.

**A second finding, and it invalidates this session's control: the seam metrics are NOT stable across builds.**
Re-measured twice on the *identical* build after the revert, the baseline reads
`rowsOverBar=80, worstStep=0.675 at row=157 (L0 left=0.773 right=0.098)` — reproduced exactly on both runs —
against the archived `BASELINE-P21l` reading `94 / 0.678 at row 117 (L0 left=0.000 right=0.678)`. Git confirms
the blur is byte-identical to HEAD, so **the world's paint changed while the blur did not**. The likeliest cause
is that the capture hooks added this session change how the parallel paint loops schedule, and P21j already
recorded that the coarse buffer's smallest deltas are schedule-sensitive.

**What that means for the record:** the `94 → 81 / 0.678 → 0.439` delta was measured against a baseline captured
*before* the ledger existed. It is not like-for-like and **must not be quoted as the blur's effect** — only the
render comparison above, taken on two controlled frames, is comparable. Every `94 / 0.678` figure earlier in this
document describes the pre-P21m build.

**Where that leaves the defect.** The mechanism is unchanged by this round: the coarse boundary columns are
numerically identical before the blur (`A: L0=1.000  B: L0=1.000`) and differ by 0.6768 after it, and the
edge-clamped kernel's one-sided average of an asymmetric gradient remains the only candidate. The next lever is
a **cross-tile blur input** — give the blur the neighbour's real column at the seam instead of a clamped or
reflected copy of its own — and it must be judged on `seam-frame` luma, not on `rowsOverBar`.

## 7. Instrumentation added by this lane

## 7. Instrumentation added by this lane

### `CaptureCoarseBoundary` / `SummarizeCoarseBoundary` — the pre-soften coarse buffer

Called from `PaintCellResolutionCore` between `PaintCoarseMap` and `SoftenCoarseMapBeforeUpscale`, so it holds
exactly what the paint decisions produced. Compares A's last coarse column against B's first — the pair that
touches — and reports **layer presence, weight SUMS, and per-layer deltas**. All three are needed: presence
alone reported "98/98 identical" on columns that differ by 0.297 in L31.

### `CaptureSnapshotCoast` — which branch supplied the coast fields

Cell-keyed, records `FromSessionGrid` plus `EdgeDistMeters`/`WaterDist`/`ShoreWeight`/`InteriorMask`/
`NearOceanCoast`. Returned `FromSession=1` on **640,000/640,000** cells, which is what finally killed the
"live fallback is in use" hypothesis. A cell-keyed capture is also what proves the snapshot cache is shared
rather than per-tile: one cell, one record.

### `seam-frame` — a CALIBRATED frame, and a perpendicular profile

`WorldProbeCatalog.SeamFrame.cs`. Renders one **orthographic top-down** frame with exact known world bounds and
prints them, so pixel distances on the image convert to metres by ratio. **Use this for any question whose
answer is "how big is that feature on screen"** — earlier renders used a perspective camera whose world extent
varied with terrain height, which is why the grid pitch of the visible seams could never be measured.

It also walks a line of texels PERPENDICULAR to the boundary at six rows and prints the full layer stack at
each offset, which is what showed the 0.435 jump sits in a 2 m gap inside a smooth ~0.03/m gradient, and it
prints the coarse-grid world mapping for both tiles.




### Seam capture — the arguments at the coastal blend call (`WriteAttribution.cs`)

`AccCoastalCapture` + `CaptureSeamCall` + `DescribeSeamCapture` + `ResetSeamCapture`, called from **both**
`ApplyCoastalBlend` call sites (`TryApplyOceanCoastal`, `TryApplyEdgeCoastalOverlay`). Keyed on
`(tileId, column-distance-from-EAST-edge, row)`, band `SeamCaptureBand = 4` columns, every second row.

It is printed in full (unfiltered) by the `seam-detail` probe, headed by `SEAM-CAPTURE v1 sampledUtc=...`.
Read it in the **same session** as the bake that filled it — see P21c for why that sentence exists.

The column space is resolved on the **main thread** at job creation (`NaturalSurfaceCpuJob.ColumnCount`) as the
coarse width under cell-resolution paint, because the paint loop iterates the coarse grid (256) and not the
alphamap (512). Passing the alphamap width would put every coarse column outside the band and report a false
"the blend never called here" — an empty capture that reads as a negative result.

| File | Role |
|---|---|
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.PaintBlend.cs` | `paint-blend` probe |
| `Assets/Editor/CityPipeline/Probes/BlendTransitionScan.cs` | transition arithmetic for the above |
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.PerTex.cs` | `microsplat-pertex` probe |
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.SurfaceRender.cs` | `surface-render` probe + fixed rig |
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.cs` | probe registration (name + budget + description) |
| `Assets/Editor/CityPipeline/Probes/WorldProbeRunner.cs` | menu entries under *Tools > World > Probes* |
| `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/WorldSurfacePainter.BoundaryLedger.cs` | **the boundary-texel ledger (P21m)** — per-texel decision signature keyed on tile+edge+column+row, with the adjacency check; also the corrected record capture and the banded snapshot reader |
| `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/SurfaceLayerFamily.cs` | one owner for layer→family, shared by painter and probes |
| `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/WorldSurfacePainter.FamilyLimit.cs` | the same-family cap — **default off, measured negative (P4)** |

Assets changed:

| Asset | Change |
|---|---|
| `…/Microsplat/MicroSplat_propdata.asset` | **P8 `row19.r = 0.5` on all 32 layers — THE FIX, KEPT.** P2 tint on layers 0/1/3/26 (KEPT). P5 interpolation contrast applied then reverted. |
| `…/Profiles/TerrainPaintProfile.asset` | P4 `sameFamilyLayerCap` added, **0** |
| `…/Microsplat/MicroSplat.mat` + 144 terrain instances | P3(b) trax/noise-height floats — all reverted |

Code changed (kept): `SurfaceLayerFamily.cs` (one owner for layer→family), `WorldSurfacePainter.FamilyLimit.cs`
(default-off diagnostic carrying its own negative result), `SurfaceRenderMetrics.cs` (region-boundary metric),
and the family table build, the profile field, and the shared classifier in the probes.

**State at the end of P8:** the curve-weight fix and the P2 tint are live; `sameFamilyLayerCap = 0`;
`_softBeforeUpscaleOnly = true`; world holds the last baseline bake (`transitions=5472 hardCuts=0
maxSingleTexelStep=0.11`). The alphamap is untouched by P8 — it is a material-side fix, so no repaint is
needed for it to take effect.
