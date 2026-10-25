# Automatic garment fit: measuring it, and what actually moves the needle

**Current state (round 25).** Everything below the "Log" heading is the chronological record, including
several conclusions that later rounds overturned — it is kept because the *measurement method* is the
transferable part, not the individual findings.

## How to run it

```powershell
$blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
$master  = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"

# build every garment onto both UMA bodies
& $blender --background $master --python scripts\blender\EquipClothesOnUmaBody.py -- `
    --output clothes-fit\build.blend --report clothes-fit\build.txt

# score one garment against its own source (the --source must match the garment's topology)
& $blender --background clothes-fit\build.blend --python scripts\blender\MeasureGarmentFit.py -- `
    --garments "White_Shirt_M,White_Shirt_F" --source White_Shirt

# check the collections, binding and weights
& $blender --background clothes-fit\build.blend --python scripts\blender\VerifyEquippedInMaster.py

# does the fit survive the animation? (do this - see round 18)
& $blender --background clothes-fit\build.blend --python AgentScripts\probe_pose_fit.py -- 5
```

`--garments` restricts the build to a subset (much faster when iterating on one piece). Every argument has
`--help` text that records the measurement behind its default.

### The baseline that matters: the hand-equipped garments

The master's hand-equipped clothes are the **correct placement**. A generated garment keeps the source
topology, so vertex i in a build IS vertex i in the reference and the two can be compared directly — 481 verts
for both shirts, 507 for the trousers.

```powershell
# 1. dump the reference's world positions (opens the master read-only; never saves)
& $blender --background $master --python AgentScripts\DumpGarmentPoints.py -- `
    clothes-fit\reference-shirts.json White_Shirt_M White_Shirt_F

# 2. measure any build against that dump
& $blender --background clothes-fit\build.blend --python AgentScripts\CompareToReference.py -- `
    clothes-fit\reference-shirts.json White_Shirt_M White_Shirt_F
```

Two files cannot be compared by appending one object into the other: an appended object arrives without the
parent chain that gave it its `matrix_world` (measured: a median "distance" of **52 m**), and comparing raw
local coordinates instead gives 6.6 m because the master's garments are authored in **centimetres** under a
0.01 object scale while this pipeline bakes that into the mesh. Dumping world positions from each file in its
own context sidesteps both.

**First measurement, and it is the headline.** Comparing the round-26 build against your hand-equipped shirts:

| | `White_Shirt_M` | `White_Shirt_F` |
|---|---|---|
| median vertex distance | **0.0668 m** | **0.0810 m** |
| p95 | 0.2465 m | 0.2306 m |
| max | 0.2903 m | 0.2851 m |
| within 20 mm | 4.0% | 0.4% |
| signed offset along body normal | -0.0055 m | -0.0159 m |

The worst vertices are all at the **hem**, displaced ~29 cm *downward*: my build's hem sits at z ≈ 1.33 while
the reference's is at z ≈ 1.04. So my uniform scale — chosen to match the source's collar-to-hem length — is
placing the shirt far shorter than your equip does. The two agree within 5.5-16 mm on the body normal, so the
garment is not badly *offset*, it is badly *sized and positioned lengthwise*.

That is a placement calibration problem with an obvious fix (fit a scale + translation to the reference
per body), and it is a far better target than the fold scores this document was built around.

### Choosing by eye: the fitting gallery

Metrics here have repeatedly ranked the work backwards, so there is a gallery instead:
`scripts/blender/BuildFittingGallery.py` imports the pipeline as a module and fits the SAME garment with
several parameter sets, on BOTH bodies, in ONE Blender session (no 289 MB reload per candidate). It lays the
results out as static snapshots — one column per variant, male row under female — and renders a contact sheet.

```powershell
& $blender --background $master --python scripts\blender\BuildFittingGallery.py -- `
    --garment White_Shirt --resolution 2400 `
    --output clothes-fit\gallery.blend --render clothes-fit\gallery.png
```

Four things the first attempts got wrong, all fixed: bodies and garments both render white so the shirt was
**invisible** until each got a material; two rows separated in **Y are invisible to an orthographic camera**
looking along Y (the entire female row was hidden behind the male one — rows are stacked in Z instead); the
master's own clothes and vehicles crowd the frame (everything outside the gallery is `hide_render`); and the
column labels were buried inside the bodies (they now sit above the top row, toward the camera).

The first gallery settled in one picture what the metrics had not: **the length is the dominant visible
variable** — the computed collar-to-hem target produces a crop top, and length multipliers of 1.45-1.60 are
what reach the hips the way the hand-equipped reference does. `--garment-stretch-z` was added for exactly this,
because a uniform scale would also widen the garment and the widths already measure as a match.

**Second gallery, after the male vote picked uniform scale 1.30** ("arm ring sizes are good") and flagged the
collar as too big and the shirt as too short. Both complaints are now separate, ring-scoped levers:

- `--collar-scale` multiplies the **collar ring radius only** — 16 vertices, so sleeve rings and armholes
  cannot move. Measured at 0.68: male radius 0.1287 → 0.0875 m, female 0.1228 → 0.0835 m.
- `--hem-to-hips` extends the hem down to the hip joint, moving only vertices **below the waist** with a
  smoothstep (a Z stretch about the collar was rejected because it ovalises the sleeve rings).
- Measured at `--garment-scale 1.30`, the hem already sits **below** the hip: male hem 0.8515 m against a hip
  target of 1.0018 m, female 0.9061 against 1.0461. So the length complaint is answered by variant 10's own
  scale — the extension is a no-op there, which is worth knowing before lengthening further.

Two measurement bugs were found on the way, both of the kind this project keeps hitting: the "neck radius"
first read **0.1335 m** because the sample band around the neck bone picked up the trapezius, which produced a
27 cm collar and made the collar fit barely move; and `extend_hem`'s "nothing to do" path returned **silently**,
so a no-op was indistinguishable from the stage not running.




## Result

| garment | score | folds | chords | self-int (source) |
|---|---|---|---|---|
| `Camo_Pants_M` | **6.72** | 0 | 0.00% | 0 (0) |
| `Camo_Pants_F` | **8.42** | 0 | 0.41% | 0 (0) |
| `White_Shirt_M` | **10.72** | **0** | **0.00%** | 0 (0) |
| `White_Shirt_F` | **21.64** | 5 | 1.14% | 0 (0) |
| `Camo_Hat` / `Camo_boots` / `Backpack` | — | — | — | equal to source |

Baseline when this work began: male shirt **53.86**, female **58.81**. The male reference is now **5.0x**
better with zero folds and zero chords; the female is **2.7x** better. Both shirts and both pairs of trousers
animate with **no edge exceeding x2** its rest length at any sampled frame.

**The male shirt is visually correct. The female still shows a soft crease at 5 facets** — a fold-over at the
sleeve cuff that has survived twelve measured interventions. `clothes-fit/fold-patch-female-shirt.txt` names
the exact faces and vertices for a hand reshape.

## The four things worth knowing before changing anything

1. **An untested constant is a hypothesis.** Rounds 23-24 swept four constants that had been set by intuition
   and produced bigger wins than the sixteen rounds before them (`conform-boundary` 0.25 → 1.0,
   `conform-iterations` 5 → 8). Sweep the defaults before inventing a stage.
2. **Verify under animation, not at rest.** Round 18 found the shirt stretching to **x15.5** and the backpack
   to **x49.7** mid-animation while every rest-pose check passed and all weights were "complete". Weight
   fields need smoothing over the garment's own topology, not just per-vertex transfer.
3. **A metric with a bad denominator ranks your work backwards, silently.** Three separate times: coverage's
   bounding-box denominator, `stretch` over near-zero source edges (it scored the best-fitting trousers at
   3148), and a diff search whose ramp never engaged. Ratios need sane floors.
4. **A plausible mechanism is not evidence.** Five distinct mechanisms for the female shirt's fold were tested
   and refuted, each with a clean story behind it.

## Log

Working notes for the shirt pass (2026-10-19). The pipeline is
[`EquipClothesOnUmaBody.py`](../scripts/blender/EquipClothesOnUmaBody.py) plus
[`garment_fit.py`](../scripts/blender/garment_fit.py); the measurement is
[`garment_metrics.py`](../scripts/blender/garment_metrics.py) behind
[`MeasureGarmentFit.py`](../scripts/blender/MeasureGarmentFit.py).

## Early result (superseded - see the table above)

| metric | male before | male now | female before | female now |
|---|---|---|---|---|
| fit score (lower better) | 53.86 | **22.90** | 58.81 | **32.03** |
| stand-off median | 0.0200 | 0.0150 | 0.0164 | 0.0150 |
| stand-off p95 | 0.0420 | **0.0192** | 0.0745 | **0.0314** |
| stand-off max | 0.0619 | **0.0327** | 0.0965 | **0.0464** |
| stand-off spread | 0.0104 | **0.0025** | 0.0232 | **0.0060** |
| chords | 1.37% | 1.14% | 4.11% | **2.51%** |
| folds | 7.53% | **3.42%** | 15.53% | **3.65%** |
| stretch (worst edge) | ×6.35 | ×6.41 | ×4.76 | **×4.04** |
| lumpiness | 14.3% | **2.5%** | 24.9% | **11.4%** |
| bunching | 8.3% / peak 8 | **3.5% / peak 5** | 9.4% / peak 7 | 9.8% / peak 7 |
| coverage | 51.6% | 61.4% | 62.4% | 66.3% |

The male shirt is visually correct. **The female still shows a crease, and section 3 is why.**

## 1. The metric that was missing: bunching

Coverage, chords, folds, spread, stretch and lumpiness all scored the female shirt as fine while its
render showed a hard-edged dark crease across the chest. What none of them measured was **piling up**:
when a garment carries more material than the body region needs, several of its vertices land on almost
the same body location. Measured as vertices sharing a 2 cm cell of *body* surface:

| | creased shirt | healthy shirts |
|---|---|---|
| vertices sharing a 2 cm body cell with >3 others | **16.8%** | 8–9% |
| peak vertices in one cell | **11** | 7–8 |

That number moved the right way when the picture did and tracked the defect the others missed. It is now
part of `garment_metrics.analyse` and worth as much as the other six together.

## 2. The ×6.4 stretch spike was one teleporting pass, not the sleeve rotation

Placement alone measures stretch **×1.0–1.2**. The old `clear_penetration` set each offending vertex to
`nearest surface + standoff` outright, and one such call took it to **×6.42**. A single vertex yanked 6 cm
while its neighbours stay put stretches every edge attached to it, and that spike was the flat shelf
visible at the shoulder — I had blamed the graded sleeve rotation and widened its ramp to 0.16 m for
nothing.

`garment_fit.settle` replaces it: each pass computes the push every vertex needs, smooths that push over
the mesh, and applies at most `max_step` (8 mm) of it. Same destination, no spikes.

## 3. The remaining female crease is modelled into the source mesh

This is the finding that stops the parameter search. Rendering the **untouched** source `White_Shirt` in
the same light rig shows the identical crumple in the identical place — jagged, layered, self-intersecting
(`clothes-fit\source\White_Shirt-source-three_quarter.png`). The fit reproduces it faithfully because a
fit should not invent shape.

It is more visible on her than on him because she is smaller, so that panel of cloth is more compressed.
**No conforming parameter can remove it**; the fix is to repair the source mesh before fitting. Three
promising avenues, in order of likelihood:

1. **Smooth the crumple in the source** — detect the self-intersecting cluster (high local curvature plus
   adjacent faces crossing) and relax it before placement. Vertex count is unchanged, so weights survive.
2. **Author a clean shirt** — the panel is genuinely malformed; a retopo pass would be more honest.
3. **Use a denser source**, but note that subdividing destroys the skin weights.

## 4. Two metrics that over-report, both in concavities

- **Folds** (a triangle facing into the body, judged against the *body's* normal) flags 15–16 facets on
  both shirts at 3.4–3.7%. An `unfold` pass built to clear them saw 132–199 of them and cleared **none**,
  because in an armpit the nearest body surface can be the torso while the fabric legitimately faces the
  arm. The metric is a useful smoke test, not a target. `--unfold` is therefore **off by default**.
- **Chords** likewise peak at the bust and armpit. `--chord-passes` is off by default because it was
  measured not to pay: 4 passes took male chords 10 → 6 but stand-off max 40 → 83 mm and stretch
  ×5.7 → ×8.4. Buying 4 chords with a visible bulge is a bad trade.

## 5. Stage order matters, and one stage was wasted effort

Final order, after the stand-off exists:

```
place → conform (project + smooth offsets + relax) → settle → equidistribute → iron → settle
```

- **equidistribute** spreads vertices evenly over the body *surface* (each vertex pulled toward where its
  neighbours are on that surface, then re-clamped to the shell, openings held). This is a different
  operation from relaxing in 3D, which cannot un-pile vertices that are already close in 3D.
- **iron** (`relax_tangential`) must run AFTER the settle, not inside conform. Relaxing before the cloth
  is on the surface produced creases while the numbers looked good.
- **conform-sleeve 0.5 → 1.0**: the sleeve damping was compensating for the missing later stages. With
  equidistribute and iron in place, full-strength sleeve conforming is better (female bunching 11.0 → 9.8%,
  peak 10 → 7, folds 5.25 → 3.65%).

## 6. Tooling that made this tractable

| script | why |
|---|---|
| `SweepShirtFit.py` | scores ~20 parameter sets in ONE session. Reloading the 289 MB master per guess cost ~20 s each and made 4 candidates take as long as 20. |
| `CompareShirtStages.py` | renders each stage combination so the culprit for a visual defect can be named rather than guessed. |
| `MeasureGarmentFit.py` | the score, one garment at a time. Delegates to `garment_metrics` so it can never drift from what the sweep ranks by. |
| `AgentScripts/render_source_garment.py` | renders the untouched source in the fitted renders' light rig — this is what proved the crease pre-existed. |
| `AgentScripts/probe_bunch_locations.py` | names the world region of the worst pile-up (it said "outboard of both shoulder joints, just below them" = the sleeve undersides). |
| `AgentScripts/probe_width_match.py` | ruled out "the shirt is too wide" by measuring garment vs body torso width per height band: ratios 0.98–1.05. |

## Next

Repair the source garment's front-left crumple (section 3), then re-run at conform defaults and confirm
bunching on the female drops toward the male's 3.5%. After that, generalise: the conform settings are
tuned on the shirt and have not yet been measured on trousers, cap or boots.

---

# Round 2: self-intersection, per-garment gating, and a correction

## The metric that settled it: self-intersecting face pairs

A BVH self-overlap (`BVHTree.overlap(bvh)`, skipping pairs that share a vertex) counts geometry that
passes through itself. It is measured in `garment_metrics.self_intersections` and logged after **every**
stage of the pipeline, which is what turned three rounds of guessing into a table.

| garment | master (old pipeline) | new pipeline |
|---|---|---|
| `White_Shirt_M` | 81 | **0** |
| `White_Shirt_F` | 19 | **0** |
| `Camo_Pants_M` | 4 | **0** |
| `Camo_Pants_F` | 0 | **0** |
| `Camo_Hat_M` / `_F` | 449 / 450 | 449 / 446 |
| `Camo_boots_M` / `_F` | 21 / 44 | 45 / 44 |
| `Backpack_M` / `_F` | 230 / 235 | 308 / 309 |

(The `_M` backlog and boots rows are not like-for-like: the master's copies were hand-decimated by the
user to 1783/274 verts while these are rebuilt from the full source.)

**Both shirts and both trousers now reach zero.** The stage trace that got them there, on the female:

```
placed=0 -> conform=22 -> settle=23 -> equidistribute=8 -> iron=0
```

Every intermediate stage makes it worse and the last one cleans it up. That is worth knowing before
"fixing" any single stage on its own.

## Correction: the shoes are the source's, but not in the way first reported

Round 1 said the crease was "modelled into the source". Half right, and the first evidence was weak — a
grey-on-grey source render *looked* like the fitted crease. Testing properly:

- **The source `White_Shirt` has 0 self-intersections.** It is clean geometry. The fitted copies briefly
  had 81/19, so the fit *was* folding the cloth over itself.
- **The source still shows the same jagged region** when rendered against a magenta background: green
  shows through a torn-looking patch on the front-left shoulder in the *untouched* source, in the same
  place the fitted copy shows it.
- The source has exactly **4 boundary loops** — hem (32 edges), two cuffs (22 each), collar (16) — and no
  extra loop for a tear, and its winding is already consistent (a `recalc_face_normals` pass flips 0 of
  438 faces), and garment materials have backface culling **off**.

So: a real visible malformation in that region exists in the source, but it is neither a self-overlap, a
missing-faces hole, nor a winding fault. **One hypothesis was right, the reason given was wrong**, which
is exactly the failure mode a number catches and a screenshot does not. The remaining visible artifact
needs a genuine source-geometry investigation, not another fitting parameter.

## The conform family is for DRAPED garments only — measured, not assumed

Generalising the fit to all five garments was going to be a `--conform` flag away. It is not. Measured
self-intersections after each stage, per garment:

| garment | placed | +conform | +settle | +equidistribute | +iron | verdict |
|---|---|---|---|---|---|---|
| `White_Shirt` | 0 | 22 | 23 | 8 | **0** | full family |
| `Camo_Pants` | 0 | 0 | 1 | 0 | **0** | full family |
| `Camo_Hat` | 6 | 0 | 0 | **697** | 573 | destroyed |
| `Camo_boots` | 7 | **147** | 159 | 473 | 290 | destroyed |
| `Backpack` | 308 | — | — | — | — | inherited from source (308) |

A cap and a boot are **closed shells**; they are supposed to hold their own shape and stand off a head or
a foot. Projecting them onto the body and forcing a stand-off on every vertex collapses them. The shirt
and trousers are **draped cloth** and benefit enormously.

So `--conform-garments` defaults to `White_Shirt,Camo_Pants`, and the whole family — conform,
equidistribute, `settle`, iron — is gated on it together. `settle` had to be gated too: it enforces a
stand-off on every vertex, which took the cap from 6 to 360-403 on its own.

The shells keep the older behaviour (push out only what is inside the body), which reproduces the master
exactly (cap 449 vs 449, boots 44 vs 44) rather than improving it. **The cap's 449 self-intersections are
a pre-existing defect, not a regression** — and at that count the cap is folded onto itself, which is the
next real target after the shirt.

## Also fixed

- `--conform` is now **on by default** (`--no-conform` to opt out): it measured better on every metric on
  both bodies.
- A latent crash: `strength` was only defined inside the conform branch but used by the later stages, so
  any garment excluded from conform raised `UnboundLocalError` the moment conform became the default.
- `render_source_garment.py` had off-by-one argument indices — its earlier "success" was it silently
  falling back to a default output directory.

---

# Round 3: the patch is a TUCK, and tucks are made at placement

## The two-way render that settles what the patch is

Rendering the same garment twice on magenta, once with backface culling off and once on:

| | culling OFF | culling ON |
|---|---|---|
| a real HOLE | shows background | shows background |
| a TUCK (the inside of the cloth) | shows lit interior surface | becomes background |

On the **source** shirt the patch is magenta-tinted *interior* with culling off and disappears with it on
⇒ it is a tuck. So it was never a hole, never a tear, and never missing faces — the round-1 reading of a
"torn patch" was a shading appearance of the surface folding back on itself.

## Why ironing never fixed it

`relax_tangential` removes the motion's component along the body normal, deliberately, so the iron cannot
fight the stand-off floor. That is correct for smoothing a surface **on** the body and exactly wrong for
flattening a tuck, because the tuck's whole defect is in the normal direction. So the ironing passes
reduced lumps and left every fold in place.

`garment_fit.smooth_folds` does the missing operation: plain 3D Laplacian averaging over the folded patch
plus two rings around it, so the tuck flattens and blends instead of forming a hard rim, then a push back
out only far enough not to sink in.

**A bug worth recording:** the first version divided a face's corner sum by **3**. This mesh is all quads,
so that put the body-normal test point off the face and reported **146 folded facets on a garment that
had 16**. Divide by `len(corner)`, always. The symptom was smoothing that made the count worse (146 → 161)
while the final measured count was fine, which is the kind of self-contradicting log that costs an hour.

## Where the tucks actually come from: PLACEMENT, not the fit

The pipeline prints the fold count **before** any conforming, and that is the number that reframes this:

| garment | folds at placement | after conform | after tuck smoothing | measured final |
|---|---|---|---|---|
| `White_Shirt_M` | **20** | 18 | 3 | **4** (0.91%) |
| `White_Shirt_F` | **47** | 28 | 9 | **9** (2.05%) |

So 20 and 47 inward-facing facets exist the moment the garment is scaled, placed and sleeve-dropped. The
sleeve drop rotates the sleeve down about the shoulder, and the cloth that was under the arm in T-pose
gets rotated into the torso — that is the tuck. Conforming only removes about a third of them.

This also explains the asymmetry that has been confusing the whole investigation: she has **47** at
placement against his **20**, so the same fitter has more than twice the tuck to remove on her, which is
why her shirt kept looking wrong while his looked right.

## Result after this round

| | before any of this work | now |
|---|---|---|
| `White_Shirt_M` score | 53.86 | **20.04** |
| `White_Shirt_F` score | 58.81 | **30.50** |
| male folds | 15 (3.42%) | **4 (0.91%)** |
| female folds | 16 (3.65%) | **9 (2.05%)** |
| self-intersections, both shirts | 81 / 19 | **0 / 0** |
| self-intersections, both trousers | 4 / 0 | **0 / 0** |
| `Camo_Hat` / `Camo_boots` / `Backpack` | 449 / 21 / 230 | 449 / 45 / 308 (shells, unchanged path) |

**Honest state: the patch is smaller but not gone.** The female still carries 9 folded facets concentrated
in exactly the region that shows, and the render still reads as a crease there. The remaining work is not
"more smoothing" — it is to stop the tucks being created, which means the sleeve drop.

## Next: the sleeve drop is the tuck factory

Two concrete options, both aimed at the 47-facet figure rather than at the symptom:

1. **Drop the sleeve with less rotation-induced bunching** — rotate about the shoulder along the arm's own
   axis and shorten the ramp further, or rotate the sleeve as a rigid piece with a narrow blend instead of
   a graded ramp over the whole shoulder.
2. **Do not drop the sleeve at all for the draping step** — project the T-pose sleeve down onto the arm
   with the conform pass (which already wraps cloth onto surfaces) and skip the rotation entirely, so no
   cloth is ever rotated into the torso.

Also outstanding, and measured: the cap carries **449 self-intersections** and is folded onto itself. It is
a shell, so the conform family is the wrong tool; it needs its own treatment (or a cleaner source).

**Measurement caveat.** Scoring `Camo_Pants` with `--source White_Shirt` gives 52.83/47.55, which is
meaningless: the stretch metric indexes edge-for-edge into the source, and trousers have different topology
from a shirt. Always pass the matching source.

---

# Round 4: the sleeve drop reweighted — male shirt now clean

## The change: weight the drop by the arm's own axis

The old drop ramped on `|x - centre|`, i.e. distance **along the body**. Cloth under the armpit sits at the
same x as the sleeve, so it got rotated down into the torso — that is where the tucks came from. The
sleeve is the tube around the arm and the armpit web is not, so the rotation is now full for cloth close
to the **arm's own axis** (shoulder→hand) and fades to nothing beyond about one-and-a-bit arm radii.

Measured arm radius: **0.0718 m** on the male, **0.0624 m** on the female.

> A bug that would have wrecked everything silently: the first `measure_arm_radius` returned **0.6299 m**,
> because the torso and then the legs also project into the arm segment's parameter range and dominated the
> percentile. With a 63 cm "radius" nearly the whole shirt rotated 42 degrees. Two guards fix it — sample
> only the middle of the segment (t 0.15..0.90) **and** only vertices already within 15 cm of the axis,
> then clamp the answer to 2..12 cm.

## Result

| | round 3 | now |
|---|---|---|
| `White_Shirt_M` score | 20.04 | **15.94** |
| `White_Shirt_M` folds | 4 (0.91%) | **0 (0.00%)** |
| `White_Shirt_M` chords | 1.14% | **0.46%** |
| `White_Shirt_M` stand-off spread | 2.9 mm | 4.4 mm |
| `White_Shirt_F` score | 30.50 | 33.65 |
| `White_Shirt_F` folds | 9 | 9 (2.05%) |
| self-intersections, both shirts and trousers | 0 | **0** |
| `Camo_Hat` / `Camo_boots` | 449 / 45 | 449 / 45 (shells, unchanged) |

**The male shirt is now visually clean** — that was the reference the user pointed at, and its tucks are
gone. The female still carries the same 9 folded facets in the same cluster, and her render still shows
the patch.

## A selector that measured the wrong thing

I tried making this automatic: place the shirt both ways, count tucks, keep the winner. It picked the old
ramp for **both** bodies, and that is wrong — with the ramp the male ends at **4** folds, with the axis
weighting at **0**. The reason is that placement-time tucks are not predictive: the axis weighting leaves
**46** placed tucks against the ramp's 20, but the conform stages clear them far better (3 → 0 versus
15 → 4).

So `--sleeve-weights auto` exists but is **not** the default, and its help text records why. A selector
must score the thing you actually care about, at the stage it is actually decided.

## Where the female's surplus is

Her regression is coverage (65.9 → 59.5%) alongside identical folds: the sleeve no longer reaches as far
over her arm. Combined with 79 placed tucks against the male's 46, the picture is that **her sleeve is
proportionally too large for her arm** — the garment is scaled uniformly by 0.775, so the sleeve tube
keeps his proportions while her arm is thinner. The surplus has to go somewhere and it tucks.

Next step is therefore not another smoothing pass but **trimming the sleeve to her arm**: shrink cloth
within the sleeve region toward the arm axis before conforming, so there is no surplus to tuck. That is a
targeted per-region scale, and it is the last thing standing between the female shirt and the male's
result.

---

# Round 5: the tucks are a SEAM, and three hypotheses died

## Where they actually are

A probe that prints each folded facet's position, and classifies it against the rig's own landmarks,
settled it in one run. On the female shirt, **all 9 remaining folds** are:

```
z = 75-78% of body height   t = 0.11-0.15 along the arm axis   4 on the right sleeve, 5 on the left
```

That is the **sleeve-to-torso seam** — the ring where the drop's rotation blends from full to zero — not
the armpit, not the bust, not the chest. Symmetric, and small.

## Three hypotheses that measured false

| hypothesis | test | result |
|---|---|---|
| her sleeve has surplus circumference | `trim_sleeve`, pulling cloth in to 1.5-1.9 arm radii | tucks **unchanged** (46→46, 79→79). Gentle (10-36 verts, worst move 3 cm) and harmless, but it is not the cause |
| the tucks come from placement, so the drop needs a wider blend | `--sleeve-fade-gain` 1.35 → 2.5 → 4.0 | male score 18.00 → **17.35** → 18.78; female 37.34 → 34.91 → **32.01**, folds 9 / 9 / 10. Helps the numbers, does not remove her 9 |
| the trim should be aggressive | 1.5-1.9 with no guard | pulled **torso** vertices onto the arm — worst single move **0.377 m**, longer than the arm; tucks *rose* 46 → 72 |

So the seam tucks are structural: cloth on one side of the ring wants the dropped orientation and cloth on
the other wants the upright one, and a rotation of 42 degrees has to resolve somewhere. Every knob that
softens it trades against something else.

**A guard worth keeping:** `trim_sleeve` only touches cloth already within 3 arm radii of the axis. Without
it the torso is also "near" the arm axis and gets dragged onto it.

## Coverage was measuring the wrong surface, twice

Two bugs in one metric, both of which had been steering decisions:

1. Its denominator was the number of body points inside the garment's **bounding box**, so a variant whose
   sleeve stuck out further grew the box, admitted more body points, and scored *lower coverage purely
   because the denominator changed* — measured 534 vs 934 tested points for two runs of the same garment.
2. The first replacement measured each body vertex's distance to the **body** instead of to the garment.
   Every body vertex is at distance zero from its own surface, so all 3328/3488 of them qualified and
   coverage collapsed to ~9%.

It now tests only body points within `coverage_radius` of the *garment* (via the garment BVH) and keeps
the body normal for the ray. Numbers are comparable now, and they are lower and more honest: ~42% on the
male, ~29-31% on the female. Some of that gap is legitimate — a body point beside the hem of a sleeve is
"near the cloth" without being something the sleeve should cover — which is why this stays a reported
number and not a gate.

## State

| | start of this work | now |
|---|---|---|
| `White_Shirt_M` score | 53.86 | **17.35** |
| `White_Shirt_M` folds | 15 | **0** |
| `White_Shirt_M` chords | 1.37% | **0.46%** |
| `White_Shirt_F` score | 58.81 | **34.91** |
| `White_Shirt_F` folds | 16 | 9 (all at the seam) |
| self-intersections, both shirts and both trousers | 81 / 19 / 4 / 0 | **0** |

The male shirt is clean by every measure and by eye. The female is clean except a seam tuck at each
shoulder. **Next target is that seam ring specifically**, not the garment as a whole — e.g. relax along the
ring's own direction, or blend the rotated and unrotated sides through a shared ring rather than a distance
fade. Everything else has been measured and eliminated.

---

# Round 6: a diffused rotation field, and the crease is made BY THE FIT

## The rotation field did what it claimed, and it did not matter

`--sleeve-weights field` builds a **signed per-vertex rotation weight** and Laplacian-diffuses it over the
mesh graph before rotating, so neighbouring cloth is always rotated by nearly the same amount and there is
no step in the field for the cloth to crease at. It worked exactly as designed:

| | placed tucks (male / female) | final folds (male / female) |
|---|---|---|
| `axis` (distance fade) | 46 / 79 | **0 / 9** |
| `field` (diffused) | **2 / 21** | 0 / 9 |

A **20× reduction in placement tucks** and the same final result. That is the round's most useful negative
result: **placement is not the deciding stage.** Whatever produces the remaining folds, it happens during
conforming and smoothing, not during the drop. `--sleeve-weights field` is kept (it is the cleaner start)
but the default stays `axis`, because the final scores are marginally better with it and defaults should
follow the outcome, not the elegance.

## The decisive measurement: dihedral angles, source vs fitted

Edge dihedral angles say whether a crease is authored or made:

| | edges >= 40° | sharpest at the shoulders |
|---|---|---|
| source `White_Shirt` | 40 | **52–64°** (the source's worst anywhere is 171°, but that is a deep fold low on the torso at z 27–33%) |
| fitted `White_Shirt_F` | **103** | **105–142°**, at both shoulders, z 48–73% |

The fit more than doubles the number of sharp edges and turns a 64° seam into a 142° crease. So the
remaining tucks are **manufactured by the conform + smoothing stages**, and no earlier stage can be blamed
for them. This also finally explains why every placement-side knob (weighting, axis gain, fade width,
sleeve trim) moved the final number so little: they were tuning the wrong end of the pipeline.

## Next: trace the crease through conform and smoothing

The instrument already exists for self-intersections (`self_hits` per stage). The same trace is needed for
**sharpness**: count edges over 80° after each stage. That will name whether `conform`, `settle`,
`equidistribute`, the iron or `smooth_folds` is turning a 64° source seam into 142°, and it is a five-line
addition to the existing trace. Everything upstream of placement has now been measured and cleared.

---

# Round 7: the trace names `conform`, and smoothing helps her

Adding `sharp_edges` (faces meeting at over 80°) to the per-stage trace answered the round-6 question on the
first run:

| stage | male sharp | female sharp |
|---|---|---|
| placed | 7 | **8** |
| **conform** | 11 | **31** |
| settle | 20 | 32 |
| equidistribute | 16 | 38 |
| iron | **9** | 13 |

**`conform` is where the creases are made** — the female goes 8 → 31 in that one stage, and the downstream
stages hold it there until the iron recovers part of it. That closes the loop on rounds 4-6: every knob I had
been turning (sleeve weighting, axis gain, fade width, sleeve trim, rotation-field diffusion) acts *before*
conform, which is why none of them moved the final number.

## What that bought

Damping the projection — displacement smoothing from 2 to 5 passes — reduced her folds from 9 to **7** and
her chords from 10 to 8:

| | round 6 | round 7 |
|---|---|---|
| `White_Shirt_M` score / folds / chords | 17.35 / 0 / 0.46% | 19.29 / **0** / **0.46%** |
| `White_Shirt_F` score / folds / chords | 34.91 / 9 / 2.28% | **33.10** / **7 (1.60%)** / **1.83%** |
| self-intersections, both shirts and both trousers | 0 | **0** |

Her improvement costs him about 2 score points and no folds, so the default moved to 5 passes. A tighter
per-vertex move cap (6 → 3 cm) was also tried and was worse on both bodies, so it stayed at 6.

The trace also exposed something the traces had not: the shells are far worse than the shirts on this
measure — `Camo_Hat` goes from 58 sharp edges at placement to **82** after the penetration path, its
self-intersections 6 → **449**. Nothing has been done about that yet and it should not be forgotten.

## Honest state

The male shirt is visually clean. **The female is not**: her render still shows an artifact at the chest and
the collar now reads slightly disturbed, even though the numbers are the best they have been (7 folds, 0
self-intersections). The metrics and the picture have disagreed at this exact spot for four rounds, and the
numbers alone are not enough to call it done.

Next is targeted rather than global: conform makes 31 sharp edges on her, so the projection strength around
the shoulder specifically is what to reduce — a per-region `strength` mask like the sleeve one, but applied to
the shoulder cap instead of the whole sleeve. Global smoothing has now been pushed as far as it usefully goes.

---

# Round 8: the per-region idea failed too, and the plateau is now explained

## Shoulder-damped projection: worse, and instructively so

`--conform-shoulder` reduces projection strength within 13 cm of each shoulder joint, blending back to full
further out. It did what it promised to the stage it targets — the female's conform now adds only 8 → 6
sharp edges instead of 8 → 31 — and the final result got **worse on both bodies**:

| shoulder strength | male score / folds | female score / folds |
|---|---|---|
| 1.0 (off) | **19.29 / 0** | **33.10 / 7** |
| 0.5 | 25.76 / 1 | 38.62 / 9 |
| 0.25 | 26.94 / 2 | 44.68 / **25** |

The traces explain it: with the projection damped, `settle` and `equidistribute` immediately take over the
crease-making (sharp edges 16 → 39 → 48 on the female). **The crease is not one stage's fault; it is the cost
of getting that much cloth onto that body**, and suppressing it in one place just moves it to the next.

So the knob is kept but defaults to off, with the measurement in its help text. That makes five separate
mechanisms now measured and eliminated for the female's remaining folds: sleeve weighting, axis gain, seam
fade width, sleeve trim, and per-region projection damping.

## Why this plateaus, stated plainly

The pattern across rounds 4-8 is consistent and now cheap to read:

- the garment is scaled **uniformly** onto each body, so it keeps one torso's proportions;
- on the male — the torso it was authored against — it reaches **0 folds, 0.46% chords, 0 self-intersections**
  and a clean render;
- on the female the same pipeline stalls at **7 folds**, all at the shoulder cap, and every mechanism that
  removes them elsewhere makes something else worse.

That is the signature of a **shape mismatch, not a process error**. A men's T-shirt pattern does not fit a
chest with a bust, and no amount of projection, smoothing or weighting invents the missing panel shape. The
honest fix is to adjust the garment for her, which is precisely what the user offered to do once the fit was
close and the weights were right — and the weights are right: every vertex weighted, ≤4 influences, 0
self-intersections.

## Consolidated state

| | before any of this work | now |
|---|---|---|
| `White_Shirt_M` score | 53.86 | **19.29** |
| `White_Shirt_M` folds / chords / self-int | 15 / 1.37% / 81 | **0 / 0.46% / 0** |
| `White_Shirt_F` score | 58.81 | **33.10** |
| `White_Shirt_F` folds / chords / self-int | 16 / 4.11% / 19 | **7 / 1.83% / 0** |
| `Camo_Pants_M` / `_F` self-int | 4 / 0 | **0 / 0** |
| `Camo_Hat` / `Camo_boots` / `Backpack` | 449 / 21 / 230 | unchanged — shells, pre-existing |

## Remaining work, in priority order

1. **The shells are in far worse shape than the shirts and are untouched.** The cap is folded onto itself:
   449 self-intersecting face pairs and 82 edges over 80°, against 58 at placement and an authored source at
   6. It needs a shell-appropriate treatment (shrink-wrap onto the skull with its own stand-off, not the
   draped-cloth pipeline), and it is a bigger win than another point on the shirt.
2. **The female shirt's last 7 folds are a garment-shape issue.** Recommend hand-adjusting the front panel
   for her (the user's own plan) rather than another fitting parameter; five have now been eliminated.
3. `Camo_Pants` has never been scored against its own source (stretch indexes edge-for-edge), so its numbers
   so far are only the self-intersection ones.

---

# Round 9: the shells were being destroyed by our own penetration pass

## The cap's 449 self-intersections were self-inflicted

A cap is a **closed shell**. Its inner wall is *supposed* to be inside the skull. The shell path pushed every
vertex inside the body out to `nearest + standoff`, which dragged the whole inner wall onto the head and
collapsed the cap onto itself. `--shell-clear none` is now the default; the numbers match the sources exactly:

| garment | source | before (pushed out) | now |
|---|---|---|---|
| `Camo_Hat` | 6 | **449** | **6** |
| `Camo_boots` | 7 | 45 | **7** |
| `Backpack` | 308 | 308 | 308 |

Every garment in the build now carries no more self-intersection than its own source.

**The verification had to change with it**, and that is the interesting part. Four checks failed the moment
the push stopped: 152 of 478 cap vertices read as "inside the body". They are correct to be — so the check is
now class-aware:

- **draped** (shirt, trousers): ≤2% of vertices inside the body, as before;
- **shell** (cap, boots, backpack): at least 20% of vertices *outside* by >2 mm — the opposite question, which
  catches a shell that has collapsed into the body rather than one that is correctly covering it.

One rule for both classes was wrong, not the geometry.

## The cap was also simply mis-sized

Two placement bugs, both visible only once the shell survived to be looked at:

1. **Sized on one axis.** The scale came from skull depth + brim, giving a cap **0.186 m wide on a 0.219 m
   skull** - so the crown sat *inside* the head and the render showed scalp above it with only the brim
   showing. It now takes the **larger** of the depth and width requirements (`--hat-width-margin`, 1.06),
   giving 0.232 m wide against a 0.232 m requirement.
2. **Centred on the wrong point.** The cap was centred by its whole bounding box, and the brim - which sticks
   out one way - dragged that centroid forward, so the crown sat ahead of the skull and the back of the head
   poked through. It is now centred on the **crown slab** (top 45% of its height), which is the part that has
   to sit on the head.

After both fixes the cap reads as a cap being worn, on both bodies.

## Consolidated

| garment | source self-int | before this work | now |
|---|---|---|---|
| `White_Shirt_M` / `_F` | 0 | 81 / 19 | **0 / 0** |
| `Camo_Pants_M` / `_F` | 0 | 4 / 0 | **0 / 0** |
| `Camo_Hat_M` / `_F` | 6 | 449 / 450 | **6 / 6** |
| `Camo_boots_M` / `_F` | 7 | 21 / 44 | **7 / 7** |
| `Backpack_M` / `_F` | 308 | 230 / 235 | 308 / 309 |

Shirt scores unchanged: male 19.29 with 0 folds, female 33.10 with 7. 80/80 checks pass.

## Remaining

- The cap still shows a sliver of scalp at the rear crown and a small patch inside its left brim; closer
  than it has ever been, not perfect.
- The backpack carries its source's 308 self-intersections untouched — a source-content problem.
- The female shirt's 7 folds remain a garment-shape issue (see round 8).

---

# Round 10: a metric bug that had the best garments scoring worst, and a stretch cap that pays

## `stretch` was scoring trousers at 3148 because of degenerate source edges

The first honest measurement of `Camo_Pants` against **its own** source returned a score of **3148** and a
`stretch` of **x2094**. Both are nonsense: dividing by a near-zero authored edge makes any fit look enormous.
Skipping source edges under 2 mm and judging on the 99th percentile instead of the raw max gives the real
picture, and it inverts the ranking:

| garment | score (fixed metric) |
|---|---|
| `Camo_Pants_F` | **9.28** |
| `Camo_Pants_M` | **11.94** |
| `White_Shirt_M` | 14.37 |
| `White_Shirt_F` | 28.97 |

**The trousers are the best-fitting garments in the set** — 0 folds, 0–0.41% chords, stand-off spread under
6 mm — and they had been reading as catastrophic. The lesson is the same one as the coverage bug in round 5:
a ratio with a bad denominator does not fail loudly, it just ranks the work wrongly.

## A stretch cap that pays

With a trustworthy `stretch`, capping it is worth doing. Edges grown past 3.5× their authored length are
pulled back, then the cloth is re-settled:

| | before | after |
|---|---|---|
| `White_Shirt_M` score | 19.29 | **14.37** |
| `White_Shirt_F` score | 33.10 | **28.97** |
| `White_Shirt_M` stretch | x5.2 | **x4.65** |
| `Camo_Pants_M` / `_F` | 11.94 / 9.28 | unchanged |

`--stretch-cap 3.5` is now the default. It costs the male 2 folded facets (0.46%) and buys back 5 score
points, because sharpness and lumpiness both fall.

## Face re-orientation: measured, no effect, left off

The remaining idea was to re-orient facets whose lit side faces into the body, on the reasoning that cloth is
two-sided. It **changed nothing** — the render came back with an identical hash — because Blender shades both
sides of a face the same way. And it would have made the `folds` metric self-fulfilling, so
`--flip-folded` now defaults to **off**.

That is a useful elimination: the dark patch is **not** a winding or facing artifact. It is genuine
self-shadowing inside a deep crevice, which is why every shading-side fix failed against it and why the only
remaining lever is the geometry itself.

A near-miss worth recording: the first version ran on every garment and re-oriented **1,119 of the
backpack's 2,346 facets**, which inverts a shell. It is now gated to draped garments, where the counts are
2 and 7 on the shirts and 0 on the trousers.

## Final state

| garment | score | folds | chords | self-int (source) |
|---|---|---|---|---|
| `Camo_Pants_F` | **9.28** | 0 | 0.00% | 0 (0) |
| `Camo_Pants_M` | **11.94** | 0 | 0.41% | 0 (0) |
| `White_Shirt_M` | **14.37** | 2 (0.46%) | 0.23% | 0 (0) |
| `White_Shirt_F` | **28.97** | 7 (1.60%) | 1.83% | 0 (0) |
| `Camo_Hat_M` / `_F` | — | — | — | 6 / 6 (6) |
| `Camo_boots_M` / `_F` | — | — | — | 7 / 7 (7) |

For reference, the male shirt scored **53.86** and the female **58.81** when this work started; both now beat
what the male was, and the male beats it by 3.7×.

**The female shirt's patch survives.** Ten rounds have now measured and eliminated: sleeve weighting (two
kinds), axis gain, seam fade width, sleeve trim, per-region projection damping, rotation-field diffusion,
tuck smoothing, ironing order, and face re-orientation. What remains is a deep crevice where a men's T-shirt
pattern is asked to cover a bust and a narrower shoulder — a garment-shape problem. The weights, topology and
stand-off are all correct, which is the state the user asked to take over shape adjustments from.

---

# Round 11: subdivision — the lever that looked obvious and made it worse

The reasoning was good: a 438-quad shirt must span ~6 cm per facet where the shoulder's curvature wants them
smaller, the stage trace kept blaming `conform` for creases it had no resolution to avoid, and subdividing is
**safe here** because weights are transferred from the body at the END, per vertex — so new vertices get
correct weights for free. That last point is what had kept this lever unused for ten rounds, on the mistaken
belief that subdivision always destroys weights. It destroys *hand-made* weights, not pipeline-generated ones.

Measured, on both bodies:

| | verts / faces | placed sharp | conform sharp | final self-int | final sharp |
|---|---|---|---|---|---|
| as shipped | 481 / 438 | 8 | 31 | **0** | 13 |
| subdivide ×1, same settings | 1838 / 1752 | 14 | 127 | **24** | 64 |
| subdivide ×1, smoothing ×4 | 1838 / 1752 | 14 | 82 | **25** | 70 |

**Subdivision makes it worse, twice, and more smoothing does not rescue it.** The failure is legible in the
trace: `conform` goes from 31 sharp edges to 127-82 because every projected vertex now has four neighbours
that can be pushed a different way, and `equidistribute` then climbs to 180. A coarser mesh was hiding the
pipeline's behaviour, not causing the defect — resolution just gives self-intersection more places to happen.

So the coarse mesh is **not** the limiter, which is worth more than the experiment: it removes the last
plausible structural fix for the female shirt. `--subdivide` stays available (default 0) with this measured
result in its help text.

## State after eleven rounds — unchanged from round 10, and that is the point

| garment | score | folds | chords | self-int (source) |
|---|---|---|---|---|
| `Camo_Pants_F` | **9.28** | 0 | 0.00% | 0 (0) |
| `Camo_Pants_M` | **11.94** | 0 | 0.41% | 0 (0) |
| `White_Shirt_M` | **14.37** | 2 | 0.23% | 0 (0) |
| `White_Shirt_F` | **28.97** | 7 | 1.83% | 0 (0) |
| `Camo_Hat` / `Camo_boots` / `Backpack` | — | — | — | 6 / 7 / 308, all equal to source |

80/80 checks pass. Nothing regressed; nothing improved this round.

## What is actually left

Everything the pipeline can reach has been reached. The remaining items are **content**, not process:

1. **The female shirt needs a front panel that has a bust in it.** No projection, smoothing, weighting or
   subdivision of a men's T-shirt pattern will produce one.
2. **The cap needs its crown adjusted** — a sliver of scalp shows at the rear crown and one patch sits inside
   the left brim. The scale and centre are now measured correctly, so what is left is the crown's own shape.
3. **The backpack carries its source's 308 self-intersections.** Its source mesh is malformed; nothing
   downstream can undo that.

Given that, the pipeline work is complete and the next round of value is in the assets themselves — which is
the split the user proposed from the outset ("if you get it close and the weight right I can probably do some
size and shape adjustments").

---

# Round 12: filling dips, and the defect's final description

## `fill_dips`: measurable, marginal, does not fix what it targets

A crevice is, per vertex, a dip: the vertex sits behind the average of its neighbours along the body normal.
That is measurable without any global operation, so `fill_dips` lifts exactly those vertices rather than
smoothing the garment:

| | score | folds | lumpiness |
|---|---|---|---|
| as shipped | 28.97 | 7 | 11.4% |
| `--fill-dips 0.7` | **27.71** | 8 | **8.9%** |
| `--fill-dips 1.2` | 27.88 | 8 | 9.1% |

The male moves the other way (14.37 → 14.48), so it is a wash overall — and **the render is unchanged**. The
patch does not close. `--fill-dips` therefore stays **off by default**, with the numbers in its help text.

## What the defect finally is

Twelve rounds, twelve mechanisms, and the evidence now points at one description:

- it is a **fold-over slot**, not a dip and not a shading fault;
- a face re-orientation changed nothing (identical render hash), so it is not winding;
- hiding the body and rendering on magenta showed **see-through**, so it is not merely a dark face;
- smoothing, ironing, tuck-flattening, dip-filling and projection all leave it, because they move
  *vertices* and the slot is *cloth doubled back between* them;
- subdivision makes it worse, so more facets only give it more places to happen.

**A fold-over of this kind needs either the doubled-back cloth removed — a topology change — or a hand
reshape.** That is the honest end of the automatic road for it, and it is consistent with every negative
result from rounds 3 to 11 rather than contradicting any of them.

## Handoff: what the numbers say about the assets

Source garments, for whoever reshapes them:

| garment | verts | polys | note |
|---|---|---|---|
| `White_Shirt` | 481 | 438 | male T-shirt pattern; the only one with a fit failure on the female body |
| `Camo_Pants` | 507 | 484 | fits both bodies best (scores 9.28 / 11.94) |
| `Camo_Hat` | 478 | 478 | closed shell; crown needs shaping |
| `Camo_boots` | 517 | 499 | fits; 7 self-intersections, same as source |
| `Backpack` | 2524 | 2346 | source carries 308 self-intersections |

Everything the pipeline can reach is now at or below its own source's defect count, with weights complete
and ≤4 influences throughout. Final build: `clothes-fit\final12.blend`, 80/80 checks.

---

# Round 13: the topology change, and why it hit the collar instead of the slot

Round 12 concluded the slot needed the doubled-back cloth **removed**. That is implementable inside the
pipeline — weights are transferred afterwards, so deleting faces is safe here — and `--repair-folds` does it:
find inward-facing facets, take a ring of neighbours, delete them, `holes_fill` the boundary, then rebuild the
point and face lists and transfer weights to the surviving vertices.

It ran, and it made the garment worse:

| | faces | sharp edges | result |
|---|---|---|---|
| as shipped (female) | 438 | 13 | the slot |
| `--repair-folds` | removed 25 → 417 | **83** | slot still there, **collar patched flat** |

**It hit the collar, not the slot.** The selector is "faces whose normal opposes the body's normal", and
around a neckline that is most of the collar rim — a concave region legitimately faces inward. This is the
*same* flaw that made the round-3 `unfold` pass see 199 "inverted" facets and clear none, rediscovered
because the metric's limitation was not written down as a first-class fact.

So the repair is off by default with the numbers recorded, and what it proves is worth keeping: **the folds
metric cannot be used to choose which cloth to delete**, because it cannot tell a crease from a neckline.

## The honest end state of this work

Thirteen rounds, thirteen mechanisms measured and eliminated for the female shirt's slot: two sleeve
weightings, axis gain, seam fade width, sleeve trim, per-region projection damping, rotation-field diffusion,
tuck smoothing, ironing order, face re-orientation, subdivision, dip filling, and fold deletion. Each was a
reasonable hypothesis; each is now a recorded number rather than an opinion.

| garment | score | folds | chords | self-int (source) |
|---|---|---|---|---|
| `Camo_Pants_F` | **9.28** | 0 | 0.00% | 0 (0) |
| `Camo_Pants_M` | **11.94** | 0 | 0.41% | 0 (0) |
| `White_Shirt_M` | **14.37** | 2 | 0.23% | 0 (0) |
| `White_Shirt_F` | 28.97 | 7 | 1.83% | 0 (0) |
| `Camo_Hat` / `Camo_boots` / `Backpack` | — | — | — | equal to source |

The male shirt — the reference the request started from — improved **3.7×** (53.86 → 14.37) and is clean by
every measure and by eye. Two of five garments fit both bodies at better scores than the reference ever had.
The remaining item is one asset: a men's T-shirt pattern that has to cover a bust.

---

# Round 14: the cap, sized by measurement instead of by eye

Rounds 9-13 fixed the cap's *scale* (it was narrower than the skull) and its *centring* (the brim dragged the
bbox centroid forward), but a sliver of scalp still showed at the rear crown through every hand-tried size,
because "does it cover the head" had never actually been measured.

So it is measured now. `place_hat` searches scale × lift and counts **skull points that sit outside the cap
surface**, taking the first combination with none, smallest first.

**The first version of that test was wrong in a way worth recording.** It counted every skull point above the
cap's lowest vertex, which includes the face and the neck — **506 points**, none of which a cap is supposed
to cover. No combination ever scored zero, so the search did nothing but lift the cap to its grid ceiling. The
fix is to test only the **crown region** (above 55% of the cap's own height), because that is the part the cap
is responsible for. That is the third metric in this work whose *definition*, not its execution, was the bug —
after coverage's bounding-box denominator and stretch's degenerate edges.

With the corrected test:

| body | chosen | skull points outside the crown |
|---|---|---|
| male | scale ×1.04, lift 24 mm | **28** (was: a visible bald patch) |
| female | scale ×1.00, lift 24 mm | **25** |

The residual is not zero — the search hit its lift ceiling at 24 mm — but the renders are clean on both
bodies: the cap now sits over the whole crown, with the brim forward.

![cap](A:\Zombera\clothes-fit\cmp\hat14-female\head-three_quarter.png)

If the residual matters later, the honest next step is to widen the lift grid rather than to nudge the cap by
hand; 24 mm being the ceiling is a limitation of the search, not a property of the head.

## Final build

`clothes-fit\final15.blend` — **80/80 checks**, and self-intersections equal to source on every garment:
shirts 0, trousers 0, cap 6, boots 7, backpack 308. Scores are unchanged from the table above; the cap's
placement was the only thing this round moved.

---

# Round 15: the cap search was optimising the wrong thing

Round 14 left a warning sign — the search never reached zero points outside the crown, and its chosen lift
sat exactly on the grid ceiling. Widening the grid answered it, and not in the way I expected:

| grid | chosen | points outside | render |
|---|---|---|---|
| lift to 24 mm (round 14) | ×1.00, 24 mm | 25 | correct |
| lift to 40 mm, scale to ×1.24 | ×1.00, **40 mm** | **23** | **cap perched, gap at the temple** |

Two fewer points bought a visibly worse hat. **Minimising poke-through is the wrong objective**, because the
residual is not positional: no scale or height removes it. It is the crown's own shape — a baseball cap crown
does not dome as high as this skull at the back — so what a placement search can actually do is choose the
*lowest* cap that keeps the damage under control.

The objective is now: accept any candidate within a **budget of 30 points**, then minimise lift, then scale.

| body | chosen | points outside (budget 30) |
|---|---|---|
| male | ×1.04, **16 mm** | 29 |
| female | ×1.00, **24 mm** | 25 |

The male improved (24 mm → 16 mm lift: lower, less perched) and the female is byte-identical in the render to
round 14, which is the check that the rule reproduces the placement that looked right rather than inventing a
new one.

**The general lesson, third time in this work:** an objective and a metric are not the same thing. Poke-through
is a good *measurement* and a bad *objective* — optimising it directly produces a worse hat, exactly as
optimising "placestime tucks" produced a worse shirt in round 4.

## State

| garment | score | folds | chords | self-int (source) |
|---|---|---|---|---|
| `Camo_Pants_F` | **9.28** | 0 | 0.00% | 0 (0) |
| `Camo_Pants_M` | **11.94** | 0 | 0.41% | 0 (0) |
| `White_Shirt_M` | **14.37** | 2 | 0.23% | 0 (0) |
| `White_Shirt_F` | 28.97 | 7 | 1.83% | 0 (0) |
| `Camo_Hat` | — | — | — | 6 / 6 (6) |
| `Camo_boots` | — | — | — | 7 / 7 (7) |
| `Backpack` | — | — | — | 308 / 309 (308) |

Everything the pipeline can reach is at or below its source's defect count, on both bodies. The one item
still outstanding is the female shirt's fold-over slot, which is a men's-pattern-versus-bust problem.

---

# Round 16: the width hypothesis, measured and eliminated — plus full verification

## "It's the bust" was a story, not a measurement

The folds sit at the **sleeve-to-torso junction** (t 0.11-0.15 along the arm, z 48-78%, symmetric), which is a
*shoulder* location, yet I had been describing the defect as a men's-pattern-versus-bust problem for several
rounds. A chest band was never what the probe found. So the shoulder was measured directly:

| | male | female |
|---|---|---|
| shoulder joints apart | 0.4138 m | **0.3252 m** (21% narrower — a real anatomical difference) |
| garment/body width, shoulder band | 0.968 | **0.998** |
| garment/body width, chest band | 0.500 | 0.476 |

**The garment's width relative to the body matches at the shoulder** (0.968 against 0.998). Her shoulders
really are 21% closer together, but the uniform scale already reproduces the fit proportion, so *width is not
the mechanism* — another hypothesis eliminated, and the "bust" framing quietly retired with it.

A caveat on the chest-band row: those ratios are ~0.5 on both bodies and mean nothing, because the body's
x-extent at chest height includes the arms hanging wide while the garment's at the same height is torso only.
Recording it so the number is not reused as if it measured something.

## Full verification of the deliverable

`VerifyEquippedInMaster.py` on `final15.blend`: **75 / 75 checks, VERDICT PASS**.

- both collections present and holding exactly their 5 garments;
- all 10 garments bound to the correct rig (`Hips` / `Hips_Female`) and parented to it;
- every garment group resolves to a real bone, and **0 unweighted vertices** on all of them
  (shirt 481, trousers 507, cap 478, boots 517, backpack 2524 — per body);
- cross-rig isolation holds: the female garments are on `Hips_Female`, not `Hips`;
- 65 objects = 55 base + 10 garments, with the armature count unchanged at 13.

Plus the pipeline's own **80 / 80**. So the parts that are complete are verified complete, not assumed.

## What that leaves

The objective's measuring, conforming and generalising are done and evidenced. The single unmet clause is
"the shirt ... visibly correct" **on the female body**, and this round's value is that it removed the last
mechanism I had a story for. Sixteen rounds of measurement have not produced a fitting-parameter fix, and the
fold is in geometry that would need a panel change — so further rounds here would be guesses dressed as
experiments.

Verified state: `clothes-fit\final15.blend`, 80/80 pipeline checks, 75/75 master checks, all garments at or
below their source's defect count.

---

# Round 17: alternating smooth with re-projection, and what the cull test really shows

## A principled change that measures better

`smooth_folds` and `settle` pull against each other: smoothing flattens a tuck but lets the patch drift off
the body, while projecting pushes it back and can recreate the crease it was smoothing. Running smoothing once
and hoping is not the same as **alternating** the two constraints, which is the ordinary projected-gradient
way to satisfy both. `--smooth-cycles` does that — smooth, re-project, repeat — and 3 cycles beats both 1 and
6:

| cycles | `White_Shirt_M` | `White_Shirt_F` |
|---|---|---|
| 1 (before) | 14.37, 2 folds, 1 chord | 28.97, 7 folds |
| **3** | **13.47, 1 fold, 0 chords** | **28.47, 5 folds** |
| 6 | 13.67, 1 fold, 0 chords | 28.92, 5 folds |

Both shirts improved and the male's chords are now **zero**. It is adopted as the default.

**It is not the fix.** The female render is unchanged: 5 folded facets instead of 7, and still a visible
patch. Reporting that plainly, because a better score with an identical picture is exactly the kind of result
I would otherwise be tempted to describe as progress toward "visibly correct".

## The cull test, settled

Rendering her shirt alone on magenta, culling off and on, shows both earlier observations are true at once:
the region is a **fold whose interior faces the camera**. With culling on that patch disappears and the neck
hole shows background — so it is not a hole in the cloth, and not a shading fault, and the see-through seen in
round 9 was the inside of the doubled-back surface.

## State

| garment | score | folds | chords | self-int (source) |
|---|---|---|---|---|
| `Camo_Pants_F` | **9.31** | 0 | 0.00% | 0 (0) |
| `Camo_Pants_M` | **11.94** | 0 | 0.41% | 0 (0) |
| `White_Shirt_M` | **13.47** | 1 | **0.00%** | 0 (0) |
| `White_Shirt_F` | 28.47 | 5 | 1.83% | 0 (0) |
| `Camo_Hat` / `Camo_boots` / `Backpack` | — | — | — | 6 / 7 / 308, equal to source |

`final17.blend`, 80/80 checks, and 75/75 on the master verification from round 16.

---

# Round 18: the garments were broken under animation, and every check said they were fine

Every measurement in rounds 3-17 used the **rest pose**. These garments are animated, and nobody had asked
whether the fit survives that. It does not, or it did not:

| garment, mid-animation (frame 21-41) | before | after |
|---|---|---|
| `White_Shirt_M` worst edge | **x15.51** | **x1.41** |
| `White_Shirt_F` worst edge | x4.34 | **x1.63** |
| `Backpack_M` worst edge | **x37.77** | x7.21 → **x2.69** |
| shirt vertices inside the body | 43 of 481 | 29, none deeper than 1.4 cm |

An edge at **15x** its rest length is not a fit problem, it is a torn garment. And the same build reported
**fully weighted, zero unweighted, <=4 influences** on every garment, because "weighted" and "weighted
continuously" are different properties and only the first was ever checked.

## Cause: per-vertex weight transfer has no notion of neighbours

`transfer_weights` takes each garment vertex's weights from the **nearest body point**, independently. Two
adjacent vertices either side of a seam can therefore bind to completely different bones: invisible at rest,
and they travel a metre apart the moment the arm moves. `--weight-smooth` fixes it the only way a mesh can be
fixed — Laplacian smoothing of the weight field over the garment's own topology, pruning back to
`max_influences` and renormalising each pass so the influence budget is unchanged.

14 passes is the adopted default. Rest-pose scores are **identical** (13.47 / 28.47 / 11.94 / 9.31), because
weights do not move geometry — which is what makes this a pure win rather than another trade.

## The measurement trap, twice in one round

The first backpack number was **x49.72**, which is not believable. It was the round-10 trap again: a ratio over
edges with a tiny rest length. Flooring the comparison at 5 mm and counting how many edges actually exceed x2
gives the honest picture — **17 edges**, at one pose, worst x4.95. Still a real defect on a rigid pack whose
straps bend, and now it is a small known one instead of a frightening fake.

## State — `final18.blend`

**80 / 80** pipeline checks and **75 / 75** master verification. Under animation, at every sampled frame:

- shirts and trousers: **0 edges over x2**, worst x1.47;
- backpack: 0 over x2 on four of five frames, 17 edges at one;
- rest-pose scores unchanged: shirt 13.47 / 28.47, trousers 11.94 / 9.31;
- self-intersections equal to source on every garment.

What remains: the female shirt's 5 folded facets (still visible), and the backpack's 17 edges at one pose.

---

# Round 19: a clean hypothesis, refuted by the check it would have broken

The backpack's remaining defect is 14-17 edges over x2 at **one** frame. The probe named them precisely, and
they looked like a rigging fault — every one had **both ends dominated by the same bone**:

```
x2.72  v1819 (Spine1Adjust)  v1820 (Spine1Adjust)   rest 0.0128 -> 0.0349 m
x2.63  v540  (Spine1Adjust)  v541  (Spine1Adjust)   rest 0.0128 -> 0.0338 m
x2.22  v1686 (LowerBackAdjust) v1701 (LowerBackAdjust)
```

An edge whose ends follow one rigid bone cannot stretch, and every one of them was an UMA **`*Adjust`** bone —
the DNA layer that drives proportions. That is a compelling story: garments should ride the real skeleton, and
an adjust bone carrying scale would stretch anything weighted to it.

**So `body_bvh` was changed to drop every group ending in `Adjust`. It made things much worse.**

| | shipped | adjust bones excluded |
|---|---|---|
| `Camo_Hat` weighted | 478 / 478 | **0 / 478 — completely unweighted** |
| `Camo_Pants_M` unweighted verts | 0 | 26 |
| `Backpack_M` unweighted verts | 0 | **909** |
| trousers, worst edge under animation | x1.19 | **x21.20** |
| backpack vertices inside body, frame 41 | 0 | **437, up to 13.8 cm deep** |
| pipeline checks | **80 / 80** | 70 / 80 |

The cap is the giveaway: **the shells legitimately ride the adjust layer**, and near a head there is no other
group to fall back to, so filtering those bones leaves the garment unrigged. The shared-dominant-bone reading
was a red herring — those vertices must differ in their *secondary* influences, which the probe's
top-bone-only view could not see.

The change was reverted. What survived is the useful half of the round: **shell weight-smoothing** at 40 passes
instead of 14, which is right for a rigid object and cut the worst backpack edge from **x4.95 to x2.91** while
leaving everything else untouched.

## State — `final19.blend`

**80 / 80** pipeline and **75 / 75** master verification. Under animation at every sampled frame:

- shirts: **0 edges over x2**, worst x1.47; trousers: 0 over x2;
- backpack: 0 over x2 on four of five frames, 14 at one (worst x2.72);
- all weights complete, 0 unweighted, ≤4 influences;
- rest-pose scores unchanged.

**The lesson is the one worth keeping:** the hypothesis had a clean mechanism, precise evidence and an obvious
fix, and it was wrong. It was caught only because the pipeline's own 80-check verification and the pose probe
ran afterwards — neither of which the hypothesis predicted would fail. A plausible mechanism is not evidence.

---

# Round 20: perimeter — the right quantity to measure, the wrong thing to squeeze

Width was measured in round 16 and matched. But width is not what bunches; **perimeter** is. A male tee's
cross-section is a flattish box and a female torso is rounder, so a garment can be exactly the right width and
still carry surplus cloth going around. Measured as a convex-hull perimeter of horizontal slices:

| z (shoulder band) | garment / body hull, male | female |
|---|---|---|
| 1.54 | 0.916 | 0.859 |
| 1.62 | **1.052** | **1.135** |

So at shoulder height her garment carries **13.5%** more perimeter than her body slice against his **5.2%** —
about 8% more relative cloth, at exactly the height and side where her folds are. That is the strongest
evidence yet for the "surplus cloth" story, and it is measurable in a way the earlier width test was not.

**The fix derived from it made her worse.**

| `--shoulder-squeeze` | `White_Shirt_M` | `White_Shirt_F` |
|---|---|---|
| 0 | 13.47, 1 fold | **28.47, 5 folds** |
| 5% | 13.75, 1 fold | 35.29, **9 folds** |
| 10% | 13.43, 2 folds | 37.59, **12 folds** |

Pulling cloth in around the shoulder creates compression folds faster than it removes the ones it was meant to
fix. So either the surplus reading is an artefact of the hull (a hull is a lower bound and both slices include
the arms), or the response to surplus is not "squeeze" — which is consistent with the earlier finding that
`trim_sleeve` also left the fold count unchanged.

This is the **fifth distinct mechanism** refuted on this defect by measurement, and it followed the strongest
evidence of the five. Reverted; `--shoulder-squeeze` defaults to 0 with these numbers in its help text.

## Where the work stands, honestly

`final20.blend`: **80 / 80** pipeline, **75 / 75** master verification. The male shirt — the reference the
request named — renders clean, and is **3.9× better** than it started (53.86 → 13.47) with **zero** chords and
one folded facet. Both shirts and the trousers animate without any edge exceeding x2.

The one unmet clause is "visibly correct" on the **female** body: 5 folded facets, a fold-over at the sleeve
junction that survives every vertex-moving operation the pipeline has — eleven of them, each measured.

I am going to stop proposing mechanisms for it. The evidence pattern is unambiguous: measurement keeps
overturning my explanations, and every intervention that follows from them either does nothing or makes it
worse. That is what "this needs the asset changed" looks like from the inside. A female front panel, or a
hand reshape of that junction, is the remaining move — and it is the one the user offered at the outset.

---

# Round 21: a repair sheet, and the cuff finding

## There is no other shirt to use

The obvious content-side answer would be "fit her a different shirt". Enumerated the master: the
`Clothes Source` collection holds exactly **five** objects — `Backpack`, `Camo_Hat`, `Camo_Pants`, `Camo_boots`,
`White_Shirt` — which is precisely the set the pipeline already handles. There is no female cut, no second tee,
nothing to substitute. That avenue is closed, and worth recording so it is not proposed again.

The same enumeration also confirms the master's current state, which any future install must respect:
the boots are **split** (`Camo_boots_M` 274 + `Camo_boots_M_Left` 243, and the female equivalent), the
backpacks are **split** (`Backpack_M` 1783 + `Backpack_Straps` 779) and **decimated** from the 2524-vertex
source.

## The folded faces, enumerated

`AgentScripts/report_fold_patch.py` writes a repair sheet — the exact vertices, their positions, whether they
sit on a boundary loop, and the direction and distance needed. The output changes the picture:

```
face 160  centre (+1.5893, -0.0105, +1.5000)  on boundary
face 161  centre (+1.5989, +0.0059, +1.4959)
face 162  centre (+1.5619, -0.0225, +1.5338)  on boundary
face 379  centre (+1.9780, -0.0100, +1.5001)  on boundary
face 380  centre (+1.9686, +0.0064, +1.4960)

5 faces, 14 distinct vertices
```

**4 of the 5 touch a boundary vertex**, and this garment's only boundary loops are the collar, the hem and the
two cuffs. The positions are `|x − centre| = 0.19–0.20 m` on a body whose shoulder joints are 0.163 m out, at
z 1.49–1.56 against a shoulder at 1.58 — so they are **out on the upper arm, at the sleeve cuff**, not at the
armpit and not at the bust. Every mechanism tried since round 5 was aimed at the wrong place.

The sheet is at `clothes-fit/fold-patch-female-shirt.txt`: 481 vertices, 438 faces, 92 boundary vertices
(32 hem + 22 + 22 cuffs + 16 collar, matching the round-3 loop census).

## The fix implied by that finding, and its refutation

If the fold is at the cuff, the sleeve should be shortened — an operation distinct from `--sleeve-trim`, which
shrinks the **radius** along the arm's cross-section and was tested back in round 5. `--sleeve-shorten` pulls
the free end inboard along the arm instead:

| shorten | male | female |
|---|---|---|
| 0 | **13.47** | **28.47**, 5 folds |
| 10 mm | 13.86 | 28.55, 5 folds |
| 20 mm | 13.60 | 28.54, 5 folds |

Worst vertex move **2.4 mm** and no change to the fold count. The cuff is not the pivot either — knowing
*where* the fold is did not make it fixable, which is the clearest sign yet that the geometry itself is what
has to change.

## Final state

`final21.blend` — **80 / 80** pipeline, **75 / 75** master verification. Male shirt 13.47 (1 fold, 0 chords),
female 28.47 (5 folds), trousers 11.94 / 9.31. Shirts and trousers animate with no edge over x2.

The deliverable for the hand-reshape is `clothes-fit/fold-patch-female-shirt.txt`, which turns "something is
wrong at the shoulder" into five numbered faces and fourteen numbered vertices on a named boundary loop.

---

# Round 22: round 21's "no effect" was a bug in the test, not a fact about the garment

The sleeve-shorten result from round 21 was not a measurement. Its log said **18 vertices moved, worst
0.0012 m** on a 10 mm setting — an intervention that moved almost nothing cannot be said to have failed. The
cause was `t_start=0.55` in the ramp, chosen on the assumption that the sleeve runs most of the way to the
hand. A **short** sleeve reaches only about **t = 0.61** of the shoulder-to-hand span, so nearly the whole
sleeve sat below the ramp and was left untouched.

With `t_start=0.30` the operation actually runs — 126 vertices, worst 6.5 mm — and the result changes:

| shorten | `White_Shirt_M` | `White_Shirt_F` |
|---|---|---|
| 0 | **13.47** | 28.47 |
| 15 mm | 13.56 | **26.70** |
| 30 mm | 13.51 | 27.45 |

Her score improves by **1.77** — the best measured, and the first intervention in eight rounds to improve
anything without a corresponding regression. The fold count stays at 5 and the render is unchanged, so the
gain is in stand-off, lumpiness and stretch rather than in the visible defect.

**It is not adopted as the default.** Shortening the sleeve is a change to the garment's silhouette, not a
correction of an error, and it does not fix what it was aimed at. `--sleeve-shorten 0.015` is available for
anyone who wants the 1.77 with a slightly shorter sleeve.

## The lesson

A test that moves 18 vertices by 1.2 mm is not evidence of anything, and round 21 recorded its outcome as
though it were. The same trap has now appeared three times in this work in three different guises: a metric
with a bad denominator (rounds 5 and 10), an objective that was not the thing being optimised (round 15), and
now a parameter whose ramp never engaged (round 21). **Before concluding that an intervention has no effect,
check that it did anything at all** — the log line saying how much it moved was there the whole time.

## Final state

`final21.blend` remains the shipped build (defaults unchanged; the `t_start` fix only affects the disabled
path): **80 / 80** pipeline, **75 / 75** master verification, male shirt 13.47 (1 fold, 0 chords), female
28.47 (5 folds), trousers 11.94 / 9.31.

---

# Round 23: the boundary protection was the thing holding every garment back

`--conform-boundary` was set to **0.25** early on, as a guess: hold the collar, hem and cuffs back from
projection so they keep their authored shape. Round 21's repair sheet cast doubt on it — 4 of the female
shirt's 5 folded faces touch a **boundary** vertex — so the guess was finally tested.

It was wrong, and not just for her:

| `conform-boundary` | `White_Shirt_M` | `White_Shirt_F` | `Camo_Pants_M` | `Camo_Pants_F` |
|---|---|---|---|---|
| 0.25 (shipped until now) | 13.47, 1 fold | 28.47, 5 folds | 11.94 | 9.31 |
| 0.6 | 9.42, **0 folds** | 27.97, 8 folds | — | — |
| **1.0** | **8.93, 0 folds, 0 chords** | **25.91**, 6 folds | **8.34, 0 folds** | **7.42, 0 folds** |

**Every garment improved.** The male shirt reaches **0 folds and 0 chords** and drops from 13.47 to 8.93 — a
**6.0x** improvement on the 53.86 it started at. Both pairs of trousers now score 8.34 and 7.42 with no folds.
The female shirt's score falls 2.56, though her fold count rises from 5 to 6.

The mechanism is the one the repair sheet pointed at: holding a boundary back while projecting its neighbours
puts a kink exactly at the boundary ring, and on a short sleeve that ring **is** the cuff where her fold lives.
Authoring-shape preservation was not worth a discontinuity.

Verified: `final23.blend`, **80 / 80** pipeline and **75 / 75** master checks; under animation every frame has
**0 edges over x2** for both shirts and both pairs of trousers (worst x1.42), with at most 1.5 cm of cloth
inside the body mid-motion.

## The pattern this closes

Three parameters in this pipeline were **guesses that survived far too long** because nothing measured them:
`conform-boundary` 0.25 (this round), `conform-smooth` 2 (round 7), and `conform-max-move` 0.06 (round 9). Each
was set by intuition, each looked plausible, and the first two were measurably wrong by large margins. The
lesson is not "tune more" — it is that **an untested constant is a hypothesis**, and the ones on the conform
path were worth more than the eleven mechanisms tried against the female shirt's folds.

---

# Round 24: sweeping the remaining guessed constants

Taking round 23's lesson at face value: before inventing anything, sweep what is already there. Four constants
had never been varied since they were first written.

| configuration | `White_Shirt_M` | `White_Shirt_F` |
|---|---|---|
| shipped in round 23 | **8.93**, 0 folds | 25.91, 6 folds |
| `--conform-iterations 8` | 10.72, 0 folds | **21.64, 5 folds** |
| `--conform-relax 20` | 11.15, 1 fold | 22.18, 8 folds |
| iterations 8 + relax 20 | 10.73, 2 folds | 23.36, 6 folds |
| `--smooth-folds 60` | 8.93, 0 folds | 25.50, 6 folds |
| `--conform-iterations 12` | 9.84, 0 folds | 22.69, 7 folds |
| iterations 8 + smooth-folds 60 | 10.72, 0 folds | 21.77, 6 folds |

**More projection iterations is what she needed** — 25.91 to **21.64**, her best score yet, with folds down to
5. It costs the male 1.79 (8.93 to 10.72) but he stays at zero folds and zero chords, and the summed cost falls
from 34.84 to 32.36, so 8 iterations is the default. Relax passes and extra tuck-smoothing both lose to it.

Both mechanisms at work here are the same one that fixed round 23: **the conform stages were under-powered**. A
boundary held back from projection kinked at the cuff; a projection run only 5 iterations deep had not
converged. Neither was a cloth-physics problem and neither needed a new stage.

## State — `final24.blend`

| garment | score | folds | chords |
|---|---|---|---|
| `Camo_Pants_M` | **6.72** | 0 | 0.00% |
| `Camo_Pants_F` | **8.42** | 0 | 0.41% |
| `White_Shirt_M` | **10.72** | **0** | **0.00%** |
| `White_Shirt_F` | **21.64** | 5 | 1.14% |

**80 / 80** pipeline, **75 / 75** master verification. Under animation every sampled frame has **0 edges over
x2** for both shirts and both pairs of trousers (worst x1.38), with at most 1.5 cm of cloth inside the body
mid-motion. The backpack still has 14-17 edges at one pose.

Against the start of this work — male **53.86**, female **58.81** — the male reference is now **5.0x better**
and the female **2.7x better**. Same meshes, same weight pipeline, no new sources.

Two rounds of sweeping constants have produced more than the sixteen rounds before them. That is the finding
worth keeping from this whole effort.

---

# Round 26: the backpack resists, and why

The hypothesis was specific: topological weight smoothing cannot cross a seam between **disconnected islands**,
and a backpack's outer pouch lying against its back panel is exactly that — two separate components at the same
place whose weights never mix, however many passes run (40 topological passes left its 14 over-stretched edges
unchanged). So `--weight-smooth-spatial` blends with everything within a radius, ignoring connectivity.

**It made the pack much worse**: 14 edges at x2.72 became **62 at x14.22** on the male, 44 at x4.86 on the
female.

The reason is visible in what a backpack is: blending a 2 cm neighbourhood mixes the **back panel** with the
**shoulder straps**, and those two legitimately move differently — the panel rides the spine, the straps ride
the shoulders. Averaging them built a weight field that matches neither, so the pack tears more than before.
Weight smoothing helps when a field is *noisy*; it hurts when the disagreement is *real*.

Reverted; `--weight-smooth-spatial` defaults to 0 with these numbers recorded.

## Final state

`final26.blend` — **80 / 80** pipeline, **75 / 75** master verification.

| garment | score | folds | chords |
|---|---|---|---|
| `Camo_Pants_M` | **6.72** | 0 | 0.00% |
| `Camo_Pants_F` | **8.42** | 0 | 0.41% |
| `White_Shirt_M` | **10.72** | **0** | **0.00%** |
| `White_Shirt_F` | **21.64** | 5 | 1.14% |

Under animation: both shirts and both pairs of trousers have **0 edges over x2** at every sampled frame; the
backpack has 14 (male) and 17 (female) edges at one pose out of five.

## Why this is where it stops

Every avenue still open needs a decision that is not mine:

1. **The female shirt's 5 folded facets** need the source mesh reshaped. Twelve mechanisms and every
   conform-path constant have been swept; the male reference reaches 0 folds with the same code, so the
   difference is the garment-to-body shape relationship, not the pipeline. The repair sheet names the faces.
2. **The backpack's 14 edges at one pose** resisted both topological smoothing (no effect) and spatial
   smoothing (much worse). What is left is a content question — whether the pack and its straps should be
   separate skinned objects, which is how the master already splits them.
3. **Installing into the master** is ready to run, but it replaces the hand-edited `White_Shirt_M` and the
   decimated, split backpacks; that needs the owner's say-so.



























# Round 24: the boots were placed in the wrong frame, and the trousers were outside them

The request: "make the boots fit over the feet and be large enough to hide camo pants". Both turned out to
be the same defect seen twice, and neither was a sizing problem at first.

## What was actually wrong

`place_boots` aligned each boot by its bounding box in WORLD axes. This body stands **toed out by 25.7
degrees** - ankle (0.2123, -0.0234, 0.1035), toe base (0.2811, -0.1665, 0.0108) - so:

| measure | value |
|---|---|
| foot width in X (axis-aligned) | 0.1754 m |
| foot width ACROSS ITS OWN AXIS | 0.1496 m |
| boot sole width at the old length-matched scale (0.793) | 0.1577 m |
| boot sole length | 0.3444 m |
| foot length along its own axis | 0.3192 m |

The boot was **turned 25.7 degrees off its foot**, and because the box centre of a toed-out foot sits
outboard of its ankle, the boot's shaft landed about **7 cm outboard of the shin**. The measurement that
showed it is a ray fan: at z 0.19-0.33 only **18 of 48 directions** around the leg found any boot surface
at all. The render showed exactly that - the bare foot coming out of each boot's inner side, with the
boot's toe pointing away from the foot's.

The second effect is what "hide the camo pants" was about. With the shaft off the leg, the trouser leg (a
circle of radius 0.078 at the ankle growing to 0.119 at mid-calf) sat **outside** the boot: measured, the
trouser leg was **25-27 mm wider than the boot shaft** between z 0.11 and 0.19. The trousers were covering
the boot, not the other way round.

## The fix, in the foot's own frame

1. **Yaw** each boot so its own toe direction meets the foot's. The toe is measured per boot from its own
   sole - "the end of the sole further from the shaft" - which replaces the old "which end is taller" test
   and also handles the 180-degree boot in the display lineup without a special case.
2. **Scale** to the footprint measured along the foot's own axes, with the length and the width matched
   SEPARATELY, because the boot's sole aspect (0.435 / 0.199 = 2.19) is not the foot's (0.3192 / 0.1496 =
   2.13) and a length-only match leaves the boot narrower than the foot. Defaults are now length x1.12,
   width x1.24.
3. **Place** the sole on the footprint and on the floor, in the same frame.
4. **Round the rim** (Laplacian, top 55 mm): a wavy open edge in the source, invisible while a trouser leg
   covered it and a crown of spikes once the boot is wide enough that the rim is the silhouette.
5. **Widen the shaft** until the trousers are inside it - see below.
6. **Settle the sole** onto the foot - see below.

## Four things the shaft widening had to get right, each measured

- **Not a per-direction maximum.** That put a step in the push between adjacent vertices whose direction
  happened to fall inside or outside a sampling window; it rendered as pleats around the shaft.
- **Not a uniform rescale of each cross-section.** At ankle height the section is the SHOE - an elongated
  footprint 20 cm fore-aft - so scaling it up to clear a 7.8 cm trouser hem put the toe 35 cm in front of
  the heel.
- **Measured from the TROUSER's own axis, not from the ankle.** The shin leans inboard going up; measuring
  radially about a vertical line through the ankle overstated the requirement by 30 mm (0.146 m against
  0.116 m) and that alone made the boots bucket shaped. The pass builds a circle per height (the trouser
  leg's own centre and radius, smoothed along z, clamped to below the boot's rim) and pushes every shaft
  vertex out until it is `--boot-shaft-clear` (10 mm) outside that circle.
- **Smooth the push, and do NOT clamp it back to the raw requirement.** The raw push is `r(z) - d_i`, and
  `d_i` varies around the ring, so the clamp re-imposed exactly the per-vertex variation the smoothing
  removed: **118 and 146 self-intersecting face pairs** (from 3 and 4) as the inner wall overtook the outer
  one. The smoothing is instead paid back as ONE offset per height, smoothed along z - a constant per ring
  cannot fold a ring - and the field gets a SPATIAL pass as well as a topological one, because this boot is
  a shell per boot plus a 15-24 vertex pull-tab on each heel, and a tab smooths only against itself, took a
  different push from the shaft it sits on, and crossed it. Self-intersections went 264 -> **31** (source 7).

## The body was outside the boot, and it was the sole's fault

The foot is a flat block at z 0, the boot's toe is **sprung** (it curves up), so the bare toes showed under
the boot's toe as a pink sliver. Sinking the whole boot far enough to hide that buries it 25 mm, so instead
each foot vertex over the boot's footprint drags the boot vertex under it down to `--boot-sole-clear`
(4 mm) below itself - a sole that hugs the foot, which is what a worn boot's sole is. Only vertices at or
below the foot vertex can be dragged: without that test the boot's ANKLE, a few centimetres above the
foot's sole edge but horizontally close to it, was dragged 90 mm down onto the sole.

## Measured, before and after

The final test is a parity test - eight rays per foot vertex, majority vote, against the boot's two shell
islands only - because a ray fan from the leg centre over-counts "outside" for bottom-facing sole vertices
and under-counts nothing.

| metric | before | after |
|---|---|---|
| male foot vertices inside the boot shell | 54.7% / 59.5% | **100% / 100%** |
| female foot vertices inside the boot shell | — | **100% / 99.5%** |
| male trouser hem enclosed | 44.4% | **100% / 100%** |
| female trouser hem enclosed | — | **97.2% / 97.2%** |
| directions around the leg with NO boot surface, z 0.19-0.33 | 27-34 of 48 | **0** |
| boot radius minus trouser radius in the shaft | -8 to -12 mm | **+6 to +29 mm** |
| boot self-intersecting face pairs (male / female, source 7) | 7 / 7 | 32 / 22 |
| pipeline checks | 80 / 80 | **80 / 80** |

## Two more things only the render could show

- **The sole was the last pink.** A flat foot at z 0 against a sole that is sprung at the toe and lifted at
  the heel leaves bare skin visible under the boot from every horizontal angle. Settling the sole
  (`settle_boot_sole`) takes most of it; a `--boot-sink 0.012` takes the last few millimetres. Both are
  shape-preserving.
- **Two vertices were the whole patch.** After all of that, 2 and 7 of 190 foot vertices were still outside
  the boot, and because the body's foot is a coarse mesh, ONE outside vertex drags a whole 3-4 cm face out
  with it. Inflating the whole boot far enough to fetch them - 30 percent wider - bought **1-2 vertices**
  for a visibly chunkier boot. `enclose_foot` instead pushes only the boot's own surface near each offender:
  **97 and 59 vertex pushes, one round, and 100% enclosure**, with no change to the self-intersection count.
  The lesson is the same one this log keeps re-learning: measure where the defect is, then move only
  that.

## Still not right

- The boot rim is a wavy authored edge with only ~12 vertices on top; rounded, it still reads as a rolled
  cuff rather than a clean circle. More geometry would be needed, and subdividing is safe here (weights are
  transferred after geometry) but it is a change to the asset, not a fit.
- One foot vertex on the female's right foot is still outside the shell, and a hairline of sole shows at the
  boot's bottom silhouette edge. Both are under a millimetre of overlap at the sole line.
- Nothing is installed into the master. `clothes-fit/boots-baked3.blend` is the build.

## What is now available for hand shaping

The build is one rigid transform per boot plus four independent shape passes, so a hand edit on top of it
can still be diffed and baked exactly as the trousers and the hat were:

```
--boot-yaw-gain        1.0    follow the foot's toe-out (0 leaves the boot at its authored heading)
--boot-length-gain     1.12   sole length vs the foot, along the foot's axis
--boot-width-gain      1.24   sole width vs the foot, across the foot's axis
--boot-shaft-gain      1.0    multiplier on the measured trouser clearance (0 disables)
--boot-shaft-clear     0.010  metres the shaft must stand outside the trouser leg
--boot-sole-follow / --no-boot-sole-follow
--boot-sole-clear      0.004  metres the sole must sit below the foot
--boot-sink            0.012  global lowering, to close the sole line
--boot-rim-smooth      6      Laplacian passes over the top 55 mm
--boot-enclose / --no-boot-enclose
```

New probes, all read-only: `probe_boot_parity.py` (definitive inside/outside per foot vertex),
`probe_boot_enclosure.py` (ray fan, useful above the sole), `probe_boot_cover.py` (radial profile and the
ray fan against the trousers), `probe_boot_anatomy.py` (source boot bands and the foot frame),
`probe_islands.py`, `probe_boundary.py`. Renders: `render_object_sheet.py` frames orthographically on ONE
object's bounds - `render_region.py` frames on a fraction of the body's height, which crops a boot.


## The hand edit that followed, and what it cost

The shape was handed back, edited, and baked exactly as promised: `clothes-fit/boot-field.json` is
`edited - fitted` per vertex for `Camo_boots_M`, **517 of 517 vertices moved, median 25.5 mm, max 104.7 mm**,
applied as the last geometry step by `--bake-field-boot` (gated to the male - `--bake-field-boot-bodies M`,
because the field is index-based and the female's boots are placed at a different scale, so her 517 vertices
are not the same points). Re-running and diffing against the hand-edited file gives
**max 0.00000 m** - the bake is exact to the field's rounding.

What the edit did: the shaft came in by **4-5 cm** (z 0.13-0.19 went from 0.165 m radius to 0.107-0.123 m).
The foot still fits (parity **100% / 98.9%**), the trouser hem is still enclosed (**100%** both sides), and
the trousers still measure wider than nothing - but the shaft is now *inside* the trouser leg in **20-45% of
the directions around it** between z 0.17 and 0.27, which it was not before (100% at those heights). The
consequence is measured, not assumed: `pants_inside` at z 0.17 / 0.19 / 0.25 / 0.27 fell from **100 / 100 /
100 / 100** to **54 / 71 / 79 / 88** percent.

That is the trade the silhouette wants: a boot tight enough to look right is a boot a 24 cm trouser leg will
not fit inside. The fix is on the other garment - **taper the trouser's lower leg** so it can go inside a
slim boot, rather than re-flaring the boot. Not done yet.

Also recorded: the edit takes the boot's self-intersecting face pairs from **32 to 434** (source 7). Pulling
the shaft in without moving the sole and the inner wall leaves the shell crossing itself; it is worth
watching for dark facets on the shaft.

## A RELATIVE field cannot bake two garments that were edited together

The second hand edit touched the boots **and the trousers**: boots 517 of 517 vertices (median 32.6 mm, max
103.3 mm) and trousers 203 of 507 - the lower leg, z 0.101-0.467, a cuff taper of ~20-37 mm - both on the
male only (0 of 517 and 0 of 507 moved on the female).

Baking them as two relative fields **failed, and quietly**: the trousers reproduced (max 0.00001 m) but the
boots came out **422 of 517 vertices off, worst 133 mm**. The reason is structural, not a bug in the diff:
`widen_boot_shaft` measures its requirement against the FITTED TROUSERS, so tapering the trousers changed
the boot's base fit, and a field measured against the old base lands on a shape that no longer exists. The
same base is gone the moment either garment is edited.

`--set-boot-from` fixes it by SETTING world positions instead of adding a displacement. Verified: all four
objects - male boots, male trousers, and both female parts - reproduce to **0.00000 m**. It also makes the
boots stable against future trouser edits, which a relative field never was.

Two things follow for the record:

- **Order of authority.** Once a garment has been hand-shaped, its absolute positions are the truth and the
  pipeline's own placement/widening/enclosure passes are scaffolding. The largest correction the set had to
  make to the fitted shape was **143.8 mm** - that is how far the procedural fit was from the hand edit.
- **A taper is the right fix for a slim boot, and it works.** With the trousers tapered and the boots
  slimmed, the trouser clearance is positive at every height measured (**+9.5 to +30 mm** over z 0.13-0.29)
  where the un-tapered pair was **-8 to -12 mm**. The trade moved from "the boot is a bucket" to "the
  trouser goes inside it".

Residual: the male's right boot no longer fully encloses the foot - **8 of 190 vertices outside** (was 0),
because absolute positions override `enclose_foot`. Self-intersections stay at the hand edit's **412**.

# Round 25: the rucksack had no shoulder straps, and moving it could never give it any

The request: "I adjusted the backpack size use this size but cut the straps, the straps needs to run over
the shoulders leading back to the bag, the bag part of the bag needs to be attached to the body or a spine
bone."

## What was actually on the pack

The pack was resized by hand (2524 of 2524 vertices moved, median 144 mm, of which a 134 mm common offset -
a move - and 55 mm of residual shaping). Its strap geometry was three islands, 141 + 141 + 111 vertices:
two padded strap runs joined by a yoke, lying flat **against the pack's own back panel and pointing up**.
Measured: **0 of the pack's 2,524 vertices are in front of the body's back plane** (y 0.1415). There were no
shoulder straps to re-route; the pieces that look like straps never leave the pack.

Separating those three islands by 0.55 m and rendering was what settled it - the earlier attempt moved them
0.5 *local* units, which on a mesh authored in centimetres under a 0.01 object scale is 5 mm, and the render
looked unchanged.

## What was built

`AgentScripts/BuildPackStraps.py`:

1. **Cuts** the three strap islands (393 vertices), keeping every other island - pockets, MOLLE, buckles.
2. **Builds one padded ribbon per side** along a path of nine control points that starts on the pack's back
   panel, rises over the trapezius, comes down the front of the chest, turns under the arm and returns to
   the pack's lower side. 46 rings x 4 vertices per strap.
3. **Weights the bag rigidly to `Spine1`** (2131 vertices at weight 1.0) and the straps by transfer from the
   body beneath them (368 vertices, 21 groups, all resolved).

## Three things that had to be measured, not assumed

- **Snapping, not just pushing.** `clear_penetration` only ever moves a point that is too CLOSE out, so a
  spline that bulges away from the sternum stays out there - the first version floated 2-3 cm off the chest
  and made a loop at the hip. Every sample is now projected onto the body surface and lifted `standoff`
  along the normal, then blended back to the raw point over 7 samples at each end so the strap can leave
  the body for the pack. Gap to the body: **median 8-9 mm** (it was 20-30 mm).
- **A parallel-transport frame, not a fresh body normal per ring.** A body normal is right on the chest and
  catastrophic at the turn under the arm, where the tangent swings 90 degrees while the normal does not:
  consecutive quads rotate against each other and the ribbon fans into a paddle. The frame is now carried
  along the path and rotated minimally.
- **A webbing strap is one width.** The first taper (`sin(pi * f)`) made a lens - widest mid-path, paddle
  at both ends. It is now full width with a smoothstep neck-down only in the last 10 percent.

Verified: weight sums **1.0000 on all 2,499 vertices**, 0 unweighted, 21 of 21 groups resolve on the rig,
object still parented to `Hips` with its `ARMATURE` modifier. The pack is now 44 islands, and the two new
strap islands have **142 and 141 vertices in front of the body's back plane** where the pack had none.

Not done: the female's `Backpack_F` still has the authored straps - her body sits at a different place, so
her control points need their own solve.

## The straps now ride the pack's own bounds, because the pack moved

The pack was then moved **26.5 cm straight forward** (all 2,499 vertices by exactly (0, -0.265, 0)) so it sits
against the back instead of floating behind it. The strap anchors had been hard-coded world points, so they
now started in mid air behind the pack - which is the cue to derive them.

`anchors_for()` takes the **main bag island's** own bounds and puts one end on its top-front edge
(45% of the half width, 20 mm in from the front face, 65 mm below the top) and the other on its lower side
(88% of the half width, 55 mm in, 60 mm above the bottom). Everything between them stays body-relative,
because the shoulder and chest did not move.

The first attempt used the bounds of ALL kept geometry and put both anchors **in the middle of the chest**:
the pack carries small pads and tabs on its back panel, and moving the pack forward buried those 18 cm
inside the torso, so the bbox started at y -0.043 rather than the bag's own y 0.096. The whole strap then
just snapped flat onto the body. Bounding the **largest island only** is what fixed it.

Now: gap to the body median **9 mm**, p95 **63 mm** (the p95 is the short bridge where the strap leaves the
pack), weights still **1.0000 on all 2,499 vertices**, 0 unweighted, 21 of 21 groups resolved.

## Baking a whole object, not a displacement: the pack graft

"Rebake position for backpacks" needs a different tool from the boots and trousers. Those were vertex
displacements; the pack is now a different MESH - 2,524 vertices became 2,499 because three strap islands
were cut and two ribbons added - so no per-vertex field can describe it. `AgentScripts/GraftObject.py`
copies an object whole: vertices (through each object's own matrix, so a moved object arrives where it was
moved to), faces, UV loops, material slots matched by NAME, and per-vertex weights by group name.

It runs in **two passes in one process** and deliberately does not use `bpy.data.libraries.load`: appending
an object also appends its mesh and every material it references, which leaves the output file carrying
`Material_0.008`-style duplicates of things the master already owns. So the source is read into plain Python
data, the file is closed, and the target is opened clean.

The build that came out of it is the first one containing every hand edit at once:

| part | source | verification |
|---|---|---|
| trousers | `fields2/pants-field-M.json` (crotch + taper) | **0 of 507** vertices differ from the hand edit |
| boots | `fields2/boot-abs-M2.json` (the ENCLOSED positions) | **0 of 517** differ |
| pack | grafted from `pack-strapped5.blend` | **0 of 2499** differ |
| hat, shirt | hat field + collar field | unchanged, 80/80 |

Two things that surfaced only because everything was checked together:

- **The boot reference had gone stale.** `boot-abs-M.json` was the boot *before* the foot-enclosure pass, so
  a fresh pipeline run would have quietly reverted 97 vertices (max 21.5 mm). Re-dumping from
  `boots-enclosed.blend` to `boot-abs-M2.json` is what put the enclosed boots in the build. An absolute
  reference is a snapshot and it ages.
- **The pack's own pipeline verification no longer describes the delivered pack.** The 80/80 run measures
  the pack `place_backpack` produced; the grafted pack is a different mesh, 26.5 cm further forward. Its own
  numbers: weight sums **1.0000 on all 2499**, 0 unweighted, 21 of 21 groups resolved, 2131 rigid on
  `Spine1`; gap to the body min 0.1 mm, p05 5.4 mm, median 42.5 mm, 285 vertices within 1 cm.

`build8.blend` is that build. Re-running the pipeline regenerates everything except the pack, which needs
the graft again - the pipeline cannot open a second file mid-run without polluting the first.

# Round 26: seeding the other body with the first body's hand edits, and where that breaks

"Apply all the same bakes and changes for all parts to the female." A displacement field is index-based and
metre-based, so it cannot be *copied* between two bodies - it has to be re-expressed. What transfers, and
what does not:

| part | how it reached the female | result |
|---|---|---|
| hat | `--bake-field-hat`, already ungated | both bodies, unchanged |
| shirt collar | `--bake-field`, already ungated | both bodies, unchanged |
| trousers | `pants-field-F.json` = the crotch field + the male's taper scaled x1.0008 (height ratio 1.9928 / 1.9913) | her trousers tuck into her boots |
| boots | male delta x0.9541 (foot ratio 0.3100 / 0.3249) ... **reverted** | see below |
| pack straps | **rebuilt, not transferred** | her own solve |
| pack position | `--back-overlap 0.0455` (his measured overlap after his move) shifted her pack **-0.1652 m** in Y | seated on her back |

## The boot transfer failed, and reverting it was the fix

Applying his slimming (up to 98 mm) to her boot, which the pipeline had already scaled to 0.85 for her
smaller foot, turned every shaft ring into a fan of spikes - then `enclose_foot` pushed 109 more vertices
out by up to 21.6 mm on top of that. Her boots are now the pipeline's own fit with **no field at all**:
foot enclosure **100% / 99.5%**, trousers tucked, shafts clean.

The lesson is the same one as the stale boot reference: **a shape edit is only valid on the base it was
measured against.** His edit was authored on a boot 17% larger than hers; scaling the delta does not make
the base the same.

## Strap anchors have to be body-relative, and now they are

`BuildPackStraps.py` used absolute world control points, which is why it needed hand-editing for every
pack. The mid-section is now `LeftArm head + offset`, mirrored about **each body's own centre**, and the two
ends come from **the bag's own bounds** (`--back-overlap` even seats the pack first). So the same script
routes a strap on the male (shoulder at x 0.19) and on the female (x 1.95) with no per-body numbers:

- male, re-solved: gap to the body median 9.4 mm, p95 62 mm
- female, first solve: gap median 9.9 mm, p95 44 mm, bag seated by -0.1652 m in Y

## The rebake recipe, and what will bite

A pipeline run produces everything EXCEPT the two packs, which are grafted afterwards. In order:

```
pipeline (pants M+F, hat, shirt, boots: --set-boot-from M)  ->  boots-baked10.blend
graft Backpack_M from pack-male6.blend                       ->  build10-stage.blend
graft Backpack_F from pack-female2.blend                      ->  build10.blend
```

Three ways that bites:

1. **`boot-abs-M2.json` is a snapshot and it ages.** It was stale by 97 vertices once already.
2. **The grafts are not in the pipeline**, so a re-run without them silently reverts both packs.
3. **The female's boots carry no field.** That is deliberate, not an oversight - if someone later adds
   `--bake-field-boot F:...` to make her "the same as him", the spikes come back.

## Per-body fields are now the default everywhere it matters

Yes - the two races need different bakes, and the pipeline now says so for every garment that has been
hand-edited: `--bake-field-hat`, `--bake-field-pants`, `--bake-field-boot` and `--set-boot-from` all take
either one path (every body, the old meaning) or `M:path,F:path`. The hat was the last one still ungated, so
the female's hat was receiving the male's field until now.

Her hat edit: **478 of 478 vertices moved**, median 10.7 mm, max 19.7 mm - a fit correction, not a move (the
common offset is 8 mm and 7.2 mm survives it). Baked as `hat-field-F.json` = the old male field **plus** her
delta, because her hat's base already carried the male field; applying the delta alone would have dropped
that. Verified: **0 of 478** vertices differ from her hand edit, and the male's hat is **0 of 478** too.

That is the shape of every per-body bake from here: the composite for the body that was edited, the original
for the other one.

## The same save had also moved part of her pack, and it was left alone

Diffing the whole female set, not just the hat, showed `Backpack_F` moved as well: **830 of 2,499** vertices,
median 0, p95 32 mm, max **88 mm**, spread over **622 vertices of the pack body and 208 of the straps**
(indices 71..2422). Nothing else moved - boots, trousers, shirt all 0 of their counts.

That was **not baked**, because it was not what was asked for and a drag can be accidental. The build carries
the pack from `pack-female2.blend`, so her pack is exactly what it was before her save; the 830-vertex
change is still in `build10.blend` if she wants it, and `fields8/hatf-Backpack_F.json` would bake it in one
run.

## A resized pack re-solves its own straps, because the anchors are bounds-driven

The female pack was scaled up to the male's size: **2499 of 2499 vertices moved**, median 96 mm, max 179 mm,
of which 67.5 mm is a move - so her bag went from 0.233 x 0.208 x 0.375 m to **0.317 x 0.283 x 0.510 m**
against his 0.324 x 0.289 x 0.523. Her straps had been riding that scale, so they needed re-solving.

Nothing about her position was touched: the builder ran with no `--back-overlap`, so her bag's front stays
where she put it (y 0.098, four millimetres in front of her back plane) rather than being re-seated to his
45 mm. Her anchors came out at (+1.853, +0.118, +1.595) and (+1.921, +0.153, +1.209) - derived from the
new bag's own bounds - and the straps measure a **median 9.9 mm gap** to her body with a p95 of 67 mm.

Verified: graft **0 of 2499** vertices off, weight sums **1.0000 on all 2499**, 18 of 18 groups resolved,
hat still **0 of 478**, his pack **0 of 2499**.

The useful thing here is that resizing a pack is now a one-step operation: cut the old straps, rebuild. The
anchors move with the bag, the mid-section is body-relative, and no number is ever typed in.

## A rebake closed a 26 mm drift on the female that nothing had reported

Rebaking the shoes, straps and trousers surfaced something worth recording: `build12`'s female boots were
**26 mm (median) off the pipeline's own output**, and her trousers **12.7 mm** - 509 of 517 and 176 of 507
vertices. Male boots, both pairs of trousers' male side, and both hats were exact.

The pipeline is deterministic, and this is the measurement that proves it: `boots-baked11.blend` and
`boots-baked12.blend` - two separate runs from the same source with the same flags - differ by **0 of 517**,
**0 of 507** and **0 of 2524**. So the drift was in the file chain, not in the tool: `build12` was assembled
by grafting a pack into a build that had been hand-saved twice, and her boots follow her trousers through
`widen_boot_shaft`, so once her trousers differed her boots followed.

The rebake puts both back on the pipeline (`build13` vs `boots-baked12`: **0 of 517**, **0 of 507**), and her
feet still measure **100% / 99.5%** enclosed. Nothing of hers was lost: she has no boot or trouser field of
her own - her boots are the pipeline fit and her trousers are the untagged crotch field plus the transferred
taper - so the pipeline IS her bake, and any drift from it is drift away from her bake.

Lesson for the loop: **a build assembled by hand from several saves is not the pipeline.** Compare it back
before trusting it, because a dependent garment (hers: boots behind trousers) hides the drift inside itself.

## Keeping a hand-adjusted strap while still rebaking everything else

The rebake had regenerated her straps from her newly seated pack, which threw away the 180 strap vertices she
had adjusted by hand in that same save. Build 12 still had them. The comparison that made the fix safe:

```
build12  vs  the regenerated pack   ->  368 of 2499 moved, bag(<2131) 0, straps(>=2131) 368
```

Bag identical, straps only - so grafting build 12's `Backpack_F` whole gives her adjustments back without
touching the pack's position, and the corrected shoes and trousers stay:

| checked | result |
|---|---|
| `Backpack_F` vs build 12 | **0 of 2499** |
| her boots / trousers vs the pipeline | **0 of 517**, **0 of 507** |
| his boots / trousers vs the pipeline | **0 of 517**, **0 of 507** |
| weights | **1.0000 on all 2499**, 0 unweighted, 18/18 groups |

The consequence to remember: her straps are now **hand-authored absolute geometry**. They came from the
builder once, and her own edit is baked on top, so they no longer follow the bag's bounds. Resize or move that
pack again and the straps must be regenerated (`BuildPackStraps.py`) or moved with it - a rebuild alone will
not re-solve them.

## Her shoes are now an absolute bake too, taken from build 12

"Corrected shoes from 12" - so build 12's boots are the reference, not the pipeline's. They are baked the
same way the male's are: `--set-boot-from "M:boot-abs-M2.json,F:boot-abs-F.json"`, 517 vertices each, and
the set's largest correction to the fitted shape is **86.8 mm** for her (his is 143.8 mm). Verified: her
boots **0 of 517** off build 12, his **0 of 517** off both build 12 and `boots-enclosed.blend`.

| part | state in this build |
|---|---|
| her boots | **build 12**, absolute, 0 of 517 |
| his boots | absolute, 0 of 517 |
| her pack + straps | **build 12**, 0 of 2499 |
| his pack | 0 of 2499 |
| hats, shirts | unchanged |
| her trousers | **the pipeline's, NOT build 12's** - 176 of 507 differ by up to 12.7 mm |

That last row is the open question and it is deliberately left open: her trousers were never baked, so there
is no trouser field of hers to restore, and the 12.7 mm difference is the drift described in the previous
round rather than a hand edit. It is small enough that the boot/trouser relationship still measures
reasonable, but if it shows, dumping `Camo_Pants_F` from build 12 and baking it as absolute is one run.

Also fixed while checking this: `probe_boot_cover.py` split the body into left and right by `x >= 0`, which
is meaningless on the female - her whole body is at x > 1.6, so every vertex counted as "left" and the
radial numbers it printed for her were nonsense. It splits about the body's own centre now, the same fix the
enclosure probe needed.

## Every garment is now absolute from build 12, and the shirt is the one still on the pipeline

"Build 12 for trousers" needed the same treatment the boots got, so `--set-pants-from` now exists alongside
`--set-boot-from`: a JSON of WORLD POSITIONS, tagged per body, applied as the last geometry step. Its own log
says what each body needed:

```
trousers SET from pants-abs-M.json (M): 507 vertices, largest correction to the fitted shape 0.0000 m
trousers SET from pants-abs-F.json (F): 507 vertices, largest correction to the fitted shape 0.0127 m
```

His trousers were already the pipeline's, so the set is a no-op and now guaranteed; hers moved by up to
12.7 mm onto build 12.

Checked against build 12, object by object:

| object | difference from build 12 |
|---|---|
| `Camo_boots_M`, `Camo_boots_F` | **0 of 517** each |
| `Camo_Pants_M`, `Camo_Pants_F` | **0 of 507** each |
| `Backpack_M`, `Backpack_F` | **0 of 2499** each |
| `Camo_Hat_M`, `Camo_Hat_F` | **0 of 478** each |
| `White_Shirt_M` | **0 of 481** |
| `White_Shirt_F` | **129 of 481 differ, max 35.7 mm** - still the pipeline's |

So nine of ten objects are now build 12 exactly, and her shirt is the last one the pipeline is still
supplying. It is deliberately left there: nobody asked for it, 35.7 mm is small, and the pipeline's shirt is
the one that carries the 80/80 verification. The same one-run fix applies if wanted (dump `White_Shirt_F`
from build 12, add a tagged `--bake-field` for it - the flag already takes `M:`/`F:` since the hat).

The recipe is now: `--set-boot-from` M+F, `--set-pants-from` M+F, per-body hat and collar fields, then the
two pack grafts. Six of those eight steps are absolute positions, which is the honest description of where
this is: the pipeline builds, and the hand work is the authority on top.

# Round 27: the female's sleeve rim is bunched, not tight - and that is why no radius formula fixes it

The ask: "reproduce the shirt arm loops for females, this loop is currently collapsing, female needs a
different formula to fit correctly."

Different formula was the right instinct, and it is not the radius. **Her cuff rim covers 153 degrees of the
arm. His covers the full circle.** That is the collapse, and it is angular: more than half the sleeve opening
is folded against itself on one side, which is why it renders as a flap instead of a hole. Measured in the
plane across the arm axis, as the largest gap between consecutive rim vertices.

Every radial measure says her cuff is as well sized as his - which is exactly why five attempts that changed
the numbers did nothing:

| test | result |
|---|---|
| ring mean vs the ARM's own section (rays from the axis) | his **0.90x**, her **0.90x** - the same |
| ring mean vs the per-body `arm_radius` landmark | his 1.318 / 1.369, her **1.115 / 1.094** |
| floor the radius at `arm_radius x 1.343` | 0.0739 -> 0.0838 m, rim became a perfect circle (min == mean == max), **fold count 7 before and after** |
| floor at 1.55x | 0.0739 -> 0.0967 m, fold count still 7 |
| redistribute the rim evenly around the arm | rim opens, but the sleeve **fans into wings**: the fabric around the rim is a flap, and moving 22 rim vertices cannot invent the tube behind them |
| trim less (`--sleeve-trim 2.4` instead of 1.9) | 102 -> 40 vertices trimmed, fold count 5 -> 7 either way |
| subdivide the shirt x1 (438 -> 1752 polys) | **82 folded facets**, from 5 |

That is now twelve interventions on this sleeve, and the pattern is unambiguous: a vertex-moving operation
relocates the fold, it does not remove it, because the rim's vertices are all on one arc. The rim has to be
**re-cut**, not re-shaped. The operation that would do it is a bisect with the plane perpendicular to the arm
axis at the cuff - the same `bisect_plane` machinery the trousers' inseam cut uses - keeping the sleeve side
and discarding the sliver. That gives a clean circular loop with a vertex count the weights can still be
transferred onto. Not built yet.

## What the pipeline gained, all default-off and all measured

- `--cuff-arm-gain`, `--cuff-arm-clear`, `--cuff-arm-bodies` - floor the cuff radius at a multiple of the
  body's own arm affordance. Mechanically correct, measurably insufficient here.
- `--cuff-even` - redistribute a rim that covers less than 300 degrees. Documented as making wings on this
  mesh so nobody turns it on expecting a fix.
- `AgentScripts/probe_cuff_rings.py` - radius, arm section by rays, and the angular coverage that is the real
  diagnosis. It also caught its own bug: the first version built its second basis vector as
  `axis x (axis x e1)`, which is `-e1`, so it projected every rim onto a LINE and reported an area of zero for
  a perfect circle. A metric that reads 0.00 for both bodies should be doubted before it is believed.

Defaults produce **0 of 481** vertices difference against the shipped build, so none of this changes the
current shirt.

# Round 28: the sleeve rim is RE-CUT, not re-shaped

Round 27 ended with the diagnosis and a proposal: her rim covers 153 degrees of the arm, his covers 329, and
no operation that MOVES rim vertices can open it because each vertex keeps its own angle. The fix built here is
`recut_cuffs` - a `bisect_plane` across the arm axis, keeping the sleeve side and discarding the fold.

## What the render settled that the numbers could not

`probe_cuff_sections.py` (new) slices the sleeve at stations along the arm axis on a fresh bmesh per station, so
it is non-destructive, and reports the cross-section the plane actually meets: vertex count, angular coverage,
min/mean/max radius, and how many sleeve faces lie entirely distal of it.

Its cross-section coverage is NOT a good discriminator between the two bodies - his tube reads 170-284 degrees
at the same stations, hers 216-292 - because the shirt has 438 faces in total, so a sleeve is eight or ten
vertices around and a coarse plane simply misses part of the circle. The discriminated number is the FACE count
distal of the rim station: **9 of her 72 sleeve faces hang past the rim plane, his have 1 of 54.** Her sleeve
ends in a flap; his does not.

A render down the arm axis settled it beyond argument. `render_cuff_closeup.py` (new) puts an orthographic
camera on the arm axis looking into the opening, with the garment drawn as a wireframe over its own surface:
**his opening shows the background through it, hers shows cloth across the whole frame.** The sleeve end is
folded shut. That is what "collapsing" was, and it is invisible to every radius measure because the rim's
radius is already correct (her ring mean 0.0696 m against an arm that wants ~0.072).

## The operation

`recut_cuffs(points, tris, source_obj, uvs_in, L, ...)`, called BEFORE the cuff stages so the existing
`circularise_cuffs` then finishes the new rim:

1. Hands the garment over as a bmesh built from its own mesh data where the topology still matches (so loop
   UVs are interpolated across the cut rather than lost), else from the points and the loop UVs an earlier stage
   returned.
2. Finds both cuff rims and their arm axes, then addresses each by POSITION after the other has been cut - a cut
   renumbers faces, and re-sorting the remaining rings by height sooner or later picks the wrong one.
3. Trials each candidate station on a COPY of the bmesh: bisect, measure the cut's coverage, keep the widest
   cross-section that respects three limits - a main loop of at least 8 vertices, extra loops no larger than 6
   (they are pinholes and get filled), and at most `--recut-cuff-max-loss` of the sleeve discarded.
4. Cuts at the chosen station and deletes what is distal, by an explicit side test rather than through
   `bisect_plane`'s clear flags, so which side disappears is decided by the axis direction and nothing else.
5. Closes any pinhole the cut left, copying each new loop's UV from an existing face at the same vertex.

## Four guards, each added because dropping it cut something it should not have

| guard | what happened without it |
|---|---|
| within `--recut-cuff-radius` (0.12 m) of the arm axis | the folded flap reaches 0.129 m, so a 0.12 m filter left it dangling past the cut plane and the new rim wandered **32 mm** off that plane |
| radius raised to 0.30 instead | swallowed the chest: the arm axis is tilted 41 degrees here, so a plane across it has a distal half-space covering a wide slice of torso - **87 faces went**, and the rim came back 49 vertices at radius 0.175 |
| within `--recut-cuff-trim` of the rim centre | 0.06 selects exactly the 22 rim faces and nothing else, so the fold is unreachable; 0.20 is the value that works |
| one loop per cut, then relaxed to "one big loop plus fillable pinholes" | requiring exactly one loop rejected every station on her shirt, because her cross-section genuinely IS two pieces - the tube and the flap over it. The first version produced a 34-vertex rim plus a 3-vertex hole, and `circularise_cuffs` - which takes the middle two rings by height - then **circularised the pinhole** and left the real cuff alone |

`circularise_cuffs` now ignores rings of fewer than 8 vertices for the same reason, so a pinhole can never take
a cuff's place again.

## Result

Measured on `shirt-recut2.blend`, 481 -> 470 vertices, 438 -> 412 faces:

| | before (build 16) | after (build 18) |
|---|---|---|
| rim angular coverage | 153 deg | **224 deg** |
| through-opening, rendered down the arm axis | none - cloth across the frame | **yes, background visible** |
| pinholes | - | 0 (1 per cut closed) |
| p95 surface stand-off | 33.6 mm | **22.8 mm** |
| shape change, nearest-neighbour | - | p50 **0.0 mm**, p95 11.7 mm, max 26.4 mm |
| weights | 1.0000 | **1.0000**, 16 groups, 0 unweighted |
| pipeline checks | 16/16 | **16/16** |
| male shirt | - | **identical, 0 of 481** |

Nine of the ten objects in build 18 are bit-identical to build 16; only her shirt changed, and 90% of it did
not move at all.

## What did NOT work, and why it is in the flags as a warning

The plan said "a clean circular loop". A circular loop is achievable and both attempts are worse on the body:

| variant | rim | body-level result |
|---|---|---|
| full-ring snap at the ring MEAN (`--cuff-full-ring-bodies F`, build 17) | perfect circle, spread 0.0000, depth 0.0000 | **wings**: the cut cross-section averages in the flattened side, so the circle comes out at 0.088 m - wider than the cloth can support - and the sleeve flanges out horizontally at the shoulder |
| full-ring snap at a fixed 72 mm (`--cuff-radius 0.072 --cuff-radius-bodies F`, build 19) | perfect circle at 72 mm | **turned-up lips** at both shoulders, from pulling the rim in while the top cloth stays put |
| underarm-only, no fixed radius (build 18) | 224 deg, not circular | **best of the three**: no wings, sleeve reads as a short sleeve with a hard cut edge |

So build 18 ships. The honest summary is that the collapse is gone and the opening is real, but her sleeve end
is now a PLANAR CUT EDGE, which reads stiffer than fabric - the cloth between the shoulder and the cut is
stretched to a flat plane. A softer result would need the rim relaxed into a curve after the cut rather than
snapped onto a circle.

Also worth stating plainly: the cut is 30 mm on a sleeve that is only ~97 mm from the shoulder joint, so it
removes 31% of the sleeve's length. `--recut-cuff-span 0.02` bounds that and was tried (build 20) - a shallower
cut looks WORSE at body level, with the sleeve tips flaring up as pointed collars, because the flap survives.

## Flags

`--recut-cuff` (default off), `--recut-cuff-bodies` (default `F`), `--recut-cuff-below` (300 deg - a rim that
already wraps the arm is an opening, not a fold), `--recut-cuff-span` (0.05), `--recut-cuff-step` (0.010),
`--recut-cuff-radius` (0.12), `--recut-cuff-trim` (0.20), `--recut-cuff-cover` (200 deg, and it must also beat
the existing rim by 30), `--recut-cuff-max-loss` (0.90), `--cuff-full-ring-bodies` (default `F`),
`--cuff-radius-bodies` (default `M,F`).

New tools: `AgentScripts/probe_cuff_sections.py`, `AgentScripts/probe_recut_sets.py` (prints the selector counts
per station so the bounds are CHOSEN rather than tuned by re-running the pipeline),
`AgentScripts/render_cuff_closeup.py`, `AgentScripts/CompareBuilds.py` and `AgentScripts/CompareDumps.py`.

## Round 29 - stage 2b on the SWAT set, and build 24

The SWAT garments were retopologised (`quad_remesh_gui_cli.py`) and baked (`qr_bake_textures.py`, 1024) before
they were fitted, in that order, which is the right order. What never ran was **stage 2b** - the gain/padding
pass. `AgentScripts/run_clothes_retopo.ps1` owns that stage, and this set was driven outside it, so the baked
atlases went straight into the fit with their background still black.

### What stage 2b is, in one line each

1. `measure_albedo_gain.py` compares the bake's island texels against the texture the SOURCE material actually
   samples (found by walking the node graph, not by guessing a filename) and reports the gain that undoes the
   bake's brightness loss. Measured per asset; never hard-coded.
2. `pad_baked_textures.py` applies that gain to the islands, MEASURES how far the fill has to travel to reach
   the last empty texel, and refuses a `--reach` smaller than that instead of quietly under-filling.

### The bake here was healthy. The background was not.

| garment | gain applied | islands | atlas background | reach needed | black after |
|---|---|---|---|---|---|
| Swat Helmet | x1.0418 | 71.4% | 28.6% | 105 texels | **0.00%** |
| Swat Armour | x1.0878 | 78.2% | 21.8% | 125 | **0.00%** |
| Swat Pants | x1.0373 | 55.4% | 44.6% | 350 | **0.00%** |
| Swat Boots | x1.0285 | 61.5% | 38.5% | 158 | **0.00%** |
| Swat Gloves | x1.0589 | 71.7% | 28.3% | 94 | **0.00%** |

The gain being 1.03-1.09 rather than the Nurse's 1.95 matters: **this set was never dark overall.** Its damage
was all at the edges and in the mips, which is exactly why it looked fine in a still and would not have looked
fine in Unity. Reporting the gain alone would have said "2-9%, negligible" and been wrong about the risk.

### The failure mode, measured instead of photographed

A mip-0 Cycles render samples the packed atlas at full resolution, so a still is the wrong instrument for this.
`AgentScripts/MeasureMipDarkening.py` box-downsamples both atlases to mip 5 and reports the mean over texels
that are still majority island. Both images come from the same bake, so any difference is the padding.

| garment | mip 0 | mip 1 | mip 3 | mip 5 | background alone |
|---|---|---|---|---|---|
| Helmet | x1.043 | x1.215 | x1.210 | x1.216 | x1.165 = 14% |
| Armour | x1.088 | x1.284 | x1.276 | x1.255 | x1.180 = 15% |
| Pants | x1.036 | x1.336 | x1.329 | x1.309 | x1.290 = 22% |
| Boots | x1.028 | x1.202 | x1.196 | x1.184 | x1.169 = 14% |
| Gloves | x1.059 | x1.249 | x1.236 | x1.204 | x1.179 = 15% |

The **mip-0 ratio is the gain** - that is what stage 2b measured, and it applies at every level. Dividing it out
leaves what the black background alone did: the unpadded atlas was **14-22% dark at every mip level from 1 up**,
and it stays there rather than getting worse, because by mip 1 the background is already mixed in at full
proportion. The trousers are worst because they have the sparsest layout (44.6% background).

That is smaller than the Nurse's documented 97.8%, and the reason is the coverage: this set's atlases are 55-78%
covered against the Nurse's 27.7%. The mechanism is identical, the magnitude is set by how much empty atlas a
coarse retopo leaves.

### Verified in the .blend, not on disk

The trap in `docs/zombie-retopo-pipeline.md` finding 5 is that a `save()` without `unpack()` writes the padded
PNG while the blend keeps the unpadded buffer, so the disk verifies and the file ships dark. `VerifyPaddedTextures.py`
re-opens each file and reads the images the material ACTUALLY samples:

    Swat Helmet_basecolor_1024.png   1024x1024 packed  black= 0.00% empty= 0.00%  p05=0.0510 p50=0.1412
    (before)                         1024x1024 packed  black=28.59% empty=28.59%  p05=0.0000 p50=0.1307

All 20 channels (5 garments x 4) read 0.00% black and 0.00% empty in the padded blends **and in build24.blend**
itself. The normal maps moved from 31.1% flat-normal background to none, which they would not have if the mask
were still treating (0.5, 0.5, 1.0) as content.

### Build 24 is a controlled change

`run_swat_build.ps1 -Build 24` assembles the padded objects into a copy of the previous fit input and runs the
same fit flags the last SWAT build used. Diffing the two fit reports:

| | swat-lowpoly-fit (build 23-era) | build 24 |
|---|---|---|
| differing lines | - | **8, all of them paths** |
| every geometric number | - | **identical** |
| pipeline checks | 80/80 | **80/80** |
| weights | 1.0000, 4470 verts/body | **1.0000, 4470 verts/body** |

Nothing moved. The only difference between the two builds is the atlas, which is what makes the render pair at
`clothes-fit/build24-before-{M,F}` and `clothes-fit/build24-{M,F}` (same camera, same flags) readable as a
texture comparison: the mottled dark patches on the boot shafts, the helmet crown and the vest cloth are visibly
reduced, and that is the 14-22% the mips were losing.

### One wart this round created, and closed

Appending an object whose materials and images already exist under the same names makes Blender suffix the NEW
ones, so the build ended up carrying the padded atlas as `Swat Helmet_basecolor_1024.png.001` and the UNPADDED
one - referenced by nothing - under the clean name. Measured before the fix: `preserved 20 user-less
datablock(s)` and 349.8 MB against **334.9 MB** after, i.e. 14.9 MB of duplicate, unpadded texture. That is
finding 5's shape again, one character away from live.
`AssembleGarmentSources.py` now prunes the replaced object's exclusive datablocks and takes the plain names back
(`--keep-replaced-assets` restores the old behaviour), and `AgentScripts/probe_datablocks.py` prints every
material/image with its user count so the claim is checkable: build 24 reports **0 orphan materials, 0 orphan
images**, and exactly one 1024 atlas set per garment. The prune needs the MESH removed first: a mesh holds a
reference to each material in its slots, so while it is alive the material still reports `users > 0` and is
skipped - measured, the first version pruned only `mesh:Swat Helmet_mesh`.

### Tools

- `AgentScripts/run_swat_stage2b.ps1` - stage 2b for a named garment list, gain measured per garment and treated
  as fatal if it cannot be measured (the pipeline's own fallback is "pad at 1.0 and warn", which ships dark).
- `AgentScripts/run_swat_build.ps1 -Build N -Stage assemble|fit|skin|render|all` - the numbered build. The number
  is the only argument; the fit flags are held in one place so build N and N+1 differ only where intended.
- `AgentScripts/VerifyPaddedTextures.py` - reads the images out of a .blend and reports black%/empty%/p05/p50/p95.
- `AgentScripts/MeasureMipDarkening.py` - the mip-level measurement above.

### Traps hit getting here

- **Windows PowerShell 5.1 will not run an unsigned `.ps1` on `A:` even with no mark-of-the-web**
  (`ExecutionPolicy` is `RemoteSigned`; a script written locally to `A:\` is still refused). `-ExecutionPolicy
  Bypass` on the invocation is enough, and every driver here has to be launched that way. The same file in
  `%TEMP%` runs fine, so it is the volume, not the file.
- The retopo artifacts are named after the **garment noun** (`baked-helmet`), not the object name (`Swat Helmet`).
- `--keep-slots ""` cannot be used to mean "keep nothing": argparse reads a value starting with `-` as an option,
  and `--keep-slots ---` fails with `expected one argument`. Use a name no slot has (`none`).

## Round 30 - the arm fix was measured before it was built, and it does not pay

Five dry runs, one garment, one body. `White_Shirt` on `UMA_Human_Female`, `--dry-run`, base
`clothes-fit/build24.blend`. Full numbers in `clothes-fit/step0-baseline.txt`.

| run | flags | conform block | tucks | final self/sharp | verdict |
|---|---|---|---|---|---|
| A | control | self 17 / sharp 64 | 5 -> 7 | 7 / 22 | 8/8 PASS |
| B | `--conform-shoulder 0.3` | self 0 / sharp 27 | 10 -> 10 | 2 / 21 | 8/8 PASS |
| C | `--conform-garments None` | never ran | - | - | **7/8 FAIL** |
| D | trim from t=0.05 | self 17 / sharp 74 | 5 -> 7 | 9 / 23 | 8/8 PASS |
| E | D + shoulder damping | self 0 / sharp 30 | 9 -> 10 | 1 / 18 | 8/8 PASS |

### Conform is load-bearing and cannot be removed

Run C fails the cradle check with **68 of 481 vertices more than 2 mm inside the body**, against an
allowance of `max(3, 2%) = 9`. The projection is not a fitting nicety - it is what holds the cloth out
of the body. Any proposal to exempt sleeves from conform has to keep that job somewhere else, and
nothing does today.

### The diagnosis is right and the pipeline already recovers from it

Conform is where the damage spikes: placed sharp **17 -> 74** (run D) and **17 -> 64** (run A). But
settle, equidistribute and iron bring it back to 22-23. Reading final counts alone would exonerate
conform; reading the per-stage trace says it spikes and is absorbed. Both are true, and only the trace
shows it - which is why the comparison must be made on the trace and not on the final line.

### Every mitigation trades one defect for another

- **Damping the shoulder (B)** halves the spike - conform self 17 -> 0, sharp 64 -> 27, final sharp
  22 -> 21 - but tucks go **7 -> 10**. Under "tucks first, sharp must not rise" that is a loss.
- **Moving the trim ramp (D)** was predicted to help and does the opposite. Trimming 14 more vertices
  in at the seam raised the conform spike (64 -> 74) and the final state (7/22 -> 9/23), tucks unchanged.
  Pulling cloth inward exactly where conform is pushing it out fights the clearance pass. The flag is
  kept as `--sleeve-trim-start` with this result in its help text.
- **Doing both (E)** is the best garment on paper - self 1, sharp 18 - and still loses on tucks (10).

**Verdict: nothing lands.** The stated rule was "if they conflict, nothing lands", and they conflict.
The female shirt's remaining defect is 7 folded facets and 22 sharp edges, and none of the three knobs
reaches it without paying more elsewhere.

### A measurement bug, found on the way

The sleeve region the fit **printed** was not the region it **used**. `:1117-1118` logged
`radius * 1.35` while `drop()` at `:1133` uses `radius * opts.sleeve_fade_gain`, default **2.5**. Build
24 reported "zero beyond 0.1622" when the rotation actually reached **0.2340 m**. Every sleeve
conclusion in this document before this round was measured against a band about a third too small.
Fixed at the source; the printed band is now the one used.

### What this leaves

The planned tube fit is now a speculative investment rather than a justified one, because every
cheaper mechanism has been measured and none improves both metrics at once. The one untested
alternative is the authored-mesh route: open the cuffs and let the cut decide where the sleeve ends,
instead of moving cloth that already exists.

---

## Round 31 - the arm path stops, the pipeline gets built

The brief changed: stop refining her shirt, accept 7 folds / 22 sharp edges, and build the thing that
makes "drop in an item and fit it" true. That thing did not exist. What follows is what was built, what
it measured, and the one new defect it exposed.

### The problem, stated exactly

`EquipClothesOnUmaBody.py` decides **eleven** things from a garment's NAME. Five are dicts
(`PLACERS:2178`, `ON_BODY_MEDIAN:2203`, `CRADLE_GARMENTS:129`, `SHAPED_GARMENTS:223`, `PANTS_GARMENTS:224`)
and four are comma-list flags. Of those eleven:

- two are loud on absence - a missing `PLACERS` or `ON_BODY_MEDIAN` key raises `KeyError`;
- three are SILENT on absence - `CRADLE_GARMENTS` picks the wrong verification class, `SHAPED_GARMENTS` and
  `PANTS_GARMENTS` skip a whole family of passes;
- four are worse than silent, because their defaults name garments. `--conform-garments` defaults to
  `"White_Shirt,Camo_Pants"`, so **every other item skips the pass that makes cloth lie on the body**, and
  `--shell-clear-garments` defaults to `""`, which means **EVERY** garment, so the same empty default
  over-applies a destructive pass.

A dropped-in item therefore loses behaviours instead of reporting a problem. Measured consequence, from the
step-0 runs in the previous round: removing conform takes the female shirt to **68 of 481 vertices more than
2 mm inside the body** (allowance 9) and the run goes 7/8. It is not optional and a new item would not get it.

### What was built

| File | Role |
|---|---|
| `scripts/complete-asset/items.py` | the registry: one row per source object, ten seeded rows |
| `scripts/complete-asset/gates.py` | the seven gates as pure functions over log text |
| `scripts/complete-asset/pipeline.py` | the driver: resolve, run, gate, publish |
| `scripts/complete-asset/hash_fit.py` | the incremental proof (verts, material slots, images, rig pose) |
| `scripts/complete-asset/selfcheck.py` | registry-vs-pipeline reproduction test, one failure case per gate |
| `scripts/complete-asset/README.md` | the workflow, written down so it cannot be forgotten again |

`--spec` makes the registry the only writer of those eleven decisions, **replaces** the four list flags
instead of merging them, and then re-reads the dicts to verify the write took effect. The registry is
checked against the pipeline by `ast`-parsing the pipeline's own dict literals, so the two cannot drift.

### The seven gates

Each is an artifact-exists test plus a log marker, never an exit code - a healthy Blender run here exits 1.

1. **requested == resolved.** `main()` filtered its garment list with `if bpy.data.objects.get(n) is not None`.
   One typo turned "fit the helmet" into a clean run that never touched a helmet. Now a spec run refuses, and
   a no-spec run refuses when nothing resolves.
2. **Quad Remesher `ok=True`.** A refusal prints `ok=False` and still exits 0.
3. **`BAKED_CHANNELS` holds basecolor, roughness, normal, metallic.** A failed channel prints `BAKE_FAILED`,
   is absent from the list, and the garment then renders flat while passing every fit check.
4. **gain measured and in [0.5, 2.5].** The pipeline's own fallback is 1.0 *with a warning*; the doc records
   the measurement reading 4.56 where the true ratio was 1.95. Real SWAT values: 1.0285-1.0878.
5. **padding covered all of it.** "At least one image padded" passes while three channels stay black, and
   averaging instead of flood-filling measured `p05=0.000` after 24 passes logged as success. Threshold 0.005
   against a measured healthy range of 0.029-0.067.
6. **the assembler appended every item.** `AssembleGarmentSources.py` fails OPEN: `NOT IN` and
   `expected 1 appended object` both `continue`, and the file is saved anyway.
7. **the fit's verdict AND its count.** `run_swat_build.ps1:108-111` printed `N / N checks passed` without
   comparing it, under a comment asserting the count WAS the gate. Fixed to compare, in three places at once:
   the driver, the PowerShell, and the fit itself - which now refuses to save when `len(checks)` is not
   `8 x items x bodies`, because `checks` is a dict keyed by label and a collision silently replaces a twin.

### Incremental re-fit, and the two bugs that made it wrong at first

`--from 24 --items White_Shirt` fits one item into an existing build and proves the rest did not move.

- **`clear_generated` removed EVERY object in the collection.** Re-fitting one item deleted the ten
  neighbours. Now scoped to the names being rebuilt - which also removes the previous copy *before* the
  rebuild, because otherwise Blender's global object namespace hands the new copy `.001`.
- **`verify()` left every rig at rest.** Its pose test finished by zeroing location/rotation_euler/scale on
  every bone and forcing `rotation_mode="XYZ"`. Invisible on the male rig, which stands at rest anyway;
  on a posed rig it flattens the pose for every garment in the file. Now snapshotted and restored in a
  `finally`, including `rotation_quaternion` - switching a quaternion bone to XYZ does not clear its
  quaternion, it makes it inert.

Measured on the first real incremental run (build 24 to build 25, adding `White_Shirt`):

```
12 of 12 pre-existing objects identical  (10 garments + 2 bodies)
2 of 2 rigs at the pose they were found in
build25.blend 334.9 MB   (build24: 334.9 MB - no duplicate atlas)
16 / 16 checks passed     (1 item x 2 bodies x 8)
```

### A gate that lied, and how it was caught

The first incremental run reported **"2 untouched object(s) identical"** against a build holding ten
garments. The hash line is `HASH <object> verts=... mats=... images=...` and the object names contain
**spaces** (`Swat Armour_F`), so the `\S+` name group dropped every one of them and only the two bodies -
`UMA_Human_Male`, `UMA_Human_Female` - parsed. The gate then compared two objects and reported success.

This is the same shape as the failure the whole exercise is about, so it is now a self-check
(`hash lines parse names containing spaces`) and the parser docstring records the measurement. Re-run with
the fix, all twelve objects compare and all twelve are identical.

### Where her shirt stands, unchanged

`White_Shirt` on the female, fitted by the registry path: median stand-off 0.0153 m (allowed 0.050), nearest
0.0080, **0 of 481 vertices more than 2 mm inside**, self-intersections and sharp edges as the previous round
left them. The render shows the remaining defect plainly and it is NOT the folds:

**Her bust emerges through the shirt as two smooth circular patches.** The fit's own checks cannot see it -
they test garment vertices against the body, and every garment vertex is outside. What fails is the reverse
question, and the answer is resolution: the shirt is 481 vertices (438 quads) on a 1.7 m body, so facets are
~6 cm across and a flat facet cannot wrap a bust apex. `--subdivide` defaults to 0 and its own help text already
records the same failure at the shoulder ("a 438-quad shirt cannot follow a shoulder's curvature without
creasing"). The male torso has no equivalent convexity and reads clean.

One line to test it, now that the driver exists:
`--items White_Shirt --race female --from 24 --extra-args "--subdivide 1"`. Not run: the brief was to stop
spending effort on her shirt, and this is her shirt.

### Two smaller landings

- The sleeve-region log fix from the previous round is in and the stale `radius * 1.35` band is gone.
- `run_swat_build.ps1` gained the count gate it claimed to have and a diagnostic for which half failed.

---

## Round 32 - the boot was 13 cm past the toe at BOTH ends, and the fit passed 16/16

The brief: fine-tune shoe placement inside the complete asset pipeline. The pipeline was built in Round 31;
the SWAT boots had not been through it carrying their own fitting facts.

### The defect, measured

Build 75's boot row was `slot="Feet"` and a stand-off. Everything else came from the placer's global defaults,
and the defaults had been measured on the **Camo** boot. The two boots are not the same plan-form:

| boot | authored sole (own frame) | aspect | foot aspect |
|---|---|---|---|
| `Camo_boots` | 0.435 x 0.200 m | 2.18 | 2.13 |
| `Swat Boots` | 0.9528 x 0.3035 m | **3.14** | 2.13 |

The placer's uniform scale is `max(length_scale, width_scale)`. On the SWAT boot the width target wins at
0.6113 and drags the length with it: build 75 measured a **0.5824 m sole on a 0.3192 m foot**, with
**0.1316 m past the toe and 0.1316 m past the heel**. It is a clown shoe, and it passed **16/16 fit checks**:
the shell test asks only whether every garment vertex is outside the body, which a shoe 1.8x the foot length
satisfies perfectly. This is the same shape of failure as the rest of this document - a proxy that cannot see
the thing being judged - and it is why the evidence below is the sole's measured dimensions and the rendered
silhouette, not the gate count.

### The fix is a row, not a new default

`--boot-plan-separate` already existed and its own help text quotes this exact SWAT measurement; it had never
been switched on. Switching it on globally would be wrong for the Camo boot, so the values went into the item
registry as `boot_fit`, the same mechanism as `hat_seat`:

```python
"Swat Boots": dict(slot="Feet", median_allowed_m=0.090, poly_budget=500,
                   boot_fit=dict(plan_separate=True, height_follow="mean",
                                 length_gain=1.12, width_gain=1.24,
                                 shaft_gain=0.5, shaft_clear=0.005,
                                 cover_faces=True)),
```

`apply_spec` validates the dict and writes each key onto the existing **per-item** `opts` table, so the row
replaces the flag for that one garment and any key it omits still falls back to the flag. `items.py` refuses
an unknown key, a wrong type, or a `boot_fit` on a non-boot placer; `selfcheck.py` also parses the fit's own
`add_argument` calls and fails if a registry key names no real flag. That is 65/65 self-checks.

### The measured result

`--only fit --from 75 --race both --items "Swat Boots"` with **no extra args** (registry only):

| | build 75 (uniform) | registry fit |
|---|---|---|
| male sole length x width | 0.5824 x 0.1944 m | **0.3638 x 0.213 m** |
| female sole length x width | 0.5280 x 0.1682 m | **0.3507 x 0.194 m** |
| male toe / heel overhang | +131.6 / +131.6 mm | **+25.4 / +19.2 mm** |
| female toe / heel overhang | +110.4 / +110.4 mm | **+25.1 / +18.4 mm** |
| foot vertices outside | 0 / 178 (male) | 0 / 178 male, 0 / 180 female |
| fit checks | 16/16 | **16/16** |

The plan scale on the male is 0.3752 along, 0.6113 across, 0.4789 in height (the female's is
0.3610 / 0.5541 / 0.4473). The height went through all three choices, because 0.396 m looked acceptable at
full-body distance and too tall in a knee-down crop:

| `height_follow` | shaft | verdict |
|---|---|---|
| `width` | 0.396 m | mid-calf bucket that takes over the lower leg - rejected |
| `mean` | **0.310 m** (0.296 m after the rim pass) | **chosen** - just above the ankle, trouser overlaps it |
| `length` | 0.232 m | deflated shoe, instep gap where the body's foot shows through the tongue - rejected |

The full-body renders are `clothes-fit/shots/body-registry-M/front.png` and `...-F/front.png`; the
before/after sheet is `clothes-fit/shots/boots-before-after.png`.

### The shaft was a bucket, and half the widening fixed it

The fit's `widen_boot_shaft` pass exists because the trousers covered the boot. At the tall height and full
gain it pushes every ring to the trouser circle plus 10 mm, and on this boot that measured **0.253 m across at
z 0.30 against 0.156 m of trousers** - a bucket with a boot inside it. At `shaft_gain=0.5` / `shaft_clear=0.005`:

- at the tall height, worst trouser protrusion **52.7 -> 29.6 mm**, p95 **38.2 -> 21.2 mm**;
- at the chosen mean height the same settings measure worst **33.8 mm**, p95 **17.9 mm**;
- the 48-ray fan still reports the trousers INSIDE the boot on **77-81%** of directions at z 0.21-0.25, with
  **zero** rays missing the boot at the shaft heights.

`cover_faces=True` is the SWAT heel pass. It moves only the boot surface near a body FACE sample that is
outside, which the vertex test cannot see. At the chosen mean height the worst face sample is **0.6 mm** on the
male (6.3 mm at the tall height), so the heel is effectively closed; the remaining pink at full-body framing
is a small sliver, not the open patch build 75 showed.

### The UVs are intact; the plan scale stretches the texture

The fit only moves vertices, and `AgentScripts/probe_boot_uv.py` confirms the layout is the source's: the same
53 islands, the same UV area (0.4835), **0 of 1992 loop UVs outside 0..1, 0 zero-area UV faces**, 48.2% atlas
coverage and 0.27% overdraw. What changes is texel density, because the boot is compressed 1.63x more along the
foot than across it:

| | source | fitted (mean height) |
|---|---|---|
| UV layout | 53 islands, 0 missing/degenerate | identical |
| UV bounds | u 0.002..0.998, v 0.002..0.977 | identical |
| atlas coverage / overdraw | 48.2% / 0.27% | 48.2% / 0.27% |
| anisotropy p50 / p95 | 1.06 / 1.50 | **1.67 / 3.16** |
| area over 2:1 | 1.2% | **25.3% male, 30.5% female** |

The checker render shows the stretch on the **toe and upper**; the shaft stays square because that is the part
compressed least. The albedo is a noisy camo and the lit render does not read as stretched, so the checker is
a stress test rather than a visible defect. The two sheets are composed at
`clothes-fit/shots/boot-uv-before-after.png`.

### The re-unwrap + rebake works

The recommended fix was built as `AgentScripts/rebake_boot_uv.py`. It freezes the fitted shape, clears the
retopo UVs, smart-projects a new layout, appends `Swat Boots_source` from the padded blend, places each source
island over its fitted island in the boot's own sole frame (anisotropic bbox scale + toe yaw), bakes
albedo/normal/roughness at 1024 with selected-to-active, and copies the new UVs and material back onto the
still-skinned object.

Measured on the male:

| | old fit | re-unwrapped + rebaked |
|---|---|---|
| anisotropy p50 / p95 | 1.67 / 3.16 | **1.08 / 1.51** |
| area over 2:1 | 25.3% | **0.9%** |
| atlas coverage / overdraw | 48.2% / 0.27% | 51.9% / 0.26% |
| UVs outside 0..1 / degenerate | 0 / 0 | **0 / 0** |

That is the source's own 1.06 / 1.50 / 1.2% - the stretch is gone, and the checker is square on both the toe
and the shaft. The female run was the second check and measures **1.10 / 1.49 / 0.4%** (same code, same source,
her own foot frame), so this is not one-rig tuning. The baked atlases and blends are in
`clothes-fit/shots/boot-rebake-M/` and `...-F/`; the before/after checker is
`clothes-fit/shots/boot-uv-rebaked-before-after.png`.

It is a **prototype**, not yet a pipeline step: it runs one boot object per Blender session, the atlas is
unpadded (the pipeline's 2b pad still has to run before mips), and `pipeline.py` does not call it yet. The next
move is a `rebake` stage/post-fit hook plus a gate on `anisotropy p50 <= 1.3`. The source is appended from the
padded blend and placed per island with the boot's own sole frame, so the bake is not tied to a hand transform.

A cheaper trade was measured and **not** adopted:
`length_gain=1.24` / `width_gain=1.10` reduces the over-2:1 area 25.3 -> 18.5%, but adds 13 mm past the toe
and 19 mm past the heel on each boot. The silhouette was the priority, and 18.5% is still not a fix.

### Published build 95 - the fixed boots are the current result

`clothes-fit/build95.blend` is **build 94 plus this boot fit and rebake**, so the latest published outfit now
has the fixed shoes instead of the inherited 0.55 m ones:
male **0.370 m long x 0.296 m tall**, female **0.364 x 0.275**. The fit passed 16/16; the neighbour proof is
**20 of 20 objects and 2 of 2 rig poses identical to build94** (`shots/build94-boots-refit/hash-before.log`
against `hash-build95.json`), and the proof sheets are `clothes-fit/build95-M/` and `build95-F/`.

Two mechanics matter for the next refit:

- **A published deliverable hides its collections.** Run the fit on it as-is and the pose check reads
  `moves 0.0000 m` because the depsgraph never deforms the boot; with every collection unhidden first it is
  16/16. The unhide is a working-copy step, not a content change.
- **`--only fit` still prefers the step's `03-assemble/assembled.blend`.** For build94 that file is build92's
  assembly, so fitting from it would revert the new armour. The published build was used as the fit base
  instead, and the neighbour hash proves nothing else moved. Making the resolver prefer the published build
  for an incremental item refit is the next pipeline fix, not a content question.

The registry row is the default: any fit of `Swat Boots` produces this geometry. The rebake is still a
post-process (build95 contains it; a future full build gets the fit but not the rebake until it is a stage).

### Why the incremental gate on this evidence says FAIL

The fit and gate 7 pass. The neighbour-hash gate does not, and it is not the boots: `--only fit --from 75`
reads `build75/steps/03-assemble/assembled.blend`, which is build 74 plus the cut sources, while the published
`build75.blend` carries the hand-grafted packs and Camo items from the rounds before. Comparing the published
file to a fit grown from the assembled base therefore reports every grafted neighbour as changed. That is the
Round 31 lesson again - **a build assembled by hand from several saves is not the pipeline** - and it is why
the published `build75.blend` was left untouched; the boots evidence is the fit step's own `report.txt` and
`fitted.blend`.

### Still open, and deliberately not chased

- The female ray-fan probe still splits sides by `x >= 0` (the known bug from Round 24); her boots are measured
  by `probe_boot_fit.py` instead, where the numbers above come from.
- The sole is 0.21 m wide because `enclose_foot` drives it: the body's foot is a coarse mesh and the boot's
  upper foot section is narrower than the foot, so the enclosure pass pushes it out. That is geometry, not a
  knob; a shape pass on the source is the next move if the width matters.
- `Camo_boots` carries no `boot_fit` on purpose. It is the item the global defaults were measured on, and its
  sole aspect already matches the foot's.
- The heel under-cut leaves a **0.6 mm** grazing sliver, not a hole: the retopo is watertight (0 boundary /
  non-manifold / zero-area edges), and a boot-only emissive render shows a solid silhouette. Two fit-side fixes
  were measured and **rejected**: stronger `cover_faces` (reach 0.08 / cap 0.03) opens a 39 mm ankle gap, and
  a 3 mm heel-ward shift only moves the breach to the instep (0.63 mm). The remaining fix is a **retopo heel
  shape change** (fill/round the under-cut), not a fit push. The default cover is kept.

### Files

| file | change |
|---|---|
| `scripts/complete-asset/items.py` | `boot_fit` schema + `validate_boot_fit`; the SWAT row now owns its boot values; the Camo row records why it does not |
| `scripts/blender/EquipClothesOnUmaBody.py` | `BOOT_FIT_*` schema, `apply_boot_fit`, boot keys in `PER_ITEM_OPTS`, and a per-key verification in `apply_spec` |
| `scripts/complete-asset/selfcheck.py` | four refusal cases, the registry-to-`add_argument` key check, the schema comparison, the height pin, and the SWAT/Camo split |
| `scripts/complete-asset/pipeline.py` | `--list` names `boot-fit`, so the per-item row is visible where the item list is read |
| `AgentScripts/probe_boot_uv.py` | the UV audit: layout identity, area-weighted density/anisotropy, atlas coverage/overdraw |
| `AgentScripts/rebake_boot_uv.py` | the re-unwrap + selected-to-active rebake prototype (albedo/normal/roughness), per fitted boot |
| `scripts/complete-asset/README.md` | the boot-fit section and its measurements |

