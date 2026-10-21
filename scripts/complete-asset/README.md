# Complete Asset Pipeline

One tool for "drop in an item, fit it to a UMA race, prove it". This folder is the workflow's memory: the
registry that holds every per-item fact, the driver that runs the stages, the seven gates that decide
whether a stage actually did its job, and a Blender panel that fronts it all.

```powershell
# what can I fit?
python scripts\complete-asset\pipeline.py --list
python scripts\complete-asset\pipeline.py --check          # 31 self-checks, <1 s, no Blender

# fit a NEW item onto the existing build, proving nothing else moved
python scripts\complete-asset\pipeline.py --items White_Shirt --race both --from 24

# a full rebuild from a dropped-in source object (retopo + bake + pad first)
python scripts\complete-asset\pipeline.py --items Swat Helmet --race both --from-fbx "Swat Helmet"

# see the plan without touching anything
python scripts\complete-asset\pipeline.py --items White_Shirt --race both --from 24 --dry-run

# the whole step catalogue
python scripts\complete-asset\pipeline.py --list-steps
```

Run it as a **background job**; a fit is minutes and the source stage is longer.

---

## Running one step

Iterating one operation must not cost the pipeline. `--only` runs exactly one step against what is already on
disk, and everything it produces lands in that step's own folder.

```powershell
# the iteration loop: re-fit only, against build 26, without publishing
python scripts\complete-asset\pipeline.py --items White_Shirt --race both --only fit  --from 26

# re-render only, from the fitted blend the previous command left behind
python scripts\complete-asset\pipeline.py --items White_Shirt --race both --only render --from 26

# what loops does this item have, and where would a cut go?
python scripts\complete-asset\pipeline.py --items "White_Shirt,Swat Gloves" --race both --only cut --from 26

# everything up to and including the fit, then stop
python scripts\complete-asset\pipeline.py --items White_Shirt --race both --until fit --from 26
```

```
clothes-fit\build26\
  steps\
    03-cut\    cut.log  cut-report.txt  <Item>_front.png  <Item>_three_quarter.png  <Item>_back.png
    05-fit\    blender.log  report.txt  spec.json  fitted.blend  hash-before.log  hash-after.log  evidence.txt
    07-render\ render-Male.log  render-Female.log
```

**`--only` never publishes.** A partial run ends `verdict=PARTIAL`: the steps passed, and the build on disk is
untouched. That distinction is the whole point — "the fit passed" and "the build is good" are different claims.

**The build number is the `--from` build** for an `--only` run, so its evidence sits beside the build it is
iterating instead of creating a new number that looks like a new deliverable.

**A step that is not built is listed and refused.** `--only export` and `--until export` both stop with the reason,
because "run up to export" must not quietly mean "run up to publish and call that success".

`publish` cannot be an `--only` step — it is the end of a full run, not an operation.

## The cut step

`cut` measures the loops a mesh already has and proposes the ones it needs. **It removes nothing.**

```powershell
python scripts\complete-asset\pipeline.py --items "White_Shirt,Swat Gloves" --race both --only cut --from 26
```

```
cut measured every item   OK   2 object(s), 4 loop(s), 3 proposal(s) (Swat Gloves closed)
cut images rendered       OK   6 image(s) across 2 object(s)
```

Two kinds of loop, because the meshes come in two kinds:

- **an open mesh already has its openings.** `White_Shirt` measures **4 loops** — two cuffs at 0.4609 m
  perimeter each and 0.955 roundness, a hem at 1.2840 m, a collar at 0.5854 m — and the mirrored pair is found
  geometrically (equal perimeter within 18%, opposite X sign), not by name.
- **a closed shell has none.** `Swat Boots` and `Swat Gloves` measure 0 loops, so a cut is *proposed*: a plane
  is swept along each **principal axis** and the resulting contour read back. The gloves' wrist ring scores
  0.950 roundness across both hands; the boots' shaft ring scores 0.886.

Each ring is drawn on the asset as a coloured tube in `cut`'s three views, so the numbers can be checked against
the picture. `cut-report.txt` carries one `CUT_LOOP` line per ring with perimeter, area, roundness, planarity,
centre, normal and a **guessed** class, plus `CUT_PROPOSED` lines with the plane that would make it.

`class` is a guess and is labelled one. `--apply <ids>` does not exist; when it does it takes the `id=` values
printed in the report. That is deliberate: this project has shipped a garment backwards for a session on a
metric that looked fine, so nothing here deletes geometry.

### Caps: the cut a closed shell actually needs

A **closing patch** is a flat surface that seals a tube. Deleting it opens the tube without touching a single wall
vertex, and that is the cut a boot needs. The report lists them (`CUT_PATCH`) alongside the plane proposals
(`CUT_PROPOSED`). The CLI flag is still `--cap` because "cut the cap off" reads correctly — the word means the
*patch*, never the act.

Verified against a hand edit of the source boots — 13 vertices removed, 26 faces, a level band at z = 0.163,
mesh still connected (islands 2 → 2), two new boundary loops:

```
CUT_PATCH  Swat Boots  id=C3  faces=14  verts=24  ring=18  area=0.03356  round=0.630  interior=yes  z=+0.166
CUT_PATCH  Swat Boots  id=C4  faces=13  verts=23  ring=18  area=0.03235  round=0.618  interior=yes  z=+0.164
...

--cap pair   ->  deleted 27 faces from C3 + C4   result 515 v / 501 f   (hand edit: 513 v / 502 f)
```

Three things had to be got right to reproduce it:

- **A plane sweep cannot express this cut.** Slicing the boots at the same height (z=0.163) removes **234**
  vertices — the whole upper shaft — because a plane has no idea the surface to remove is *inside*. The lineup
  that came out of that is what a human called wrong, and the numbers had looked fine.
- **The side removed is the smaller one, and which side that is gets counted.** `clear_inner` removes the
  negative side and `clear_outer` the positive; the first attempt had them the other way and kept 376 of 1014
  vertices.
- **Caps must be INTERIOR and are ranked by roundness among those.** A boot has three flat horizontal patches:
  the sole (0.148 m²), a footbed (0.074), and the ankle disk (0.033). Largest-first picked the sole twice;
  roundness alone picked the two heel disks at the very bottom (0.87, the roundest thing on the mesh). Only
  *interior* + *roundest interior* lands on the ankle disks.

### Seeing a cut: the lineup

The report measures; this shows. It applies ONE named candidate to a **duplicate**, lays the source and the
result out side by side with a label above each, and writes both a PNG and a `.blend` you can open and orbit.

```powershell
blender -b clothes-fit\build26.blend --python scripts\complete-asset\cut_lineup.py -- `
    --object "Swat Boots" --cap pair `
    --out clothes-fit\cut-lineup-bootcaps.blend --render clothes-fit\cut-lineup-bootcaps.png
```

```
SOURCE  -  closed, 0 loops                 CUT  -  2 opening(s), 0.818 m
```

Three ways to pick the cut, in increasing explicitness:

| flag | means |
|---|---|
| `--candidate P1` | the n-th ranked plane from the sweep |
| `--cap pair` | the roundest mirrored pair of interior flat patches |
| `--cap C3,C4` | exactly these patches |
| `--plane z=0.163` | exactly this plane |

`--plane` and `--cap C3,C4` exist because "reproduce this cut" has to mean something exact: a fraction chosen by
a score is a suggestion, and no score knows how much boot shaft somebody wants to keep.

The cut is real — 526 v → 515 v — but it happens on a copy, so the source object in the file is untouched and a
lineup can be regenerated as often as you like. Two things are drawn that a number cannot say: the opening's
rim, in colour, on the result only; and the pair framed against each other, so a subtle cut looks subtle.

It refuses an object that already has loops ("no closing patch to remove") rather than cutting an opening it
already has.

- **the side removed is the smaller one**, and which side that is gets *counted*: `clear_inner` removes the
  negative side and `clear_outer` the positive, verified by running it the wrong way round first (it kept 376
  of 1014 vertices, i.e. it kept the negative side).
- **the ring drawn is the plane's own ring, from the source**, not the boundary of the result. Chaining a
  post-bisect boundary fragments at vertices where several cut edges meet — measured, one cut reported
  "29 openings" for a hole that was one ring.

## The Blender panel

3D Viewport → sidebar (**N**) → **Complete Asset** tab. It is a front-end for `pipeline.py`, not a
reimplementation: it builds the argv, spawns the driver, tails its log on a timer, and parses the gates out of
the driver's own output. **It has no opinion of its own about whether a build is good** — if the log does not
contain a gate line, the panel cannot show a pass.

| Control | What it does |
|---|---|
| Race | Both / Male / Female → `--race` (required; the two rigs need separate frames) |
| Mode | Incremental (`--from`) or New build (assemble from the master) |
| **Steps** | the dropdown, read live from `steps.py`; an unbuilt step shows its reason in red |
| Run Pipeline | `--` nothing, every step, and publish if all pass |
| To Step | `--until <step>` — from the first step through the selected one |
| Just This Step | `--only <step>` — the iteration loop |
| From | published build to fit onto, `0` = newest |
| Render proofs / Unity manifest / Dry run | `--no-render`, `--export`, `--dry-run` |
| Items | the registry, one row per source object; tick the ones to fit |
| Cancel | kills the process **tree** (the driver spawns `blender.exe`) |
| Copy Command | the exact argv, for repeating the same run in a terminal |
| Gates | each gate with OK/FAIL and its measured detail |
| **Step evidence** | one button per step folder found on disk, plus a folder button; the selected step's log tail |
| Run Log | last 16 lines live, and `Open Run Log` loads the full log into a Text datablock |

Elapsed time is shown, **exit codes are not** — a healthy Blender run here exits 1, so a code beside a verdict
is the misreading the gates exist to prevent.

### Installing it

The addon folder is **junctioned** into Blender's addons directory, so there is one copy and no drift:

```powershell
cmd /c mklink /J "%APPDATA%\Blender Foundation\Blender\5.1\scripts\addons\complete_asset_pipeline" `
              "A:\Zombera\scripts\complete-asset\addon"
```

Then enable it once in Preferences → Add-ons → **Complete Asset Pipeline**. An edit here is picked up on
`F3 → Reload Scripts` (or a restart) — no reinstall step. Set **Repository** in its preferences if the repo
moves; a wrong path shows an empty item list, which is why the panel says "Repository not found" rather than
showing nothing.

### Testing it

```powershell
# 15 checks, including a real DRY run through the driver and back
blender -b --python-expr "import addon_utils; addon_utils.enable('complete_asset_pipeline'); import complete_asset_pipeline.selftest as t; t.main()"
```

Two things the self-test cannot cover, both learned by failing:

- **`draw()` and `execute()` share no code.** The panel was verified separately by opening the sidebar in a GUI
  session and screenshotting it — the self-test can pass while every redraw raises.
- **Background Blender has no event loop, so the addon's timer never fires.** The self-test calls
  `runner.poll()` by hand; a real session relies on `bpy.app.timers`. Both paths were exercised.

## The five files

| File | What it is |
|---|---|
| `items.py` | **The registry.** One row per source object; the only place an item's fitting facts live. |
| `steps.py` | **The step catalogue.** Order, inputs, outputs, and which steps are built — read by the driver AND the panel, so the two cannot disagree. |
| `gates.py` | **The seven gates**, as pure functions over log text. No Blender, no filesystem. |
| `pipeline.py` | **The driver.** Resolves, runs the selected steps, applies the gates, publishes only on pass. |
| `hash_fit.py` | Blender-side hasher for the incremental proof (verts, material slots, images, rig pose). |
| `selfcheck.py` | Registry-vs-pipeline reproduction test, step selection rules, one failure case per gate. |
| `addon/` | The Blender panel: `props` (state), `runner` (subprocess), `operators`, `ui` (`STYLE` at the top). |

### The step catalogue

| # | Step | Reads | Writes | Status |
|---|---|---|---|---|
| 1 | source — retopo, bake, pad | base | padded blends | ready (needs `--from-fbx`) |
| 2 | **cut — openings, decided on the SOURCE, applied to the RETOPO** | padded | cut blends + report + images | ready |
| 3 | assemble — swap CUT objects in | **cut** | `assembled.blend` | ready |
| 4 | fit — EquipClothesOnUmaBody | assembled | `fitted.blend` | ready |
| 5 | skin — female repaint | fitted | `fitted.blend` (in place) | ready |
| 6 | render — proof sheets | fitted | front/three_quarter/back PNG | ready |
| 7 | publish — take the deliverable name | fitted | `build<N>.blend` | ready, full runs only |
| 8 | **export — FBX + texture set for Unity** | fitted | `<Item>.fbx` + maps | **not built** |

**`assemble` reads the CUT and has no fallback.** It used to read the padded retopo and be skipped whenever no
`--from-fbx` source arrived, while `fit` falls back to the base blend — so a `--skip-retopo` run cut all five
garments, wrote the cut blends into its own step folder, and then fitted the **un-cut master**. Every folder looked
populated and the openings never reached the body. `resolve_read` now refuses if the cut blends are missing, which
is the only way to make a skipped stage unable to impersonate its predecessor.

**Why `cut` is second, and not first.** It needs the retopo as its *base* — a quad field gives a boundary that
follows the mesh flow, while on the authored triangles the boundary is a ragged intersection. But the retopo needs
the authored mesh as its *deciding surface*: Quad Remesher destroys the features the rules read. Measured on the
same five garments, the boot's ankle disks fall from roundness 0.942 to 0.630, the glove circles from 0.907 to
0.787, the armour's neck fill stops being a separate piece at all, and cutting after retopo with the same rules
removes 64 faces instead of 169. So the two halves are split by which mesh is trustworthy for what, and
`cut_transfer.py` bridges them: decide on `<Item>_source`, apply on `<Item>`.

The cost is honest: a cut iteration needs the retopo + bake (52 s and a GUI host) rather than seconds.


`export` is not built: exporting is still done by `scripts/blender/ExportShirtShellToBody.py`, which is why the
outfit manifest's FBX column reads `PENDING`. The step exists so that gap is in the catalogue.

## Why the registry exists

`EquipClothesOnUmaBody.py` decides **eleven things** from the garment's NAME, spread across five dicts and four
comma-list flags:

```
PLACERS              which placement strategy           (a missing key = KeyError, loud)
ON_BODY_MEDIAN       the stand-off it is allowed to read (a missing key = KeyError, loud)
CRADLE_GARMENTS      cloth or shell, for verification     (silently wrong class)
SHAPED_GARMENTS      gets the shirt pass family           (silently none)
PANTS_GARMENTS       gets the trouser pass family         (silently none)
--conform-garments        DEFAULT IS "White_Shirt,Camo_Pants"  (every other item silently skips it)
--shell-clear-garments    DEFAULT IS "" = EVERY garment        (the same default over-applies it)
--rotate-z-garments       DEFAULT IS "" = none
--route-sleeves-garments  DEFAULT IS "" = none
```

Two of those defaults name specific garments, one of them empty means "all", and five of them fail silently.
That is why a dropped-in item loses behaviours rather than reporting a problem. `--spec` makes the registry the
only writer: it rebuilds all eleven from the rows, **replaces** the four list flags rather than merging them,
and then verifies the write took effect.

`selfcheck.py` parses the pipeline's real dict literals out of its source with `ast` and compares them to the
registry, so **the registry fails the check when somebody else edits the pipeline**. That is the whole point:
the two cannot drift unnoticed.

## The seven gates

Every gate is an artifact-exists test plus a log marker. **Never an exit code** — a healthy Blender run in this
repo exits 1, because stderr DeprecationWarnings become a terminating error under PowerShell's `Stop`.

| # | Gate | The failure it exists for |
|---|---|---|
| 1 | requested == resolved | `main()` filtered its garment list with `if bpy.data.objects.get(n) is not None`, so one typo turned "fit the helmet" into a clean run that never touched a helmet |
| 2 | Quad Remesher `ok=True` | a refusal prints `ok=False` **and still exits 0** |
| 3 | `BAKED_CHANNELS` has basecolor, roughness, normal, metallic | a failed channel prints `BAKE_FAILED` and is simply absent; the garment then renders flat and passes every fit check |
| 4 | gain measured, in [0.5, 2.5] | the pipeline's fallback is gain 1.0 **with a warning**, which ships a dark model while the log reads fine |
| 5 | padding covered all of it | "at least one image padded" passes while three channels stay black; and averaging instead of flood-filling measured `p05=0.000` after 24 passes, logged as success |
| 6 | assembler appended every item | `AssembleGarmentSources.py` fails **open**: `NOT IN` and `expected 1 appended object` both `continue`, and the file is saved anyway |
| 7 | fit verdict PASS **and** the full count | 80/80 passed once while the armour was invisible, and `checks` is a dict keyed by label, so a collision reports a clean count while 8 checks never ran |

Gate 7 has two halves because each has shipped broken on its own. The count is `8 × items × bodies`, **plus one
landmark-sleeve check per landmark garment per body** — exactly 8 checks are recorded per garment per body
(modifier, parent, groups, weighted, stand-off, touches-the-body, one of the cloth/shell pair, pose).

That extra check records **FAILED** when a side is refused, it does not get skipped. That is deliberate: a sleeve
left at its authored angle is a fault, and a fault that renders is only safe if it also refuses to pass.

## Landmark sleeves

`sleeve_landmark.py` places a garment's sleeves from the garment's own natural points instead of from the body's
arm angle. It is opted into per item (`sleeve_fit="landmarks"` in the registry), and it **skips** the graded sleeve
drop because the two are alternatives, not stages.

It exists because the drop is correct for a **T-posed** source and wrong for an A-posed one. Measured on the SWAT
armour: the drop applies `arm_angle_deg` (41.63° on the male) as an increment, but the sleeves are already authored
**62.4°** below horizontal, so they land at **104°** — past vertical and across the torso. Its proximity band (full
0.0898 m, zero beyond 0.2694 m) also reaches only **53 of 981** shell vertices, so most of the sleeve never rotated
at all. That is the flat cape from shoulder to hip.

| natural point | measured on the cut source | becomes |
|---|---|---|
| collar (loop 12) | on the neck, already right | untouched |
| hem (loop 5) | over the torso, already right | untouched |
| cuff ×2 (loops 0, 2, radius 0.0649 / 0.0655 m) | hanging at 62.4° | **wrist** (t = 1) |
| sleeve mid-length | — | **elbow** (t = 0.5) |
| armhole (not a boundary; where the walk stops) | sewn to the torso | **shoulder** (t = 0), ramped |

The selection is a geodesic walk inward from each **cuff boundary loop**, stopping at the armhole on two independent
tests — the angle between consecutive band axes (dimensionless) and the band radius against the body's own measured
arm radius. It cannot select torso, which is the failure `route_sleeves` had when it tested `|x|`.

The radius is scaled by the **local axial Jacobian** `k(t)`, not pulled toward the arm by a knob: a garment authored
uniformly oversized shrinks uniformly, so the map is locally a similarity and cannot shear the cloth inside a
segment. `--sleeve-wrap` defaults to **0.0** and exists only for a garment that should read as skin-tight.

**Measured on the SWAT armour** (build 28, `--only fit`, male, `sleeve_wrap=0.7` in the registry):

| | drop fit (baseline) | landmark fit |
|---|---|---|
| shell verts within 6 cm of an arm bone | **19 / 981 (2%)** | **199 / 981 (20%)** |
| self-intersections, placed / shell | 399 / 608 | **260 / 467** |
| sharp edges, placed / shell | 243 / 297 | 270 / **408** |
| fit checks | 40/40 | 9/9 (armour only), `verdict=PASS` |
| cuff clearance over the wrist section | — | +11.1 / +11.3 mm |

`wrap=0.7` is in the registry because **0.0 was measured to be wrong here**: faithful scaling preserves the
sleeve's authored cross-section, and this one is authored as a flat panel, so the render showed two boards. 0.7
brings the cuff from 19 mm to 11 mm of clearance at no cost in self-intersections (262 → 260).

**Known remaining fault.** The BFS wavefront escapes through the armhole into the torso, so the **shoulder cap is
outside the selection** — measured at ring 16, 0.176 m from the arm axis against 0.177 m from the spine, which is
the crossover. The side render shows a bare shoulder, and the worst edge stretch sits at that seam (×7.0 left,
×10.4 right). That is the next thing to fix, not a tuning value.

```powershell
# measure without touching geometry — read the ring table before trusting the stop
blender -b <blend> --python scripts\blender\EquipClothesOnUmaBody.py -- --spec <spec.json> --sleeve-measure ...
# then fit for real
blender -b <blend> --python scripts\blender\EquipClothesOnUmaBody.py -- --spec <spec.json> ...
```

Every run prints `sleeve-landmark <side> band NN ... radius ... kink ... arm ... spine` (the ring table, with the
stopping ring marked), then per side: vertices/faces mapped and their share of the garment, the measured sleeve
length, `k1` and `k2`, the armhole→cuff radius, the tip's distance from the wrist, the achieved wrist clearance,
and the worst edge stretch inside the sleeve.

Thresholds are calibrated on real logs, quoted in each gate's docstring: pad `p05` measured 0.029–0.067 across
the five SWAT atlases against a documented failure of 0.000, so the threshold is 0.005.

## Incremental re-fit

`--from 24 --items NewThing` opens `clothes-fit/build24.blend`, fits one more item into it, and **proves** the
rest did not move. Four hashes per neighbour, because each catches a fault the others cannot see:

| hash | catches |
|---|---|
| `verts` | geometry moved: a transform baked onto the wrong object, a mesh reused by a duplicate |
| `mats` | the material **slot** assignment changed (an append that suffixes `X` to `X.001` re-points slots) |
| `images` | the material reads the same images (the duplicate-atlas failure: 349.8 MB against 334.9 MB) |
| `POSE` | `verify()` left the rig at rest with `rotation_mode=XYZ` on every bone |

Two things make it correct rather than merely plausible:

- **`clear_generated(collection, only=<names>)`** scopes the clear to the items being rebuilt. The old
  version removed *every* object in the collection, which deleted the six neighbours the moment you re-fitted
  one. Scoping it also removes the previous copy of the item **before** the rebuild — otherwise Blender's
  global object namespace hands the new copy `.001` and the collection holds two of everything.
- **`verify()` snapshots and restores the rig's pose** (`rotation_mode` + location + euler + quaternion +
  scale, per bone, in a `finally`). The old version finished by zeroing every bone, which is invisible on the
  male rig (it stands at rest anyway) and flattens any posed rig for every garment in the file.

Measured on the first real incremental run (build 24 → build 25, adding `White_Shirt`): **12 of 12
pre-existing objects identical** (10 garments + 2 bodies), both rigs at the pose they were found in, and the
build stayed at 334.9 MB.

## What a run produces

```
clothes-fit\build<N>.blend          the deliverable; only written when every gate passed (os.replace, atomic)
clothes-fit\build<N>.txt            the fit's report (written on every log line, so it survives a crash)
clothes-fit\build<N>-M\, -F\        front / three_quarter / back sheets, framed on the BODY
clothes-fit\build<N>\               the workdir: spec.json, fit.log, hash-before/after.log, per-stage logs
clothes-fit\build<N>.manifest.txt   Unity rows, only with --export
```

`os.replace`, not a copy: same volume, so the deliverable's name is never half-written.

Build numbers are **shared between the genders** — one file holds both bodies, so `build25-M` and `build25-F`
are one deliverable, not two.

## Traps this folder already knows about

- **Object names contain spaces** (`Swat Armour_F`). A `\S+` name group in a log regex silently drops every one
  of them: the first incremental run reported "2 untouched object(s) identical" against a build holding ten
  garments, because the only names without a space are the two bodies. `selfcheck.py` asserts the parse on a
  spaced name.
- **`--from` is a Python keyword.** The flag exists, the attribute is `base_build`.
- **Blender exits 1 on healthy runs.** All seven gates are log checks for that reason, and the panel shows
  elapsed time instead of an exit code.
- **A Blender `FloatProperty` is a 32-bit float.** A Unix timestamp near 1.7e9 has a resolution of ~128 s in
  float32 — measured, a 0.1 s dry run reported "finished in 0:22". Elapsed seconds live in a property; the
  absolute start time lives in a Python module global.
- **A mesh is not made of triangles.** `White_Shirt` is 438 **quads**, and reading a fixed `(v0, v1, v2)` from
  each polygon invented an edge 2-0 that does not exist while missing 2-3 and 3-0 — measured, that turned a
  4-loop garment into "32 loops" with a 26.6 m perimeter on a 0.95 m object. Every edge walk must use the
  polygon's own length.
- **`bmesh.ops.bisect_plane` does not hand back a ring.** It creates one, but `geom_cut` mixes it with the
  fragments of every edge it split, and the ring passes through vertices where several cut edges meet — the
  greedy chain walk shredded a wrist ring into 58 pieces of seven vertices. Crossing the edges directly has no
  ambiguous case and needs no mesh copy, so nothing can be modified by accident.
- **"Exactly one ring" is not evidence of an opening.** Scoring that as a bonus ranked a slab cut lengthwise
  through a boot top (one ring, 3.0 m perimeter, 0.39 roundness) above the boot's actual shaft opening at 0.97
  roundness. A slice through the whole object produces the same shape of evidence as an opening, so the bound
  has to be geometric: a ring's perimeter cannot exceed 1.6x the object's largest principal extent.
- **World-axis plane sweeps only graze a diagonal object.** All twelve x/y/z planes scored 0.42 roundness on
  `Swat Gloves` and none was a wrist. The wrist is perpendicular to the hand's own long axis.
- **`Region.active_panel_category` is read-only** on the region that exists while the sidebar is hidden. It is
  writable on the region found *after* `show_region_ui = True`, on a later tick.
- **A dynamic `EnumProperty` cannot take a string default.** With `items` as a function, Blender only accepts
  an integer index — and an index into a list `steps.py` owns would point at a different step the moment one is
  inserted. The step value is set by `operators.populate()` instead.
- **Blender does not wrap `label`; it clips.** An unbuilt step's reason is the whole message, so it is wrapped
  against `context.region.width` rather than a guessed width.
- **A dry run must create nothing**, including step folders — creating them left empty `steps/05-fit/`
  directories that the panel listed as evidence for a run that wrote nothing.
- **`publish` must not be in the step loop.** It was dispatched as a step *and* handled after the gate tally,
  so a full run published twice and the second move failed on a file the first had taken.
- **A raising timer is silently unregistered**, which leaves the GUI open forever. Guard every timer step.
- **`bpy.ops.wm.splash_hide` does not exist** in 5.1, and `bpy.ops.screen.screenshot` has no `full` argument.
- **The source stage needs a live GUI host and network** (Quad Remesher trial licence reports `HostApp com
  failed` under `--background`, and `Cannot connect to internet` without a licence check). It is launched as a
  background job, never inside a tool call.
- **Stage 2b is mandatory.** A coarse retopo covers ~28% of its atlas; the bake leaves the rest black and every
  mip level averages it in. Skipping padding renders dark and blotchy while the log reads success.
- **`outfits.txt` is not a safe append target.** `ExportOutfitSet.ps1:120` overwrites it wholesale with
  `Set-Content`.

## Built, and not built

**Built and proven:** registry with a reproduction test, `--spec` ownership, `apply_spec` verification,
fail-closed item resolution, the seven gates, the fit's own check-count refusal, scoped re-fit, pose
snapshot/restore, three-hash inventory, publish-on-pass, retention, per-run workdir, `--list`, `--check`, and
the Blender panel with its own 15-check self-test plus two GUI draw verifications.

**Not built yet, declared in the registry so it cannot be forgotten:**

- `--from-fbx` runs the *existing* `run_clothes_source_remesh.ps1` and gates it, but the FBX→`Clothes Source`
  step is still by hand, so the manifest's FBX column says `PENDING`.
- `--make-base` (a bodies-only base, `base-M` / `base-F`) is designed and **not written**: it needs the
  collection-membership cross-check against the `_M`/`_F` suffixes, must keep `Clothes Source`, must call
  `preserve_orphans()`, and must assert both rigs at rest. Her spread must keep the +1.8 m offset it has, or
  every relative test stays green while the file is wrong.
- `--cut-apply <ids>` / `--cap-apply <id>`: `cut` measures and ranks but nothing acts on a candidate.
  `requires_aperture` and `apertures` are carried on the registry row and unused.
- The cuff detector needs an ordered ring enumerator plus a torso-distance test; `seat_cuff_rings` currently
  takes the second and third rings by index, which is a guess.
- The `Underwear` slot is declared with `placer=None` on purpose. Whether it sits like a shirt or like trousers
  has not been measured, and guessing produces a plausible, wrong fit.
