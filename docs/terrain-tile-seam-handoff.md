# Terrain Tile Seam — Handoff

> ## ⚠️ PARTLY SUPERSEDED — read `terrain-blend-log.md` §0 (START HERE) first
>
> This document's **TL;DR below is wrong on its main conclusion.** It states the tile seam is a
> vertex-normal discontinuity and that the **paint is "RULED OUT" by measurement**. Later measurement
> contradicts that: at the `Terrain_0_6` → `Terrain_1_6` boundary (world **X=1000**) the alphamap steps by
> **0.678 of a layer in one 1.95 m texel** — `GrassGreen` going `0.000 → 0.678` — in **94 of 512 rows**, in
> three runs, reproduced across a dozen bakes. **The seam IS a paint defect.**
>
> The normal kink described here is real but is **not** what produces the visible straight cut, and the
> controlled transect put it inside the inland range (0.40°/0.24°/0.59°/0.51° at 5/20/80/300 m). The normals
> route also has **no viable fix** (baked C++-side, no setter), so following this document's recommendation
> spends a session on a dead end.
>
> **What here is still good:** the `PaintNaturalSurfaces` concurrency crash fix (§2, verified), and the record
> of which candidate mechanisms were ruled out and how. Treat everything about the seam's *root cause* as
> superseded by `docs/terrain-blend-log.md` §0 and P21c–P21l.

**Date:** 2026-09-23
**Symptom reported:** a hard, straight seam in the painted terrain along the boundaries
between terrain tiles (visible on sand and through shallow water alike).
**Status:** ⚠️ superseded conclusion — see the warning above. The seam is diagnosed but
**not yet fixed**; one unrelated high-severity defect found and left untouched.

---

## 1. TL;DR

| Item | State |
|---|---|
| `PaintNaturalSurfaces` concurrency crash | **FIXED + VERIFIED** |
| Tile seam — paint (alphamap) discontinuity | **RULED OUT** by measurement |
| Tile seam — height discontinuity | **RULED OUT** by measurement |
| Tile seam — normal (shading) discontinuity | **CONFIRMED as a real defect, NOT fixed** |
| Mountain peaks clamped by vertical budget | **FOUND, NOT touched** (see §7) |

The seam is a **vertex-normal discontinuity**, not a paint or height problem.
Heights are stitched to 0.00 m across every tile edge, but Unity rebuilds each
tile's normals from its **own** heightmap with a clamped edge, so the outermost
central difference degenerates and the shading kinks at the join. Normals are baked
C++-side and `TerrainData` exposes **no setter** — so there is no assign-the-right-
normals fix. See §6 for the only viable route.

---

## 2. Changed files (this session)

### The crash fix — two files, both minimal
- `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/AlphamapSoftBlendUtility.Soften.cs`
- `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/AlphamapSoftBlendUtility.Upscale.cs`

Replaced two `static readonly int[]` scratch arrays (`ActiveLayerBuffer`,
`UpscaleActiveLayerBuffer`) with per-thread storage, matching the `[ThreadStatic]`
pattern already used for the plane buffers beside them. Full reasoning is in the
XML doc comment on `ActiveLayersForThread`.

### The new probe
- `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.Seam.cs` (entry + grid indexing)
- `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.Seam.Measure.cs` (measurement)
- `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.Seam.Report.cs` (report)
- `Assets/Editor/CityPipeline/Probes/WorldProbeCatalog.Registry.cs` (**new** — see note)

> **Note on the registry split:** `WorldProbeCatalog.cs` was at **495 lines**, and
> AGENTS.md §2 caps every `.cs` at 500. It could not take a new probe, so the probe
> table + dispatch were lifted into `WorldProbeCatalog.Registry.cs`, which now holds
> both together (a name in the table but not the dispatch fails silently at runtime —
> they belong in one file). `WorldProbeCatalog.cs` is now ~363 lines and keeps the
> `terrain-summary`/`shoreline` probes.
>
> The registry replaced the old `switch` with a `(Name, Budget, Description, Run)`
> table, so **adding a probe is now a single entry**. `RunSeam` is registered with
> budget **3000**.

---

## 3. How to run the verification (exact commands)

Probes are queued, never run inline (AGENTS.md §9). Reports land in
`artifacts/probes/<name>.txt`; job status in `artifacts/jobs/last-job.txt`.

```csharp
// via mcp__unity__script-execute, body-only mode (method is always void — no `return`)
UnityEngine.Debug.Log(Zombera.Editor.WorldProbeRunner.QueueProbe("seam"));
```

| Job | Entry point |
|---|---|
| Re-run the seam probe | `WorldProbeRunner.QueueProbe("seam")` |
| **Rebuild through paint (the crash test)** | `Zombera.Editor.CoastIterationLoop.QueueToPaintedSurfaces()` |
| Shader-side render + boundary widths | `WorldProbeRunner.QueueProbe("surface-render")` |
| Paint ramp shape / hard cuts | `WorldProbeRunner.QueueProbe("paint-blend")` |
| MicroSplat per-texture settings | `WorldProbeRunner.QueueProbe("microsplat-pertex")` |

**Expected `seam` output right now** (on the live world, seed 1):

```
VERTICAL   medianJump=0.0784 localScale=0.0500 medianRatio=1.57 rowsOver3x=41%
  STITCH RESIDUAL  mean=0.00m worst=0.00m stationsOver1m=0%
  NORMAL KINK      at the seam=4.51  worst=18.32  INLAND CONTROL=2.25  ratio=2.0x
HORIZONTAL medianJump=0.0392 localScale=0.0500 medianRatio=0.78 rowsOver3x=40%
  STITCH RESIDUAL  mean=0.00m worst=0.00m stationsOver1m=0%
  NORMAL KINK      at the seam=5.61  worst=30.73  INLAND CONTROL=1.93  ratio=2.9x
verdict: NO SEAM DETECTED   (that verdict is about PAINT only — read §5)
```

---

## 4. Bug fixed: the `PaintNaturalSurfaces` concurrency crash

**Was:** the stage died ~50 s in, `ok=false`:

```
Operations that change non-concurrent collections must have exclusive access.
A concurrent update was performed on this collection and corrupted its state.
```

**Root cause:** `PaintAllocatedTiles` runs up to 6 `Parallel.For` workers, each
painting+softening+upscaling its own tile. Every worker filled the **same**
`static readonly int[]` scratch array during its soften *and* during its upscale,
while each enumerated its own layer count. Two workers interleaving writes into one
array whose length and contents disagree is exactly that exception. It looked like a
collection bug but was a **shared scratch buffer** — and the fix that had already been
applied to the plane buffers in the same method simply hadn't been applied to the
layer lists next to them.

**Verified:** full rebuild through paint now completes.

| | Before | After |
|---|---|---|
| `ok` | `false` | **`true`** |
| `error` | corruption ×3 | **empty** |
| `PaintNaturalSurfaces` | died ~50 s in | **25,908 ms, completed** |
| `paint-attribution.txt` | absent | written |

`PaintNaturalSurfaces` is now the **single most expensive stage — 25.9 s of a 70.5 s
build (37%)**. Worth profiling now that it is correct.

---

## 5. Ruled out: the seam is NOT the paint

Four independent measurements say the alphamap is smooth and continuous:

| Probe | Measurement | Verdict |
|---|---|---|
| `seam` | median seam jump 0.078 vert / 0.039 horiz vs local per-texel scale 0.050 | ratios 1.57 / 0.78, under the 3.0 bar |
| `paint-blend` | **`hardCuts=0`** over 5,472 transitions, `maxSingleTexelStep=0.11` | no hard edges anywhere |
| `surface-render` | `meanWidth=10.86 m` (≈5.6 texels at 1.953 m/texel) | render is **wider** than the texel — smoother than the paint |

The paint is a single continuous function of the **world**: blend weights come from
`p.WaterDist`, `p.EdgeDist`, `p.ElevAbove`, `p.Slope` (world-space quantities), and
`CoastalSurfaceBlendUtility.cs:337` does an explicit world-space smooth union. Tile
membership never enters the weight.

> **The `seam` probe's "NO SEAM DETECTED" verdict is about PAINT ONLY.** Do not read
> it as "the seam is not real". It is real; it just is not in the alphamap.

---

## 6. The actual cause: normal discontinuity (NOT fixed)

### Evidence
- Heights joined perfectly: stitch residual **0.00 m**, `stationsOver1m=0%` on all
  264 edges (both axes).
- Normals kink at the join: **4.51° / 5.61°** against an inland control of
  **2.25° / 1.93°** measured at the *same* spatial separation — ratio **2.0× / 2.9×**.
- Controlled two-tile experiment, one continuous linear ramp (slope 0.2, expected
  `n.x = -0.1961` on both sides):

  ```
  WEST approaching seam:  -0.1954  -0.1954  -0.1919   <- clamped at its edge
  EAST leaving seam:      -0.1991  -0.1990  -0.1954   <- clamped at its edge
  ```

  Heights match exactly; shading does not.

### Mechanism
Unity recomputes a `TerrainData`'s vertex normals from **its own** heightmap,
clamping at the edge. The outermost central difference becomes one-sided on **both**
sides of the join. The break is abrupt and one cell wide — small in magnitude, which
is why it is a **Mach band** and therefore very visible. It shows through shallow
water because the water is translucent over the same beach.

### Why there is no API fix
A full reflection sweep of `TerrainData` for anything containing `orm`/`ormal`
returns exactly one method:

```
GetInterpolatedNormal(Single, Single)  PUBLIC
```

No `SetNormals`, public or non-public. Normals are baked engine-side.

### The only viable route (untested)
Give the edge central difference a **neighbour to see**: bake each tile with a
one-cell halo sampled from the composed field, so the outermost cell has a real
two-sided gradient. `LandformHeightmapBaker` **already has this exact pattern** for a
different reason — see its `halo` / `InlandWaterBankSmoothing.HaloSamples` handling,
and the comment at `LandformHeightmapBaker.cs:193` ("THE RASTER IS EXTENDED BEFORE
ANYTHING IS COMPUTED ON IT... a blur that can only see its own tile reads a clamped
edge where its neighbour's ground should be").

**This is the same class of bug, already solved once in this codebase for heights.**
That is the strongest lead in this document.

**Caveat:** it changes every baked heightmap, so it needs a full rebuild to evaluate.

---

## 7. Unrelated defect found, NOT touched: peaks are clamped

Reported earlier in the session, still open:

| Knob | Value | Source |
|---|---|---|
| `terrainVerticalSize` | 1000 m | `TerrainGridProfile.cs:14` |
| `seaLevelOffsetY` | −200 m | `TerrainGridProfile.cs:15` |
| → ceiling above sea | **800 m** | `GetTerrainBaseY` |
| `interiorMountainPeakMeters` | **1700 m** | `LandformProfile.cs:193` |

`LandformHeightmapBaker.cs:255` does
`raster[...] = Mathf.Clamp01((worldY - terrainBaseY) * invVertical)`, so everything
above **+800 m** is flattened into a plateau — roughly 900 m of relief, ~90% of each
peak's height above the snow line, deleted. `LandformValidationUtility.cs:93` already
treats `clipFrac >= 0.005` as a failure, and `ValidateAndPublishStage` downgrades that
to a **warning**, so it should already be firing and reading as noise.

The snow bands are computed from `field.WorldHeights` (pre-clamp) while the painter
stamps the post-clamp terrain, so the snow line is placed for a mountain that does not
exist. Cheap fix: raise `terrainVerticalSize` to ~2600–2800 (precision stays fine at
~5.3 m/sample), or drop `interiorMountainPeakMeters` to ~600 to make the authoring
honest.

---

## 8. Open leads, in priority order

1. **Halo bake for normals** (§6) — the real fix for the reported symptom.
2. **Render-based seam probe** — the one measurement not yet built. Render across an
   *actual* tile boundary (the existing fixed rig centres on a tile, so it never
   crosses one) and measure the pixel discontinuity at the seam column. This is what
   would prove a fix worked, and no current probe can show the seam at all.
3. **`drawInstanced` A/B — already run, INCONCLUSIVE.** Original value was
   **`false`**. Flipped all 144 terrains to `true`, re-ran `seam`: readings identical
   (4.51 / 5.61). That is expected and proves nothing, because
   `GetInterpolatedNormal` reads the **stored** TerrainData normals, which
   `drawInstanced` does not touch — it changes the *rendering* path. Settling this
   needs the render probe from item 2. **The setting has been restored to `false`.**
4. **Same-family mush** (§9) — a separate, measured paint defect.
5. **Peak clamp** (§7) — independent, high severity, cheap to fix.

---

## 9. Separate finding: same-family mush

From `paint-blend`'s census over 589,824 texels:

```
layers at partial weight in one texel:  2 -> 16,306 | 3 -> 61,169 | 4 -> 84,383 | 5 -> 178,960
MOST same-family layers at partial weight:  4 -> 173,500
texels with 2+ same-family layers: 100.0%   (mean 3.497)
```

Every texel has ≥2 same-family layers at partial weight, modal value **5**. On a grass
tile those are `GrassGreen`, `GrassYellow`, `Grass`, `MeadowGrass`, `SparseGrass` — five
near-identical grass albedos averaged together. `microsplat-pertex` shows nothing
separates them:

```
interpolationContrast (row1.a): 0.000 x31, -0.590 x1   -> set on 1 of 32 layers
grass-family layers share ONE set of Tint/colour/contrast values: NO
_Contrast = 0.400
```

Five similar textures at partial weight average into a flat olive smear and the argmax
flickers texel-to-texel — the "photo of a TV screen" mottle visible in
`artifacts/surface/sparkle-Terrain_7_3.png`. MicroSplat's own READ line: *"HeightBlended
picks one per texel (hard, mottled boundaries)."*

Note `surface-sweep` **does not support** the simple same-family hypothesis: narrow-boundary
tiles are spread across the alpha column rather than tracking `sameFam` (e.g.
`Terrain_8_8` narrow%=19.8 at sameFam 3.19, vs `Terrain_11_11` narrow%=24.4 at sameFam
0.00). Treat the mush as a real quality problem, **not** as the confirmed cause of the
seam.

---

## 10. World / probe facts worth knowing

- 144 terrains, 12×12 grid, **1000 m** tiles, heightmap **513**, alphamap **512×512**,
  **32 layers**, `metresPerTexel = 1.953`, `terrainVerticalSize = 1000`.
- Live painter: `mode=Quality`, `cellResolutionPaint=True`, `coarseRes=256`
  (≈3.91 m coarse cells), `texelStride=1`, `skipSoften=False`,
  `coarseSoftRadius=3`, `postSoftRadius=3`.
- Map is 12 km; `coast-map.png` is a **heightmap** render, so it can show no paint.

### Tooling gotchas hit this session (save yourself the time)
- **`script-execute` body-only mode generates a `void` method.** `return <expr>` fails
  with `CS0127`. Assign to a variable or just call it.
- **`Debug.Log` from `script-execute` goes to Unity's `Editor.log`**
  (`%LOCALAPPDATA%\Unity\Editor\Editor.log`), **not** the MCP cache at
  `Temp/mcp-server/ai-editor-logs.txt`. `Debug.LogError` *is* captured by
  `console-get-logs`; use it when you need the value back through MCP.
- **`console-clear-logs` currently fails** — `Temp/mcp-server/ai-editor-logs.txt` is
  held open by another process (the documented AGENTS.md §8 condition). Read
  `Editor.log` instead.
- **`reflection-method-find` cannot see `TerrainData` members** (it missed even
  `GetSteepness`). Use a `script-execute` reflection sweep when it matters.
- **A bad control nearly ended this investigation wrongly.** A first version of the
  normal-kink control compared the seam (2 samples 3 m apart) against inland samples
  **60 m** apart and reported the seam as *0.2×* — i.e. "clean". Normal angle grows
  with separation, so a wider baseline always wins. The control must hold the
  **separation** fixed and move only the **location**. Corrected, it reads 2.0–2.9×.

---

## 11. State left behind

- **`drawInstanced` restored to `false`** on all 144 terrains (verified in log).
- `artifacts/drawinstanced-original.txt` holds `false`; safe to delete.
- No scene save was performed; **`World_Gen.unity` is dirty as usual — do not save it.**
- The world on disk was last built through `PaintNaturalSurfaces` (seed 1) and is
  usable for probing.
- Nothing else was left modified.
