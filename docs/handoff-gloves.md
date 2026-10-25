# Handoff — glove placement (Fire_Mans_Gloves / Swat_Gloves), 2026-10-23

Everything here is measured on this repo's own builds unless marked otherwise. Numbers are from build logs in
`clothes-fit/build<N>/steps/04-fit/blender.log` and `report.txt`.

---

## 1. The objective

A repeatable pipeline that takes a **new** glove mesh and places it on both hands correctly, or close enough that a
sculpt is a small correction — then reproduces that sculpt exactly. `Swat_Gloves` is the tuned reference (frozen
placement + stored field); `Fire_Mans_Gloves` is the **unseen generality test** and must have no hand-tuned numbers
for the pipeline to be believable.

## 2. The loop you should be using (no full builds)

```powershell
python AgentScripts\preview_glove_placer.py --build <N> --no-render   # ~4.5 s: fit to the placer + refresh the blend
python AgentScripts\preview_glove_placer.py --build <N>               # ~26 s: + PNGs per hand
```

It runs `EquipClothesOnUmaBody.py --stop-after placer --stage-dir …`, keeps only the placer dump, renders
`both|left|right × front,top`, and **rebuilds `clothes-fit/build<N>/placer-preview/placer.blend`**.

- `--stop-after <stage>` ends the fit the moment that stage is dumped (`os._exit`, nothing saved). Stages: `source`,
  `placer`, `fingers`, `conform`, `hem`, `shell`, …
- The blend has one object per hand (`Glove_Placer_L`, `Glove_Placer_R`), **origin on each glove's own geometry**,
  `place_baseline` recorded, hand labels in-scene, and a `HOW_TO_REPORT` text block.
- Read an edit back with `python AgentScripts\solve_place_from_edit.py --build <N>` →
  `axis, degrees, shift mm, scale` per hand — the `glove_place` form.

**A full `pipeline.py --until fit` is only needed to check the gates**, and costs minutes plus a ~330 MB save.

### The rule: every placer update ends with this loop

Any change that can move the placement — `EquipClothesOnUmaBody.py`, the item's registry row, a re-source, a new
assembled blend — finishes with the loop below, not with the next full build. `placer.blend` is the artifact that
gets **looked at**, so a stale one is worse than none: it shows the previous hypothesis carrying this run's name.

```powershell
python AgentScripts\preview_glove_placer.py --build 159 --no-render   # ~4.5 s: fit -> dump -> blend
python AgentScripts\preview_glove_placer.py --build 159               # ~26 s:  + 6 PNGs
python AgentScripts\preview_glove_placer.py --build 159 --check       # 0 s: is the blend current? exit 1 if not
```

- **The blend is rebuilt on every run** from the dump just written, and a rebuild failure is now **fatal** — it used
  to print a parenthetical and leave the previous file in place, which is the one outcome this loop must not
  produce. A run ends with `blend: <path>  <timestamp>  fresh` or exits non-zero.
- **The run stamps itself into the file.** The placer's own `glove L:` / `glove R:` lines are written to
  `placer-preview/placer-run.json` and quoted in the blend's `HOW_TO_REPORT` text block, so the numbers in the file
  belong to the run that wrote it. (That note used to carry build 156's numbers, `roll -150/+15, scale 0.3248`,
  while build 159's placer said `-135/-165`.)
- `left-*.png` / `right-*.png` are named by the **body's** hand (x + is the body's left, §5.5). The old
  `x < 0 -> left` split labelled every per-hand shot with the other hand.
- **`--refresh-spec` is required after an `items.py` edit.** The fit reads the build's **frozen**
  `steps/04-fit/spec.json`, so flipping `glove_reflect` (or any row key) is invisible to the preview until the spec
  is regenerated — otherwise the only route is a full `--until fit`. It carries the spec's per-run flags
  (`skip_retopo`, `race`) across, so only registry keys can change, and prints every key it changed.
- `--check` compares the blend's mtime against everything that can change what it shows (`EquipClothesOnUmaBody.py`,
  `make_placer_blend.py`, the assembled blend, the spec) and exits 1 when stale. `--no-render` clears the PNGs too:
  an old picture beside a new blend is a picture of the previous placement.


## 3. Current state (build 159, 20:01 loop run)

```
glove L: 477 verts, scale 0.3246, roll +8 deg (per-hand),  handedness as authored (inside 64)
glove R: 476 verts, scale 0.3248, roll -9 deg (per-hand),  handedness as authored (inside 64)
glove handedness: no shell reflected
```

The roll is now **palm-forward** (+8.2 / -8.7°), not the sweep's ±165° — see §5.14. No mirror: the rig and the source
both face -y, so the split alone decides the hands. **The gates table below is the last FULL fit (build 159) and
predates all of this** — it was measured with the left shell reflected and at roll ±165, so it describes an older
placement. Re-run `pipeline.py --until fit` to move it.

| check | value |
|---|---|
| gates | **3 / 4** |
| no body through the cloth | 4 of 937 face centres (0.43 %) — **best so far**, limit 1.0 % |
| low penetration | 12 verts > 2 mm inside |
| stand-off | median 0.0263, **p95 0.0631 vs limit 0.060 — FAIL** |
| checks | 10/10 except stand-off |

`Fire_Mans_Gloves` registry row (`scripts/complete-asset/items.py`):

```python
"Fire_Mans_Gloves": dict(slot="Hands", median_allowed_m=0.060, shell_clear=False, poly_budget=1000,
                         glove_conform=True, source_method=False, glove_fingers=True,
                         glove_swap=True)
```

`glove_swap` = give each hand the farther cluster (the halves are assigned across) — **confirmed correct**. There is no
`glove_reflect`: reflecting the left shell put a right glove on the left hand, because that shell was already a left
glove. See §5.10 — the reflection was a fix for a report that came from a mislabelled render.

## 4. The glove chain, as it actually runs

| # | Pass | Where | Notes |
|---|---|---|---|
| 0 | bake object transform | `build_garment` | the pair sits at +0.47 X in the master |
| 1 | split by **connected island** | `glove_clusters` [:3260] | was a global X median — see §5.1 |
| 2 | assign a hand | `place_gloves` [:3615] | nearest mean X to the arm's mid-X; `glove_swap` inverts it |
| 3 | seat = cuff-rim centroid | `place_gloves` | 16 boundary vertices |
| 4 | aim = `rotation_difference(seat→farthest vertex, shoulder→hand)` | | the farthest vertex stands in for "the fingers" |
| 5 | scale = `hand_reach × glove_scale / extent` | | uniform; **0.3248** here, i.e. 3× smaller than authored |
| 6 | roll — `aim_glove_roll` [:3517] | | sweeps 24 angles, keeps fewest verts inside the body |
| 6b | handedness — per hand | `place_gloves` | reflected candidate, chosen by interpenetration, or forced by `glove_reflect` |
| 7 | `glove_place` frozen correction | | Swat only |
| 8 | `lengthen_glove_fingers` [:3495] | | nearest bone polyline within 45 mm, fade at the knuckle |
| 9 | `glove_conform` | `glove_conform.py` | push to 6 mm standoff, cap 28 mm, 24 smoothing, 3 face rounds |
| 10 | glove field | `apply_glove_field`/`capture_glove_field` | Swat only, per-island, refuses on mismatch |
| 11 | shell clear | | skipped for shells |
| 12 | winding / facing | | signed volume per island must be positive |
| 13 | weights | | nearest-bone from the body, 953/953, 32 groups |

## 5. Findings that cost builds — do not re-derive

1. **The split was a coordinate median; it severed an island.** `Fire_Mans_Gloves_source` islands are 263 + 259 verts,
   and **2 vertices** of one island sat below the global median X. Those 2 were handed to the other hand and dragged
   1.3 m, pulling 12 faces into a ribbon between the hands. The source shell was clean all along (max edge 244.9 mm,
   zero boundary edges). After the island split: max edge **52.0 mm**, 0 spurious long edges.
2. **The mirror plane matters.** Reflecting across each shell's **palm plane** is nearly a symmetry (gloves are flat):
   the finished render came out **byte-identical**. The plane must swap thumb↔pinky: normal =
   `(cuff→middle) × palm_normal`.
3. **The triple-product handedness measure is winding-dependent and cannot answer "which hand".** Reflecting a mesh
   *and* reversing its winding leaves `((m−c)×(t−c))·n` unchanged, so `probe_placer_handedness.py` reports the same
   sign for a correct pair and for a reflected shell. Treat its output as a winding check only.
4. **The interpenetration score is flat on this glove** — "inside 43" vs "inside 49" cannot tell a left glove from a
   right one. That is why `glove_reflect` (a human decision) exists — and why a human decision from a mislabelled
   picture is the most expensive input in this chain (§5.10).
5. **`render_fitted_glove.py` names shells by X, not by body hand.** On this rig `LeftHand` is at **x = +0.546**, so
   `left-*.png` shows the body's **right** hand and `right-*.png` the body's **left**. This mislabelled several
   reports. `make_placer_blend.py` labels correctly (and puts text labels in the scene).
6. **Cross-file vertex comparisons must be world space.** A fitted garment is parented to a rig with object scale
   0.01; comparing local coordinates read 11.3 m for a millimetre change (`probe_mirror_displacement.py` fixed).
7. **`bpy.ops.wm.append` renames on collision.** Appending `X` into a file that already has `X` produces `X.001`; a
   lookup by name then returns the original and the probe compares an object with itself (this produced a fake
   "0.0 mm" mirror result).
8. **`read_factory_settings` dies in this install** (addon `load_pre` handlers, `'Scene' object has no attribute
   'arp_debug_mode'`). Use `--factory-startup` and delete objects instead.
9. **`--glove-field-write` must not apply the field it is rewriting** — `apply_item_options` puts the row's
   `glove_field` back over any CLI value, so a recapture was inexpressible until the guard was added.
10. **`glove_reflect` was fixing a bug the mislabelled shots invented, and reflecting a correct glove is invisible
   in the numbers.** Build 159 was reported (correctly labelled blend) as "right hand has a right glove, left hand
   has a right glove", which reads as a duplicated pair needing a mirror. A reflection is a genuine chirality flip
   here — measured on the forced reflection, the left shell moves **149.6 mm median / 511.8 mm max**, so it is not
   the palm-plane symmetry of §5.2 — therefore a shell that still *looks right* after being mirrored was **already a
   left glove**. Removing `glove_reflect` left `glove_swap`'s assignment alone and the left-shell roll simply
   re-solved (−135 → **+165** deg, inside 49 → 46): same vertex count, 477. The row had been "the left one is still a
   right glove" ever since the swap was added, and that claim traces to `render_fitted_glove.py`'s `left-*.png`, which
   shows the body's **right** hand (§5.5). **Never decide handedness from an `x < 0`-split render**, and when a
   reflection "changes nothing", measure how far it moved before believing the mirror plane is the problem.

   **The source is a genuine mirrored pair — measured, not assumed.** `probe_glove_chirality.py` takes each shell's
   thumb side (the component of `thumb tip − cuff` perpendicular to `cuff → middle tip`) and compares the two:
   `(−0.79, −0.61, −0.04)` against `(+0.79, −0.61, −0.04)`, i.e. an exact mirror in X with the same thumb lean. So the
   pair must NEVER be mirrored as a pair, and `glove_swap=True` (which gives each hand the farther cluster) is the
   correct assignment. **What is still wrong on the left hand is not handedness**: the placed shells' thumb sides
   agree in sign with the body's own thumb direction on both hands (cos +0.31 / +0.30), and a 2 x 2 sweep
   (each source shell on each hand, best of 24 rolls) reaches **32 mm** on the thumb for *every* pairing — 32.3 / 32.9
   for the left and 32.9 / 32.3 for the right. A metric that is identical for a correct and a wrong pairing cannot be
   used to decide handedness, which is why the eye kept being the only oracle. The 32 mm is the **thumb tube being
   too short** (the scale basis, §6.3), and it is the next real defect.

11. **Rolling about the forearm axis IS rolling about the glove's own axis.** The aim quaternion maps the glove's
   `cuff → fingers` direction onto the arm axis, and `q R_d(θ) q⁻¹ = R_q(d)(θ)`, so `quat @ R_direction(θ)` equals
   `R_axis(θ) @ quat`. Measured: `--glove-roll-axis own` vs `arm` produced different dumps but finger coverage
   identical to the millimetre, at all 12 angles. Do not try to fix a bad roll by changing the axis.

12. **The thumb gap is not a proxy for the eye — and that is measured, not an opinion.** Left thumb: **47.7 mm**
   (87 % of the bone bare) at the baseline placement, **15.2 mm** after `roll 90 + 30 mm proximal`. A 3× better
   number, and the render is *worse*: the glove slides up the wrist and the fingers come out (L04 26 mm). The
   clinching control is on the other hand — the **right** hand reads *correct by eye* at **48.6 mm / 87 % bare**,
   the same numbers as the "wrong" left. Use `probe_glove_coverage.py` to prove a thumb is BARE, never to choose a
   placement. Scale is no better: sweeping `glove_scale_l` 1.06 → 1.45 with the right hand frozen bottoms out at
   15.5 mm thumb / 16 mm fingers at 1.25, then degrades both.

13. **A row key beats the CLI for the per-hand glove values, too.** With `glove_roll_l=90` in the row, sweeps at
   `--glove-roll-l 60/120/165` returned *identical* dumps at every value, because `apply_item_options` writes the
   row's value over the parsed one — the §5.9 `glove_field` trap in per-hand clothing. Clear the row key before
   sweeping a flag; the row is the record, the flag is not.

14. **The rig and the source both face -y, so the roll is not a free parameter — and the sweep was choosing
   back-to-front.** The character faces **-y** in the master UMA blend (its left is **+x**: `LeftHand` 0.546,
   `LeftFoot` +0.169, `RightFoot` -0.158), and the glove source's **palm sides already face -y**. Measured: after
   the aim, the glove's palm normal is `(+0.10, -0.99, +0.10)` on the left and `(-0.10, -0.99, +0.11)` on the right
   — already -y. So the correct roll is **+8.2 / -8.7°**, while the "fewest vertices inside the body" sweep chose
   **+165 / -165°**, i.e. it turned both gloves nearly **back-to-front**. That is what "it is the wrong glove" looks
   like when the shell is in fact the right one, and it is §6.6 confirmed: the interpenetration score is flat and
   picks garbage. Keep the palm normal, not the score.

## 5b. Per-hand placement (added 2026-10-23)

The placer applies ONE rule, mirrored. That is only right when the two halves are identical meshes, and they are not
(477 v / 476 v). Each of these exists as a CLI flag **and** a row key, so one hand can be corrected while the other
keeps exactly its placement:

| row key | flag | meaning |
|---|---|---|
| `glove_roll_l` / `_r` | `--glove-roll-l/-r` | roll for that hand only, applied as given (no sign mirroring) |
| `glove_place_l` / `_r` | `--glove-place-l/-r` | the 7-number `glove_place` form, for that hand only |
| `glove_scale_l` / `_r` | `--glove-scale-l/-r` | size multiplier for that hand only |

Verified: `--glove-roll-l 90` moves the left glove **171 mm max** and the right **0.0000 m** (bit-identical dump).
`solve_place_from_edit.py` prints the ready-to-paste `glove_place_l=` / `glove_place_r=` lines, and the placer log
marks the hand `(per-hand)` so a run says which values it used. The row is currently **baseline** on both hands:
the automated left-hand attempts are recorded in §5.12 and none of them is a fix.


## 6. Open work, in priority order

1. ~~**Confirm the handedness/assignment row.**~~ **Resolved (2026-10-23 19:22, confirmed 19:33).** The eye report
   was "right hand right glove, left hand right glove"; the left shell was being mirrored and was already a left
   glove, so `glove_reflect="L"` was removed and `glove_swap=True` kept (§5.10). The source is a genuine mirrored
   pair and the assignment is correct. What is left is **placement**, and it now has per-hand knobs (§5b).
2. **Stand-off gate** — p95 0.0631 vs 0.060. The conform now pushes slightly too far. Candidates:
   `glove_standoff`/`glove_max_move` on the row, or the finger pass running *before* the conform (its 28 mm shifts
   are then smoothed away — measured: enabling `glove_fingers` changed nothing).
3. **The left hand's placement — the eye's call.** The left glove is the one thing the numbers cannot settle: its
   thumb gap (47.7 mm / 87 % bare) is *identical* to the right hand's, which reads correct by eye (§5.12). Move
   `Glove_Placer_L` in `placer.blend`, run `solve_place_from_edit.py`, paste `glove_place_l` / `glove_roll_l`. The
   automated attempts (roll 90, 30 mm proximal, `glove_scale_l` 1.06–1.45) are measured in §5.12 and are not fixes.
   The structural suspect remains the **scale basis**: one uniform `reach/extent` = 0.3248 from ONE extreme point,
   and `lengthen_glove_fingers` reaches the thumb with only 15 vertices (`L05 +27 mm`) against 57–97 per finger.
4. **The aim landmark (row 4).** `seat → farthest vertex` is a stand-in for "the fingers"; on this shell the farthest
   point is a fingertip of a differently-proportioned hand. The placer frames show the shell sitting *past* the
   fingertips on both hands, which points here rather than at the roll.
5. **Swat_Gloves.** Its field covers one island only (521 of 1043 verts); the other hand runs on the raw conform and
   the item sits at 2.73–2.83 % poke-through (pre-existing; build 135 = 2.73 %, build 151 = 2.83 %). To reproduce the
   sculpt on both hands the second island needs a field too — captured, or mirrored from the first.
6. **Roll of ±135–165°** looks like "upside down" being chosen by a flat score. Re-check once the assignment is
   settled.

## 7. Files

| Path | What |
|---|---|
| `scripts/blender/EquipClothesOnUmaBody.py` | the fit; `place_gloves` [:3576], `aim_glove_roll` [:3517], `glove_clusters` [:3260], `_glove_shells/_tips/_handedness` [:3224+], `dump_stage` + `--stop-after` |
| `scripts/blender/glove_conform.py` | standoff/cap defaults 6 mm / 28 mm (raised from 3/20 using Swat's measurements) |
| `scripts/blender/glove_field.py`, `glove_snap.py` | stored per-vertex field, reference snap |
| `scripts/complete-asset/items.py` | registry rows; `Swat_Gloves` (frozen placement + field), `Fire_Mans_Gloves` (the test) |
| `scripts/complete-asset/pipeline.py` | stages source→cut→assemble→fit→skin→render→publish |
| `AgentScripts/preview_glove_placer.py` | **the loop** (fit-to-placer + shots + blend); `--check` freshness gate, `--refresh-spec` for a registry edit |
| `AgentScripts/make_placer_blend.py` | editable per-hand blend, geometry origins, labels, and the run record stamped into `HOW_TO_REPORT` |
| `AgentScripts/solve_place_from_edit.py` | edit → `axis, deg, shift, scale` per hand |
| `AgentScripts/probe_placer_handedness.py` | winding check (see §5.3 — not a handedness test) |
| `AgentScripts/probe_glove_split.py` | does an island straddle the median |
| `AgentScripts/probe_glove_coverage.py` | per-finger gap from the body's finger bones to the placed cloth — how a BARE thumb is measured |
| `AgentScripts/probe_glove_chirality.py` | thumb-side test on any stage dump (source or placed): mirror pair vs duplicate, no winding involved |
| `AgentScripts/probe_spikes.py` | edge-length outliers, with object names + `--only` |
| `AgentScripts/probe_mirror_displacement.py` | world-space per-vertex delta between two builds |
| `AgentScripts/compare_glove_builds.py` | two builds' shells in one frame, two colours |

## 8. Verify state before trusting this document

```powershell
python scripts\complete-asset\selfcheck.py        # last run: 74/74 PASS
python AgentScripts\preview_glove_placer.py --build 159 --no-render
python AgentScripts\preview_glove_placer.py --build 159 --check   # exit 0 = the blend matches the code
```

**Untested as of this handoff:** nothing in the loop. Verified end to end after writing this document:
`preview_glove_placer.py --build 159 --no-render` ran fit → dump → blend in **4.1 s** and wrote
`clothes-fit/build159/placer-preview/placer.blend` (6 objects). The full version with shots measured **23–24 s**.

**Re-verified 2026-10-23 19:15** after adding `--check` / `--refresh-spec` / the run record: full run **26.4 s**,
`--no-render` run **4.5 s**, `--check` exits 1 on a stale blend and 0 after a run, and `--refresh-spec` on the
current row prints `no change` and leaves `spec.json` byte-identical.

**Re-verified 2026-10-23 19:22** after the handedness fix (§5.10, `glove_reflect` removed): full run **25.6 s**,
placer pass 1.6 s, `glove L: ... roll +165 deg, handedness as authored (inside 46)`, no shell reflected;
`selfcheck.py` 74/74 PASS. The gates table in §3 predates this and needs a full `--until fit` to move.

**Re-verified 2026-10-23 19:44** after adding per-hand placement (§5b): baseline restored on the row, full run
**25.5 s**, `roll +165` / `−165`, `inside 46` / `43`, `--check` FRESH. The per-hand path was proven by
`--glove-roll-l 90`: left moved **171 mm max**, right **0.0000 m**.
