# Fitting a Meshy garment onto a UMA body, inside Unity, without Blender

This records what the fitted-garment pipeline actually does and, more importantly, the things that were **measured and
wrong** along the way. Every number below came from a run in this repo on the Meshy white T-shirt
(`Assets/00_Inbox/Meshy/Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx`); they are not estimates.

Read this before changing anything in `Assets/Editor/UmaContent/Fitting/`. Several of the traps cost a whole session
each, and two of them made a *correct-looking* renderer report a *wrong* conclusion.

## The single fact that explains most of the trouble

**An imported garment is a triangle soup, not a surface.**

| budget | vertices | triangles | distinct positions |
|---|---|---|---|
| 3,000 | 4,226 | 3,000 | 1,480 |
| 6,000 | 7,116 | 5,999 | 3,025 |
| 9,000 | 9,559 | 8,999 | 4,504 |

Neighbouring triangles **do not share vertex indices** — the import splits every UV/normal corner, and the fitter welds
*positions* without ever merging *indices*. At the 3,000 budget, 4,988 of 6,994 edges read as "open boundary" and an
index-space loop finder reported **328** boundary loops where a shirt has **four**.

Consequence: anything that walks the index graph is walking soup.

- Weight smoothing averaged each triangle with itself → cracks.
- Surface smoothing did the same → the raw per-vertex projection was applied unsmoothed → spiked collar.
- Boundary detection found 328 loops → no rim could be identified.

`UmaPositionGroups` exists so that no third subsystem has to rediscover this. It groups vertices within 0.2 mm and is
used by the weight transfer, the vertex-neighbour graph, the normals, the boundary finder, the fold relaxer and the
chord pass.

## Pipeline order and why it is that order

```
EnsureFolderLayout → PrepMeshSource → DecimateMesh → FitToBody → TransferWeights → BuildFittedSlot
                   → BuildOverlay → BuildRecipe → BuildItem → IconCapture → Register → Verify
```

Inside `UmaGarmentFit.TryFit`, in order, each pass with the reason it cannot move:

1. **Scale + place** from bone landmarks (`UmaFitRegionCatalog`), then a 180° yaw — the Meshy export faces backwards.
2. **Sleeve rotation** — `UseSleevePose`, **off by default**. A/B with everything else identical: on, the armhole rim
   folded into white shards; off, a clean sleeve. It was needed when the sleeve carried the DCC's weights.
3. **Clearance** — penetration only. Pushing every vertex *out* to the target inflated 3934 of 4226 vertices and
   distorted 88 triangles (worst 17×) at the collar.
4. **Shrinkwrap** — one target surface (body + clearance), displacement smoothed, then re-projected.
5. **Boundary pass** — identifies the real openings in position space and treats them as free edges.
6. **Curvature clamp** — lowers the offset in *deep* creases only (local radius < 3 cm).
7. **Arm clearance** — extra room on underarm surfaces only (see below).
8. **Relax** — tangential smoothing (14 passes, 20 mm tether) then unfold passes.
9. **Clearance again, then chord pass, then clearance again** — the guarantee runs after everything that moves a vertex.
10. **Winding repair**, **position normals + normal-field smoothing**.

## Clearance: the number that mattered most

`DefaultClearance("Chest")` was **5.5 cm**, chosen to outrun a 4.8 cm "skinning sink". Measured on the worn render, the
whole shirt then sat at *exactly* the clearance (mean = worst = 0.0550 m) — a uniform offset shell whose displacement
exceeds its own triangle size (~3 cm), which folds the mesh at every concavity. The close-up showed sharp shards, not
tears.

At **2.2 cm** the surface reads as fabric. The sink it was guarding against came from the *unwelded* weight field, which
is now welded per position, so the guard no longer has to be that large.

## Openings: what a shirt actually has

Measured at the 6,000 budget, in position space — **7 loops**:

| loop | perimeter | shape | verdict |
|---|---|---|---|
| hem | 1.361 m | ring | keep |
| collar | 0.935 m | ring | keep |
| cuffs ×2–3 | 0.222–0.281 m | ring, **100 % arm** | keep |
| small hole | 0.156 m | ring, 100 % arm | **closed** |
| pinhole | 0.042 m | ring, 100 % arm | **closed** |

Two traps here:

- **A thinness test does not find these.** Perimeter²/area scored every real loop between 16 and 38, i.e. all rings; the
  "underarm slit" hypothesis was wrong and cost a round. Size separates them: every real opening is ≥ 0.222 m.
- **"Does the loop encircle a limb?" does not work either.** A *loose* cuff's centre falls outside the arm exactly like a
  hole's does, so at a 0.6 m threshold it capped both cuffs and the arm burst through. The size cut (0.18 m) is what
  distinguishes them.

## Shading: `RecalculateNormals` is wrong on this mesh

`Mesh.RecalculateNormals` averages a corner only with the triangles that share its **vertex index**. On soup that is one
face normal per triangle, i.e. flat shading — which is why "the shoulder is torn" survived three rounds of geometry
fixes. It was never torn.

`UmaGarmentNormals.Smooth` accumulates *area-weighted* face normals per position, then smooths the normal field over the
position graph (4 passes). Measured on the shipped slot: triangles with >12° between corner normals fell
**3385 → 2455**, worst corner spread **173.7° → 91.5°**.

## Folds, chords, and the armpit

Three separate defects all landed in the same 30 cm of cloth:

- **Folds** — triangles whose winding ends up facing into the body, counted against the *body's* outward normal (the
  garment's own normals agree with a fold, so they cannot be the reference). Full-3D relaxing *toward neighbours* fights
  the clearance floor in a crease and reported "167 → 167 after 6 passes"; **tangential** relaxing (neighbour offset
  minus its normal component) is what actually flattens them.
- **Chords** — every vertex verifiably outside, yet the triangle between them cuts into the skin. The deepest was
  **4.76 cm** and it is what "the armpit is showing body" looked like. Sampling four points per triangle (centre plus
  three edge midpoints) is what found them; a vertex or centroid test misses them on 10 cm facets.
- **The chord pass was only clearing chords it was willing to touch.** It skips any triangle with an edge over
  `MaxTriangleEdgeMetres` (80 mm), because pushing the corners of an oversized facet used to lengthen it into a spike.
  With the acceptance gate in place the split became measurable: **28 of 28 remaining chords sit on facets wider than
  80 mm** — every single one on a triangle the pass refuses to look at. That is why it reported `30 → 2 after 6 passes`
  while the surface still cut **33 mm** into the arm at (±0.37, z 1.45–1.55). The second guard compounds it:
  `MaxTotalMetres` (25 mm) is smaller than the displacement the deepest chord needs. Both are now fixed guards (per-fit overrides go through the explicit-guard overload; they were settable statics until finding #231, which fixed them leaking across every later fit in a session) and
  are being re-measured, because a spike is caught independently by the gate's edge-growth check instead of by keeping
  the guard shut.
- **The push that creates slivers** — the chord pass once moved a sleeve vertex 6 × 3 cm = 18 cm and stretched the
  mesh's longest edge from 10.3 cm to **18.45 cm**, which *was* the thin spike on the render. It now has a 25 mm total
  budget per position and skips triangles wider than 8 cm. Raising either measured worse, and those numbers are in the
  code comments so nobody re-derives them.

### Underarm clearance sweep

The remaining patch was the arm standing in front of the sleeve. Giving arm-supported cloth more room fixes it — but
only where the surface points **down or inward**. A uniform factor puffed the sleeve into a balloon.

| arm clearance | skin px on the close-up | note |
|---|---|---|
| 1.7× (uniform) | 429 | baseline |
| 2.6× (uniform) | 180 | sleeve visibly puffed |
| 2.6× (underarm only) | 230 | shape restored |
| 3.4× (underarm only) | 61 | current default |
| 4.2× (underarm only) | 424 | sleeve opens so far the arm shows *around* it |

`UmaGarmentFit.ArmClearanceFactor` is a settable static specifically so sweeps need no recompiles.
`artifacts/sweep-arm-clearance.ps1` drove 3.40 → 3.20 in 0.01 steps and logged to `artifacts/arm-clearance-sweep.txt`.

## Performance: where the time went

A fitted run measured **76 s**, and the answer was not "the pipeline is slow" but one stage and then one function:

| stage | ms | |
|---|---|---|
| **FitToBody** | **66 675** | 88% of the run |
| DecimateMesh | 2 415 | |
| BuildFittedSlot | 1 735 | |
| PrepMeshSource | 1 208 | |
| BuildOverlay | 1 148 | |
| TransferWeights | 855 | |
| IconCapture | 738 | |
| Register | 303 | |
| everything else | ~200 | |

The durations were already being collected for the Item Pipeline window but never printed, so a CLI run could only guess.
`UmaContentPipelineRunner.AppendTimings` now appends them, longest first, to every report.

Inside `FitToBody`, **476 214 body queries cost 51 934 ms** — 99% of the stage. Splitting them per pass
(`UmaGarmentFit.QueryLog`) named the culprits:

```
relax=206095  chord=163402  curvature=29440  clearance1=15601  shrinkwrap=12318
meanAfter+rms=12318  winding=12040  boundary=6523  arm=6159  meanBefore=6159  normals=6159
```

**relax + chord = 78% of all queries**, because both ask the body about every vertex or every triangle sample, repeatedly.

**The fix was one constant.** `UmaBodySurfaceQuery` sized its grid for 4 triangles per cell, which on this body is a
**67 mm** cell — so a query tested roughly **550 triangles** to find the nearest one, at ~110 µs each. Sizing for 0.5
triangles per cell makes the cell 33 mm, and the ring walk is bounded by the best distance it has already found, so the
number of *cells* visited barely changes while the triangles in them drop 8×.

| | triangles/cell | cell | fit | run |
|---|---|---|---|---|
| before | 4 | 67 mm | 52 041 ms | 76 s |
| | 0.5 | 33 mm | 23 803 ms | 36 s |
| | 0.15 | 24 mm | 21 870 ms | 34 s |

Two other savings came from my own mistakes rather than from tuning:

- **The acceptance gate's coverage pass queried the body about every vertex** — the feet and the head included, a metre
  from any cloth, which is the grid's expensive far path. Restoring the garment-bounds rejection before any query took
  the gate from 13 752 ms to 2 082 ms.
- **Far points now scan the triangle list instead of walking rings.** A ring costs O(r³) cell visits, so a point a metre
  outside the body walks ~16 rings of almost entirely empty dictionary misses; a linear scan over 11 328 triangles is
  several times cheaper. `OutsideGrid` decides, and the far-along path is what the pre-placement diagnostics use.

**Two rules earned here:**

1. **A per-stage number is not an attribution.** "FitToBody 67 s" was already visible; what was missing was that 78% of it
   sat in two passes, and that the two passes were only expensive because of a constant in a third file. Instrument at the
   boundary that every piece of work crosses — here, `TryClosest` — rather than adding a stopwatch per pass first.
2. **A failed compile leaves the PREVIOUS assembly loaded.** `unity recompile` reports `error CS…`, but it also drops the
   CLI connection while the domain reloads, so the error is easy to skim; a `run_script` check then compiles happily
   against the stale assembly and reports success, and the next run re-measures the *old* build with identical numbers.
   That happened once here. `artifacts\recompile.ps1` now greps for `error CS` and refuses to declare success.

## The armpit chords: what was tried, and the floor

A 2,000-triangle budget was requested with **zero** triangles cutting through the body. That target is not reachable on
this asset with the tools here, and the attempts are worth recording because each one was plausible:

| approach | tris | chords | folds | visible result |
|---|---|---|---|---|
| plain 2,000 (shipped) | 1,999 | 45 (2.25%) | 3 | two chest patches, armpit cavity |
| split facets >50 mm | 5,252 | 8 | 165 | — |
| split >80 mm, then trim to 2,000 | 2,000 | 9 | 116 | repair collapsed by the trim |
| split >80 mm, then graded chord clear | 1,999 | 8 | 50 | **worse**: shredded sleeve, bigger chest patch, collar notch |
| fit dense, then decimate to 2,000 (probe) | 2,000 | 26 (1.30%) | 37 | not rendered |
| plain 6,000 | 5,999 | 30 (0.50%) | 14 | chest clean, armpit only |

Three things this establishes:

1. **Subdivision cannot pay for itself.** Splitting the offending facets adds 800–3,300 triangles; trimming back to the
   budget collapses exactly the repaired region, because quadric error does not care that those triangles were placed on
   purpose.
2. **Displacement bottoms out at ~8 chords, and the residual is worse than the disease.** Chords and folds are one defect
   seen from two sides: pushing cloth off a 128–220 mm facet tears it, so the chord count falls while folds rise from 3
   to 50–165 and the render degrades. The count is a weaker signal than the picture here.
3. **Budget is not the axis either.** The ladder holds the chorded facets at 122–128 mm from 2,500 to 9,000 triangles, and
   even 9,000 leaves 27 chords. The decimator produces a handful of very large facets across the armpit at every budget.

**What would actually reach zero at a fixed count** is a decimator that refuses a collapse whose resulting triangle would
cut the body — a body-aware error term. `Whinarn.UnityMeshSimplifier` exposes no hook for that, so it means patching the
vendored package or writing the collapse loop in-house. That is the honest next step for a hard zero, and it is a project
rather than a tweak.

`UmaGarmentRefine.MaxFacetMetres` (split) and `UmaGarmentRefine.ClearChordsAfterFit` (displacement clear) both exist and
are **off by default**, because measured as a whole each one ships the worse half of its trade.

## Measuring it, and four ways the measurement lied

**Judgement lives in `UmaFitAcceptance`** — a verdict computed from distances on the mesh, described below. Use
**`UmaWornPreviewJob`** — `Zombera.Editor.UmaWornPreviewJob.Queue(recipePath, race)` — for every *visual* judgement.
It renders with Unity's own camera, materials and lights and writes `artifacts/uma-export/worn-<recipe>-*.png` plus a
captioned sheet. The two are complementary: the render shows what a player would see, the acceptance gate says whether
that is because of geometry or lighting.

1. **`Renderer.bounds` is already world space.** Treating it as local and transforming its corners by `localToWorld`
   doubled the offset: the focus point for a body at x = 1.1 sat at x = 2.2, so the camera aimed a metre beside it and
   three of four panels came back empty. The side panel survived only because the error lay along its view axis.
2. **`camera.Render()` draws the entire scene.** A "compare" sheet came back with *four* bodies for two avatars —
   leftover previews from probe scripts. All preview renders now go through a dedicated layer (31) and a culling mask.
3. **A skin-colour threshold is not a body silhouette.** Highlighting "skin-toned pixels" looks like a body mask and is
   not one: shadowed limbs fall below the threshold, and UMA merges body and garment into a **single**
   `SkinnedMeshRenderer` (13,452 verts = 6336 + 7116), so you cannot hide the body to get a garment-only silhouette.
   Count skin inside a *known box* over the defect instead, and say which box.
4. **And it stopped working entirely once the garment had a real texture.** The threshold (`R − B > 40 && R > 140`) was
   only ever valid because the overlay was a **4×4 flat placeholder texture**, so fabric rendered as neutral grey. When
   the authored albedo was wired in — warm white, with shading — the test began counting *lit fabric* as skin. The same
   build then measured 185, 299, 329, 198 and 252 "skin pixels" across a clearance sweep with no usable ordering, and
   the visually cleanest run scored worse than a worse one. **A metric whose answer depends on the lighting of the
   material it is measuring cannot decide anything**, which is why judgement moved to the gate below.

## The acceptance gate

`UmaFitAcceptance.Analyze(vertices, triangles, body, query, clearance, quality, referenceLongestEdge)` measures the
fitted mesh against the body surface and returns a verdict plus every number behind it. It is computed in
`FitToBody` — where the body, the query and the clearance are in scope — held on the context, and enforced one stage
later by `Verify`, keyed on `UmaFitQuality`: **Strict fails the run, Relaxed downgrades to a warning** for garments
meant to stand off the body.

| metric | what it means | gate |
|---|---|---|
| **penetration** | a vertex inside the body — the body shows through the cloth | ≤ 0.5% of verts, deepest ≤ 8 mm |
| **suspension** | a vertex far above the clearance shell — a push pass flung it | ≤ 1% of verts |
| **chords** | all three corners outside, the triangle between them inside — cloth cutting through the skin | ≤ 0.5% of tris |
| **inverted** | a triangle facing into the body, measured against the *body's* normal | ≤ 0.5% of tris |
| **stretch** | longest edge now vs longest edge **before the fit** | growth ≤ 1.5× |
| **coverage** | body surface with no cloth over it | **reported, not gated** — see below |

Two of those gates had to be fixed before they were worth anything, and both were my own errors:

- **Stretch was counting the decimator.** Gating on "edges longer than 6× the median" flagged 26 edges and failed the
  run — but the pre-fit mesh already had all of them. The metric now takes the longest edge *before* the fit and
  reports the ratio: measured `152.7 mm vs 167.3 mm before (×0.91)`, i.e. the fit **shortened** its longest edge. A
  spike is a multiple, not a percentage.
- **Coverage was counting the hem.** Comparing body points to the nearest cloth *vertex* inside a 15 mm cylinder
  "covered" only 469 of 2327 points — a property of the sampling, since the cloth's median edge is 20.5 mm and its
  vertices are further apart than the cylinder is wide. Nearest-point-on-a-**triangle** has no spacing assumption;
  combined with a 2 cm rim exclusion (found from the mesh as edges used by exactly one triangle) and an 80 mm domain,
  coverage went from 395/830 with a 150 mm "opening" to **395/443 with a 78.8 mm opening** — the difference being the
  abdomen under the hem and the neck above the collar, neither of which is a hole.

**Coverage is reported, not gated, and that is a measured decision.** "Is there cloth in front of this body point"
cannot be answered by a nearest-point test in a concavity: at the armpit the closest cloth is the chest panel *beside*
the point rather than the sleeve over it, so correctly covered geometry still reads as 36 "behind the body" + 12
"facing the wrong way". Making it decisive needs a ray cast along the body normal — and even then a hole's own rim
looks exactly like the hem's. What it *is* good for is finding a hole *inside* the region the garment covers, and saying
where; the denominator is only the body points with cloth within 80 mm, so a garment that is not over the body at all
drops out of the measurement instead of failing it. The counts, the reason breakdown and a bounding box of the uncovered
points are printed above the verdict.


## What a garment SHOULD look like — measured from UMA's own content

Measured with `AgentScripts/ProbeUmaGarmentReferences.cs` (writes `artifacts/uma-fit/uma-garment-references.txt`).
`corners/position` is the ratio of distinct (position, UV) pairs to distinct positions: **1.0 means every vertex is
shared and the mesh is a surface**; higher means Unity will split it back into a soup.

| slot | verts | tris | positions | corners/position | bones |
|---|---|---|---|---|---|
| FemaleTshirt01 | 1,411 | 2,446 | 1,265 | **1.07** | 20 |
| FemaleTankTop | 1,283 | 2,080 | 1,082 | 1.19 | 19 |
| M_Freebie Robeset Robe | 2,398 | 3,536 | 1,750 | 1.14 | 31 |
| MaleJeans01 | 2,230 | 4,120 | 2,136 | 1.04 | 11 |
| M_Wrapped Pants | 556 | 964 | 501 | 1.08 | 11 |
| **our Meshy T-shirt** | **6,159** | **5,999** | 2,990 | **2.06** | 21 |

Two conclusions that set the target:

1. **A UMA T-shirt is 2,446 triangles and 1,411 vertices.** Ours is 2.45x the triangles and 4.4x the vertices at the same
   visual job, so "fewest triangles while keeping quality" has a concrete benchmark rather than a guess.
2. **UMA's garments share vertices (1.04–1.19); ours does not (2.06, and 1.42 in the imported source).** At 2,500
   triangles our shirt falls apart (3,318 visible-skin pixels in the shoulder close-up) while UMA's 2,446-triangle
   T-shirt is fine. The difference is not the budget — it is that a soup of 2,500 triangles carries ~5,000 vertices that
   cannot share normals, weights or a smoothing graph.

**The lever, therefore, is vertex sharing, not decimation settings.** Measured in Blender on the source FBX: 15,717
positions but 22,296 distinct (position, UV) corners — every corner owns a unique UV. A fresh `smart_project` at the
default 66 degrees measured **22,302** corners, i.e. no better than the original, so the angle limit (number of seams)
is the parameter to search, not the unwrap itself. Until the layout shares seams the decimator's border/curvature
preservation cannot work either (measured: both 6,000 and 9,000 budgets produced 11,848 triangles).

## What is still open

- **The armpit chords, and the density hypothesis is now REFUTED.** The budget ladder
  (`artifacts/budget-ladder-gate.txt`) measured the gate at four budgets with everything else fixed:

  | budget | tris | chords | deepest chord | inverted | chord facet edge (median / max) |
  |---|---|---|---|---|---|
  | 2,500 | 2,500 | 38 (1.52%) | 39.6 mm | 5 | 126.8 / 169.3 mm |
  | 4,000 | 3,999 | 36 (0.90%) | 42.0 mm | 8 | 128.2 / 165.0 mm |
  | 6,000 | 5,999 | 30 (0.50%) | 32.9 mm | 14 | 122.8 / 151.5 mm |
  | 9,000 | 9,000 | 27 (0.30%) | 28.7 mm | 23 | 121.6 / 174.3 mm |

  Tripling the triangle count moves the chord count 38 → 27 and the deepest chord not at all, **because the offending
  facets do not get smaller**: their median edge stays 122–128 mm at every budget. The decimator keeps producing a
  handful of very large facets in the same place whatever the budget, so spending triangles cannot fix it. That is a
  negative result worth having — it retires "density is the limiting factor", which this document previously claimed.

- **The facet cap is the mechanism that does move it, and it is one placement fix away.** Splitting every edge over
  60 mm takes chords 28 → 14 and keeps the longest edge at 74 mm, but it *adds* folds (13 → 49), because a new midpoint
  of a chord starts INSIDE the body and the fit's teleporting passes (`ArmClearance` sets a vertex to `nearest surface +
  5.7 cm` outright) move it 15 cm. Refining *before* the fit measured two vertices 27 mm apart becoming 170 mm apart.
  `UmaGarmentRefine.MaxFacetMetres` is therefore **0 by default** until the midpoint is placed from its two endpoints'
  shell positions rather than from the nearest surface anywhere — then re-measure.

- A thin crescent of arm at the sleeve's lower-inner edge: **61 px** in a 30 cm close-up, invisible at body scale.
- A single dark notch at the collar rim (a rim triangle, not a body poke-through).
- `IconCapture` still renders through its own path and warns that it is using the active scene rather than the icon
  render scene.

