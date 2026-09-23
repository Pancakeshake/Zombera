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
| `surface-render` | `artifacts/probes/surface-render.txt` + `artifacts/surface/sparkle-<tile>.png` | What the **shader** produces: luma statistics and edge hardness from a fixed top-down render |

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
**Confirmed as root cause:** a typical texel blends **5 layers, 4 of one family**. Linear blending mixes
them (the measured 1.848% sparkle); height blending picks one winner per texel and the winner flips as the
weights wander → hard mottled regions that follow texture noise, not geography. Point-sampled control maps
then render each flip unfiltered.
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

---

## 6. Open questions / next steps

| Candidate | Why | Cost |
|---|---|---|
| **Push convergence harder** | ±4% band or equalise the top-3 present layers (L0/L1/L27). Tests whether the effect scales. Flattens intended biome variation. | 1 propdata edit |
| **Reduce simultaneous same-family weight** | The confirmed root cause is 4 same-family layers at partial weight. The propdata cannot fix that — it is a painter/classification question (which layer stacks each biome authors, and `BiomeBlendMinWeight = 0.08`). | 1 paint change |
| **`Saturation` on the pale outlier** | `GrassYellow` is sat 0.271 vs family 0.45, the palest layer at 33% of the frame. The knob is `lerp(luminance, albedo, a)` and **cannot exceed 1**, so it can only be applied to *other* layers — desaturating the family toward it is a larger art decision. | 1 propdata edit |
| **Sampler point → linear** | Softens texel edges, but the alpha is smooth and the boundary comes from the height-blend winner flip, so the regions should survive. | shader regen |
| **Re-target the frame** | `Terrain_7_3` may be a poor subject — L26 is absent and L3 is at 5%. Point the rig at the tile/spot the original screenshots came from. | 1 constant |
| **`_HYBRIDHEIGHTBLEND`** | Crisp near, linear far. Gated on the sparkle metric passing — which needs a *working* sparkle metric first. | keyword + regen |

**Method note for the next phase.** Every phase so far that changed nothing was still worth its cost,
because the negatives are what killed the wrong hypotheses. Keep phases to **one variable**, record the
ms block, and stop for a decision.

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

Assets changed: `Assets/01_Game/02_World/Terrain/Materials/Microsplat/MicroSplat_propdata.asset`
(P2 tint on layers 0/1/3/26). Nothing else — all P3 probes were reverted.
