# Terrain blend log — WorldBuilder surface painting

**Purpose.** A running engineering log for the terrain surface-blend lane: what was measured, what
changed, what it did to the numbers, and what turned out to be wrong. Append a section per phase.
Never delete a negative result — three of them are already the most useful entries here.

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

## 7. Instrumentation added by this lane

| File | Role |
|---|---|
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.PaintBlend.cs` | `paint-blend` probe |
| `Assets/Editor/CityPipeline/Probes/BlendTransitionScan.cs` | transition arithmetic for the above |
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.PerTex.cs` | `microsplat-pertex` probe |
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.SurfaceRender.cs` | `surface-render` probe + fixed rig |
| `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.cs` | probe registration (name + budget + description) |
| `Assets/Editor/CityPipeline/Probes/WorldProbeRunner.cs` | menu entries under *Tools > World > Probes* |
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
