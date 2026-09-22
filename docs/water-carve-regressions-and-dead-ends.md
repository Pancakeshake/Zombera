# Water carve — regressions, dead ends and measurement traps

A running record of things that were **tried and did not work**, things that were **measured wrongly**, and
**regressions introduced and reverted**, so none of them is re-attempted or re-litigated.

Written 2026-09-21 after a long session on the river/lake carve. Every entry cites the measurement that settled it.
Where a number is quoted it came from a real build, not an estimate.

**How to use this:** before changing anything in the river/lake carve, search this file for the thing you are about to
do. Four separate approaches below looked obviously correct and were wrong, and two of them were shipped before the
measurement caught them.

---

## 1. Regressions introduced (and reverted)

### 1.1 Shoulder envelope retune — BROKE THE BUILD

**Changed** `RiverCarveTuning.asset`: `maxBankShoulderMeters` 48 → 96, `maxBankSlopeDegrees` 14 → 30.

**Why it looked right.** `ResolveSlopeAwareBankShoulder` computes `needed = 1.5 * drop / tan(limitDegrees)`, so at
14 degrees the shoulder must be **6.0 x the drop** it carries. With a 48 m ceiling that can only ever carry 8 m of
drop, and the probe reported `shoulderFit cappedControls=19/23`. Both values were also at the low end of their own
serialized ranges (slope allows 1..45, ceiling 0..200). The retune moved the numbers exactly as predicted:
`cappedControls 19/23 -> 2/23`, `widest 48 -> 96 m`, `atShoulderEdgeMaxDelta 33.35 -> 8.55 m`,
`terrainBelowSurfaceOutsideRibbon dry 4172 -> 2599`.

**What it actually did.** On an **authored** river it produced **526 `EdgeMismatch` issues and `ok=false`** — the
build failed outright. `measured 3.89m limit 19.50m` at hundreds of controls means the ground met the water only
~4-11 m from the centreline instead of 19.5 m, i.e. the carved trench came out far NARROWER than the ribbon.

**Why it was missed.** The retune was verified against an **invented** river and never re-tested against an
**authored** one. The two take different paths and only the authored one broke.

**Reverted** to 48 / 14. With the revert: `ok=true`, `footprintIssues=6`.

**Lesson:** any retune of `RiverCarveTuning.asset` must be verified with the AUTHORED course set, not only with an
invented one. `capLimited` going down is not evidence of improvement.

---

## 2. Approaches that did not work

### 2.1 Local surface gradient for river flow — SATURATES INTO A STEP FUNCTION

**Idea:** flow speed should follow the water's own steepness. Open-channel flow goes roughly as `sqrt(energySlope)`,
so take `sqrt(localSlope)` and clamp to the profile's min/max window, normalised against `MaxDownstreamGrade`.

**Result — measured on seed 1:**
`flowProfile m/s: 4.00 0.75 0.75 0.75 0.75 0.75 0.75 0.75`

Every station pinned to an end of the window. A terrain-following surface is **near-flat almost everywhere with rare
cascades**, so `slope` is either far below the normalisation point or far above it. The result is a step function —
worse than the linear index ramp it replaced.

**What worked instead:** place the speed by **cumulative fall** as a fraction of the reach's own total fall.
`t = (sourceY - pointY) / totalFall`, speed `= lerp(min, max, t)`. It cannot saturate, because it spans the window by
construction between source and mouth, and its RATE still tracks the terrain — a steep section gains speed quickly, a
flat one barely at all. Measured: `0.75 2.84 2.85 3.15 3.17 3.17 3.17 4.00`.

**Lesson:** a normalisation anchored on a profile LIMIT (`MaxDownstreamGrade`) is not anchored on the actual
distribution. If a rule must span a window, build it so it spans the window by construction.

### 2.2 Bounding lake concealment by the actual rise — WRONG DIAGNOSIS

**Idea:** the rendered ribbon was 19.8% / 20.0% buried along its EDGE lanes with a worst case of 13.63 m, against a
designed `edgeBurialMeters` of 4. Bound the concealment by how far the ground actually rises instead of a fixed band.

**Killed by reading `InlandWaterFootprintPlan.Edge.cs`.** `ResolveConcealedEdge` is **deliberately 0.5 m** — *"THE
WIDTH CONTRACT WINS... 0.5 m a side for a 40 m ribbon over a 39 m opening"* — and its comment records that a
fraction-based band once concealed 9.78 m a side and collapsed the waterline to 10.2 m under a 40 m ribbon, so the
carve never dug the width the water drew. The proposal would have re-introduced a variant of exactly that bug.

**Correct reading:** the edge burial is the **bank rising outside the carved opening**, which lives in the carve chain
(`Edge.cs` / `BankSeal.cs` / `Shoulder.cs` / `Core.cs`), not in the concealed band.

### 2.3 Making `EnforceTerrainLevel` two-sided — DID NOT REACH THE LEVELS, MADE `dry` WORSE

**Idea.** `EnforceTerrainLevel` is named for re-imposing the terrain level but implements half of it: a control below
`ground - ditch - allowance` is lifted, and one ABOVE it is left alone. The authored river's first twenty controls all
sat at one constant `levelY = 120.96` while the ground beneath ran 95-107, and the probe had been printing
`worstSurfaceAboveTerrainFloorMeters=23.21` all along. Clamping to a band either side of `ground - ditch` looked like
the missing half.

**Result — reverted.** The clamp `Mathf.Clamp(level, floor, ceiling)` moved 1480 controls (against 70 for the
one-sided version) and **left every one of those twenty controls at 120.96 anyway**, because at the point
`EnforceTerrainLevel` runs the field has just been restored from `preCarveHeights` and `SampleCenterlineGround` returns
the ORIGINAL terrain, so the band it builds is nowhere near the observed level. The cost was real:

| metric | before | after |
|---|---|---|
| `terrainBelowSurfaceOutsideRibbon dry` | 2599 | **8111** |
| `facetSteps` | 756 / 10632 | 2157 / 17760 |
| `releveled` | 70 controls | 1480 controls |

Lowering levels wholesale pushes far more water proud of dry ground, which is the opposite of the intent. Reverted to
the one-sided form.

**Lesson:** `worstSurfaceAboveTerrainFloorMeters` is computed against `SurfaceFloorWorldY`, which is **not** the same
quantity `EnforceTerrainLevel` samples — so a fix aimed at that number has to build the same band the number was built
from, not a fresh one from `SampleCenterlineGround`.

### 2.4 Where the coincident cluster came from — ROOT CAUSE FOUND: a guard that was never switched on

**CONFIRMED.** The thirteen repair-inserted controls inside a ~10 m span at (1515, 5811) were caused by
`InlandWaterFootprintPlan.RepairInsertMinGapMeters` being **declared, documented and read, but assigned NOWHERE in the
repository**. It therefore defaulted to `0f`, `HasRoomForInsert` returned `true` unconditionally, and the runaway the
property exists to prevent happened on every build.

Its own documentation describes the identical symptom — *"147 controls inside a 40 m circle at 0.27-4.55 m spacing,
every one of them Inserted, and the circular pond the whole cluster carved at the mouth"* — and prescribes the value:
**half a planning cell**, because *"two controls 15 m apart still describe two different stations on either side of a
15 m raster cell, so splitting that gap is real work and must stay allowed; an insert 0.3 m from its neighbour changes
no excavated cell at all"*, and because *"a gap can be split once and then never again, so the set cannot run away."*

**Fix:** assign `result.RepairInsertMinGapMeters = field.CellSize * 0.5f` in `InlandWaterFootprintPlan.Build`, before
`AddRivers`, since the adaptive and lake passes insert through the same guarded path. `InsertPoint`
(`Adaptive.cs:89`) is the ONLY repair insertion site and it sits after the guard; the other `Points.Insert`
(`Adaptive.cs:283`, `RefineLongSegments`) is build-time gap halving that converges and is not the runaway.

**NOT YET VERIFIED — no build has run since.** A Unity restart is required (see §8).

**Still open:** whether this also accounts for the ground sitting 18-23 m below the bed at those controls. The
cross-section interpolation hypothesis below remains the candidate for that, and it is now cheaper to test, because
the cluster it would have to explain should no longer be there.


### 2.5 Treating the river mouth as "8 m below sea level" — PROBE BUG, NOT A WORLD BUG

`RiverWaterLiveProbe` reported `terminalGroundY=-8.00 mouthAtSeaLevel=OFF` while its own elevation section reported
`worstMouthDeltaFromSeaLevel=0.0000 atSeaLevel=OK` about the same course.

**Cause:** the rivers section sampled the **last** control of the raw polyline. The router deliberately appends a
control one rendered half-width **inside the sea** so the ribbon overlaps the ocean instead of stopping at it — so its
ground is below sea level **by design**. Fixed to resolve the last control still on land, and to label the terminal
separately.

**Lesson:** when two diagnostics disagree about the same quantity, suspect the diagnostics before the world.

---

## 3. Measurement traps (my own instrumentation lying)

### 3.1 `TerrainData.GetInterpolatedHeight` is measured from the terrain's BASE

Reported **`buriedUnderTerrain=100.0% worstBurialMeters=205.86`** for the river. Both were wrong. The terrain base sits
at y = -200 and `GetInterpolatedHeight` returns height **above that base**, so every vertex looked ~200 m buried. The
true figure was 13.4%. Always `terrain.transform.position.y + GetInterpolatedHeight(...)`.

### 3.2 A stride divisible by 3 samples exactly one ribbon lane

`river-clip` first stepped vertex indices by a multiple of three to preserve `v % 3` as the lane. Any such stride lands
on `v % 3 == 0` **forever**, so the centre and right lanes read **nothing** and the probe reported a confident
`CENTRE buried=0/0 (0.0%)`. Step by whole TRIPLES and take all three lanes of each.

### 3.3 A "worst case" cannot be sampled

Fixed to step whole triples, the probe then reported worst edge burial of **4.44 m** — against the **13.63 m** an
exhaustive pass had already measured. The worst case is a **rare outlier**, which is exactly what striding steps over.
The probe is now exhaustive (`samples=31869/500000`) and reproduces the dense figures exactly.

### 3.4 `aboveFloor` from a POST-carve footprint does not mean "the clamp raised it"

`SurfaceFloorWorldY` is set by `ApplyBaseLevels` to `ground - ditchDepth`, equal to the level. `EnforceTerrainLevel`
**only ever raises** (`if (point.SurfaceWorldY >= floor) continue;`) and samples the **current** field, which after
carve passes is the **carved** ground. So in a post-carve dump `aboveFloor > 0` means only *"the carve dug below this
control's level"* — it is NOT evidence of a raised level. Reading it the other way sent this session down a false trail.

### 3.5 A stale mesh reads as a working one — and as a broken material

An inspection reported `material=NULL shader=NULL` and `verts=8814`. Both were products of a **stale mesh**: after a
clean rebuild the same renderer carried `ZomberaRiverRuntime` / `Zombera/Water/URP Water` and `verts=31869`. Note
`RiverWaterLiveProbe.QueueBuildAndProbe` runs with `prerequisitesOnly: true` — a **different entry point** that does not
reach the water-surface stage, so a probe-only reading can describe a mesh from a previous build.

### 3.6 Comparing renders across builds without a controlled rebuild

`atShoulderEdgeMaxDelta` and similar improve or worsen with whatever else changed. Only compare two builds that differ
by exactly one variable.

---

## 4. Fixes that DID work (do not re-litigate)

| Fix | Evidence |
|---|---|
| Render subdivision split from the carve's (new `riverRenderSubdivisionCount`, 1 -> 3) | river mesh 8,814 -> 31,869 verts; chevrons and the overhead "dashes" both gone |
| Render inputs added to `FingerprintInlandRequest` | before: a render-only edit left the hash identical and the inland build was **silently skipped**; after: `verts 159358 -> 194611` |
| Flow from cumulative fall (2.2 above) | `0.75 2.84 2.85 3.15 3.17 3.17 3.17 4.00` |
| Reconciler live-host guard (`previous.MeshHost != null \|\| candidate.Host == null`) | an unchanged body's host was destroyed by `EnsureGeneratedFolder` and then again by `DestroyHost`, leaving a registered, queryable, **invisible** body. Both arms are needed: the second preserves the mesh-less idempotency case |
| `MaterializeMesh` null-material warning | a host with no material used to render silently as non-water |
| Probe mouth resolution (2.3) | both mouth checks now agree |
| `river-clip` probe, exhaustive and lane-split | separates designed edge concealment from a real centre clip |

---

## 5. Open defects, with current understanding

1. **The carve over-excavates the trench.** `ApplyBaseLevels` sets `level = floor = SampleCenterlineGround - ditchDepth`
   (5 m), so the level IS terrain-following (`FollowTerrain = True`; the grade clamp is correctly skipped). Measured
   `level - postCarveGround = +34.41 m`, which is ~39 m of extra trench. This is the failure `Core.cs` already
   documents: *"every pass carved to a level the previous pass had pushed down, and the lowering COMPOUNDED with
   nothing to stop it ... the worst 141.57 m at the opening edge ... which is the tunnel that was visible in the
   terrain."* `EnforceTerrainLevel` is wired (`CarveWaterFeaturesStage.cs:452`, `:509`) and only raises.
2. **The dark perpendicular fins along the banks are TERRAIN, not water.** Proven by hiding all 144 terrain tiles: the
   fins vanish and the water alone has none. They are near-vertical carved bank facets catching no light, matching
   `facetSteps=756/10632`, `worstAdjacentRiseMeters=23.54` between adjacent 1.95 m samples, `worstDryBankSlopeDeg=85.4`.
   That is the **15 m planning raster staircase surviving into the baked heightmap** — the same thing
   `CarveWaterFeatures` warns about: *"a 39 m waterline opening is 2.6 cells wide on a 15 m planning raster."*
   The water shader also rules water out: `ZWrite On` + `ZTest LEqual` in the Transparent queue with **no depth
   `clip()`**, so ribbon geometry behind terrain is rejected rather than drawn.
3. **A bit-identical flat level over ~2 km of falling ground.** `levelY = 125.12` across controls 2-11 (measured to
   the printed precision, not approximately) while post-carve `groundY` runs 90.7-123.1.
   `ApplyBaseLevels` sets `level = SampleCenterlineGround(field, point) - ditchDepth` at FOOTPRINT BUILD time, when the
   field is still pre-carve — so `level + 5 = 130.12` is the **pre-carve** centreline ground along those controls, and
   it is flat to two decimals across roughly 2 km. Natural terrain is not bit-identical flat over that distance, so
   something froze it: a city pad plateau is the leading hypothesis, but **this is NOT yet verified** — the pads this
   build logged interacting with water are at (5210,6766), (2895,4555), (2607,2993) and (1894,6003), and none of them
   is near controls 2-11, which span (6447,5555) to (8394,4935). Confirm before acting on it: find what froze that
   ground, rather than assuming a pad.
4. **The river's source sits on a pad.** `source=auto-selected high inland cell` at (6082,5978) with a pad 51 m away at
   (6046,5929) — the "it terminates at a pad, not a lake" symptom. Absent authored courses the solver INVENTs a river,
   and its source is whatever high inland cell it finds.

---

## 5b. Source-cascade dump — four findings (2026-09-21, authored seed-1 river)

Columns: `levelY` = fitted surface, `floorY` = `SurfaceFloorWorldY`, `groundY`/`gL`/`gR` = post-carve field at centre and
+/- one rendered half-width, `bedY` = `level - RequestedBedClearanceMeters`, `digPastBed` = `bedY - groundY`.

```
   i        centerXZ   levelY    floorY   groundY      gL      g0      gR      bedY   digPastBed
   0     2125,  5586    120.96       n/a    107.28  114.94  107.28   99.38    118.96       11.67  Source, LakeConnection
   1     1943,  5633    120.96       n/a     95.56  102.42   95.56   99.24    118.96       23.40  MajorBend
   2     1522,  5814    120.96     97.75    100.11  101.06  100.11  101.87    118.96       18.85  MajorBend
   7     1513,  5810    120.96       n/a     99.87   99.73   99.87   97.59    118.96       19.09  Inserted
  19     1521,  5811    120.96       n/a     99.96  103.07   99.96  103.46    118.96       19.00  Inserted
```

**5b.1 The water stands 12-23 m ABOVE the natural ground — it is NOT a canyon.** `bedY` is a constant 118.96 and the
field is at 95-107, which reads like over-digging until you see the commit:
`HydrologyInlandCarver.cs:1045` is `field.WorldHeights[i] = Mathf.Min(field.WorldHeights[i], dug)`. **The dig only ever
LOWERS.** A cell whose natural ground is already below the bed target is left exactly where it was, so a field at 100
under a bed target of 118.96 is untouched natural ground, not an excavated trench. The earlier "canyon" reading of this
number was wrong in the same way twice over.

So the defect is the opposite of what it looked like: **the fitted level is 12-23 m higher than the terrain it occupies**,
and nothing lowers it. `EnforceTerrainLevel` cannot: it only ever RAISES (`if (point.SurfaceWorldY >= floor) continue;`),
so a level that is too HIGH passes straight through it. Whether the rule should be two-sided, or whether the level
should never have got there, is the open question — and see 5b.3, which says these levels are not the terrain-following
rule at all.

**5b.1b What dig depth is NOT.** Do not go looking for the extra depth in the dig target: `ResolveDigTarget` is a thin
adapter onto `RiverCrossSection.Evaluate`, and the bed band holds the configured clearance. The extra height is in the
LEVEL, not the bed.

**5b.2 Repair inserts a degenerate control cluster.** Controls 7-19 all sit within ~10 m of (1515, 5811) — thirteen
controls stacked on one spot, every one `Inserted`. Thirteen overlapping cross-sections dig the same cell. Any fix to
5b.1 must be checked against this, because a cluster will defeat a per-control depth rule.

**5b.3 `SurfaceFloorWorldY` is `-Infinity` for 18 of the 20 controls.** `ApplyBaseLevels` sets that field for EVERY
terrain-following control, so these were never touched by it: their constant `levelY = 120.96` came from
`RepairRenderedRibbon`, not from the terrain-following rule. The grade clamp is correctly skipped and the terrain-floor
lift correctly runs — neither explains this. **Repair is where the levels in this reach come from.**

**5b.4 A linked lake and river disagree by 25.4 m at the junction.** Control 0 is `Source, LakeConnection` at level
120.96; the authored lake is at 95.5. Lakes take their AUTHORED level (`ResolveLakeSurfaceWorldY`) while rivers are
overridden to `ground - ditchDepth`, so the two rules can put a linked pair tens of metres apart with no step or
waterfall between them. Partly an authoring choice (the lake site's suggested 95.5 was the ring minimum over +/-343 m,
and a 200 m ring's own minimum is higher), but the asymmetry is systematic and will recur on every authored pair.

---

## 5c. Design directive — rivers at city pads (from the project owner)

**A river crossing a city pad is ACCEPTABLE, provided it follows where the pad's roads are being placed.** This
reverses the earlier "route the river around the pad's hard envelope" assumption, and it matters because the pad
interaction is currently what pins a river's level flat and forces both the deep trench and the raised plateau
(`City pad at (5210,6766) sat 83.5 m below the water; raising plateau 150.5 -> 234.0 m`).

Consequences to build toward, not yet built:

- `HydrologyPadRouting` presently treats a pad as an obstacle to route around. It should instead treat the pad's ROAD
  CORRIDORS as the preferred channel where the river must cross.
- A river aligned to a road corridor inherits that road's already-graded level, which removes the flat-level/deep-trench
  pair at its source rather than mitigating it afterwards.
- Bridge and crossing geometry then has a single shared centreline to bind to, instead of the road and the river each
  having their own.

---

## 6. Persistence — RESOLVED (2026-09-21)

The blocker below is fixed. Authored courses now live in a **project asset**, so they survive a domain reload, an
editor restart and a world reset.

**What was built**

| piece | role |
|---|---|
| `WorldRiverCourseAsset` (new) | `ScriptableObject` holding the courses, at a conventional path: `Assets/02_Shared/ScriptableObjects/World/Water/AuthoredWaterCourses.asset` |
| `WorldRiverCourseSource.PersistentAsset` | the source falls back to the asset **only when it holds no courses of its own** |
| `WorldRiverCourseSource.ClearCourses/RemoveCourseAt/RemoveCourse` | removal, which the API lacked - a source accumulated a stale course on every authoring call, and persisted together they made a set nobody intended |
| `WorldRiverCoursePersistMenu` | `Tools ▸ World ▸ Water ▸ Save / Load / Report` |
| `WorldBuilderStackProvisioner.EnsureAuthoredCourseAsset` | **re-links the source to the asset whenever the stack is provisioned** |

**Why that last row is load-bearing.** The source is a component of the world stack, and the stack is a **scene object
the pipeline recreates** - so its serialized reference to the asset dies with it. Without the provisioner re-finding
the asset by convention, the asset would exist, be correct, and never be read. That is the difference between storing
the data and persisting it.

**The source's own courses always win.** Persisting is an explicit act, never a side effect of reading or building, so
a build can never overwrite the saved set with whatever happened to be in memory. A course edited in the scene is
never silently replaced by a stale asset, and a test can build a source in memory with no asset at all.

**Verified end to end**

```
AFTER a domain reload:
  asset on disk = Assets/02_Shared/ScriptableObjects/World/Water/AuthoredWaterCourses.asset
  asset holds 1 course: 'Seed 1 Lake' closed=True points=48
  source 'WorldBuilderStack' linkedAsset=yes
  BuildRiverCourses() -> 1 usable course [lake]
build: lakes=1, Lake bowl: lowered 3559 cell(s)
```

A fresh source with no courses of its own also falls back correctly (`readingFromAsset=True`).

**One correction to a claim made earlier in this file:** a domain reload does *not* by itself destroy scene-authored
courses. Unity keeps the open scene in memory across a reload, and the source's own courses survived several. What
actually destroyed them was **the pipeline recreating the world stack on a world reset**, which replaces the component
outright. The asset fixes that too, which is why the provisioner hook matters more than the asset alone.

---

## 6b. The original note, kept for context

Until 2026-09-21 the authored courses lived only on `WorldRiverCourseSource` as **serialized scene data**, and the
world scene is `World_Gen.unity` - never saved, ~1.7 GB, fully regenerated. Consequences observed repeatedly:

- the authored lake and river vanished between runs, so `lakes=0` kept returning and the solver fell back to inventing
  a river from a high inland cell;
- a suite of hand-placed cameras vanished;
- every carve experiment had to be re-authored from scratch before it could be tested, which is why the same lake was
  injected by hand a dozen times in one session.

The three options that were considered, and which one was taken:

1. **Asset-backed courses** — a `ScriptableObject` holding the courses that `WorldRiverCourseSource` reads when its own
   list is empty. Assets save normally and the authored set becomes diffable. **THIS IS WHAT WAS BUILT - see §6.**
2. A dedicated authoring scene holding the water stack and the courses, kept separate from `World_Gen`. Not needed
   once the asset existed, and it would have added a scene to keep in sync.
3. Save `World_Gen.unity` — rejected: ~1.7 GB, fully regenerated, and a single accidental save is expensive.

---

## 7. Lake carve — what worked, and the two traps it exposed (2026-09-21)

### 7.1 A lake CAN be carved away from pads

Authored a closed 4-point lake course at **(3642.9, 5700.0)**, half-extent 200 m, surface 111.9 m. Result:
`lakes=1`, `bodies lake=1`, a flat bed at 107.88 m with the water 4 m above it and a rim rising to ~138 m. The
site came from the pad-aware `lake-site` probe (see §9.4).

### 7.2 `bankFreeboardMeters: 0` had disabled the bank seal for BOTH rivers and lakes

`SealFeatureBanks` gates on `if (freeboard <= 0f) continue;`, and `RiverCarveTuning.asset` shipped
`bankFreeboardMeters: 0`. `HydrologyProfile.InlandWaterBankFreeboardMeters` is
`riverCarveTuning != null ? riverCarveTuning.BankFreeboardMeters : DefaultBankFreeboardMeters` with a default of
**1 m**, so the asset was overriding the profile's own documented default with a value that switches the pass off.

Nothing said so. The stage logs only when `sealedCells > 0`, so the seal was **silently inert** — and its log message
claims it makes *"the water's edge meet rising ground instead of stopping in the air"*, which was not happening.
Restoring `bankFreeboardMeters: 1` produced, in one build:

| seal | cells |
|---|---|
| lake end cuts (`SealLakeEnds`, never gated on freeboard) | 117 |
| **river banks (`SealRiverBanks`)** | **1018 ← had always been 0** |
| lake shores (`SealLakeShores`, new) | 57 |

**A pass that logs only on success cannot be distinguished from a pass that is switched off.** Worth a
`sealed=0 because freeboard=0` diagnostic.

### 7.3 `SealLakeShores` added — a lake had no rim at all

`SealRiverBanks` skips every non-river feature (`!feature.IsRiver`), so a lake's level plane simply stopped in the
air wherever the ground outside its spline was lower. Measured on the authored lake: only **46 of 100** perimeter
stations had ground above the water, worst deficit **13.98 m**, growing to 22.63 m at +60 m — a lake dropped onto a
hillside. `SealLakeShores` mirrors `SealRiverBanks` (lakes instead of rivers, same `SealFeatureBanks` core) and runs
beside it. It lifted the figure to **72 of 100**.

### 7.4 The lake-site probe is now pad-aware, with a second tier

Reads `HydrologyPlan.PadProtectionMask` (the raster that actually rejects a lake, not a distance to a pad centre)
and reports metres of clearance per candidate. Its basin test alone could not solve this map: there are exactly
**2 natural basins in 12 km** and both sit within ~250 m of the pad at (1894, 6003), so "natural basin AND pad
clearance" is a conjunction with NO solution. A `carved-shelf` tier now ranks pad-free land by excavation cost with
no bowl requirement. Its 22 m relief ceiling had to stop being a *filter* — on a map running -80…1049 m it returned
zero candidates. Chosen site: 64.0 m relief, **685.7 m pad clearance**.

### 7.5 ROOT CAUSE FOUND — a circular outline collapses to a 2-point spine at half the radius

The owner's report: *"it needs to be carved more like a circle/bowl, it's like a ring right now."* Measured radial
profile of the carved ground, water at 111.9 m:

```
   r(m)     min   minGround-water
      0   114.92    +3.02   ← centre is ABOVE the water
     80   112.91    +1.01   ← still above
    120   107.69    -4.21   ← below only from here
    200   106.61    -5.29
    340    91.11   -20.79
```

The centre is dry and the digging is an annulus. Cause, dumped from the rebuilt footprint:

```
plan lake:     outline=24 points  basinCells=550  surfaceY=111.90
footprint:     feature[1] kind=Lake points=2
               p0 xz=(3468,5697)  wetHalf=95.8  shoreHalf=91.8  bedHalf=59.8
               p1 xz=(3818,5703)  wetHalf=95.8  shoreHalf=91.8  bedHalf=59.8
```

**A 24-point circle of radius 200 m is fitted to a 2-point straight spine 350 m long with a uniform half-width of
95.8 m — under half the authored radius.** The carve digs a 350 x 192 m stadium through the middle of the authored
400 m circle and never touches the rest of it. That is the ring.

**The same collapse is why the rendered lake does not match the carve.** The lake MESH is built from
`LakeRecord.OutlineXZ` (`WorldWaterSystem.Inland.cs:115`, `WaterLakeMeshBuilder.TryBuild(lake.OutlineXZ, ...)`) -
the correct 24-point ring - while the carve works from the footprint's collapsed spine. Mesh and carve are therefore
built from different geometry **by construction**, which no amount of shore sealing can reconcile. Fixing the spine
fit fixes both symptoms at once.

Where to look: `TryBuildOutlineFittedSpine` / `ResolveLakeSpine` (`InlandWaterFootprintPlan.OutlineSpine.cs`,
`.Lake.cs`). The outline path is *supposed* to win when an outline exists; for a circle it evidently produces a stub
instead of the centre-plus-radius that a disc's medial axis actually is.

**Do not tune the seal or the bowl profile until this is fixed** - both are downstream of a basin that is the wrong
shape to begin with.

### 7.5b What is NOT the cause (already ruled out)

- **The square was not the whole story.** Re-authoring as a 24-point circle improved the perimeter worst deficit from
  **13.97 m to 5.80 m**, so corners did contribute - but the ring persisted, which is what pointed at the spine fit.
- **`SealLakeShores` is not creating the ring.** The centre reads 114.92 m, ABOVE the seal's own target of
  `surface + freeboard = 112.9 m`, so the seal never touched it.
- **The basin cells are not a ring.** `RasterizeBasinCells` fills the interior by ray-cast containment
  (`outline=24 basinCells=550`), so the solver's lake raster is a disc.

### 7.6 RESOLVED — the lake basin was carved from the wrong authority; now it is one authority and a bowl

§7.6 and §7.6b below record the search. **Both are superseded by the fix, kept because the reasoning is what found
it.** The owner's own framing was the answer: *"we should have one authority - the math should create both a spline
shape and carve shape from the same math, fit them together. Then it should carve a bowl shape ... slope down to the
deepest part of the lake being its centre."*

**The defect.** A lake's basin came from a spine fitted to the ring (`TryBuildOutlineFittedSpine`) and then **re-placed
by a walk over the TERRAIN** (`ApplyTerrainDerivedSpans`), while the rendered mesh came from `LakeRecord.OutlineXZ`
alone. Position from one authority, shape from another. The water and the hole it sat in were different objects by
construction - which is why a 400 m ring produced a basin covering a fraction of the drawn disc, sitting off its
centre, with most of the interior above the water. No offset, seal width or clearance could reconcile it, because
there was nothing to reconcile TO.

**The fix — `InlandWaterFootprintPlan.CarveLakeBasins` (new `.LakeBasin.cs`).** For an authored lake the RING is the
specification, and the pass consumes exactly the three values the mesh is built from: `OutlineXZ`, `SurfaceWorldY`,
`MaxDepthMeters`. So the carve and the water are one shape by construction - the property a river already has because
its renderer and its carve both read `WaterRibbonSampler`'s own samples.

Depth is placed by each cell's distance to the **nearest ring edge**, normalised by the largest such distance in the
basin. That maximum lies on the medial axis, which for a round lake is its centre point and for a square or a blob is
the line down its middle - so *"the deepest part is the centre"* falls out of the geometry rather than being assumed,
and stays true for a shape nobody anticipated. The rise is quadratic, so the bank is steepest at the shore and the
floor flattens toward the middle. Dig-only (`Mathf.Min`), and depth is exactly zero at the ring, so it can never
raise ground nor fight the seals.

**IT MUST RUN AFTER THE SEALS.** Run first, `SealLakeShores` reached inside the ring and raised cells back to
`surface + freeboard` - 111.9 + 1.0 = **112.9 m**, which is exactly the ceiling the radial profile showed poking
through the bowl at r = 60..160 - leaving the water as scattered droplets over an otherwise correct bowl.

**Measured result**, water at 111.9 m, 24-point ring of radius 200 m, authored depth 10 m:

```
   r(m)    min      max   depthBelowSurface
      0   101.92   101.92       9.98   <- deepest at the CENTRE
     40   102.17   102.20       9.73
     80   103.30   103.34       8.60
    120   105.32   105.37       6.58
    140   106.61   106.70       5.29
    160   107.02   112.91       4.88   <- the bowl's edge
```

`min` and `max` agree within 0.05 m out to r = 140, i.e. the bowl is concentric with nothing poking through, and ring
coverage went from **11% to 82%** as a solid disc rather than droplets. `[CarveWaterFeatures] Lake bowl: lowered 531
cell(s)`.

**Depth is one number, and it is the profile's.** `minLakeBedDepthBelowSea` floors the authored course depth, so the
two must agree or one silently wins. At `10` the centre measured 9.98 m; raised to `20` (with the authored course depth
also set to 20) the centre measures **19.99 m** and ring coverage rises to **85%**:

```
   r(m)    min      max   depth
      0    91.91    91.91   19.99   <- centre
     40    92.45    92.49   19.45
     80    94.70    94.76   17.20
    120    98.75    98.82   13.15
    140   101.26   101.50   10.64
    160   102.47   112.91    9.43   <- bowl edge
```



Proven by a controlled pair of builds, sampling the same 13 points across the lake at z=5700:

```
    x(m)   naturalY   (was, with lake)   delta
    3430     108.25      108.25          0.00
    3610     115.59      115.59          0.00
    3640     116.45      116.45          0.00   ← the spine itself
    3700     123.42      123.42          0.00
    3850     137.47      137.47          0.00
```

**Delta is 0.00 at every point.** The terrain under the lake is entirely natural in both builds, so the water at
111.9 m is visible only where the natural ground happens to dip below that level - the scattered puddles the owner
reported - and the "excavated strip" west of the spine is natural low ground, not a dig.

This is NOT a tuning problem and NOT a level problem, so **lowering the water level cannot fix it**. Everything
upstream is correct:

| stage | state |
|---|---|
| `LakeRecord` | 24-point outline, 550 basin cells (0.124 km2 = the full disc), surfaceY 111.90 |
| footprint spine | 17 points, `wetHalf` 26.1 rim -> 198.3 centre, 17 x 24.75 m spacing after the §7.5 merge fix |
| cross-section at the centre | `bedRadius=162.3`, `shoreline=194.3`, `bankRadius=246.3`, `bedY=107.90`, `carveSkipped=False` |
| plan-side passes | `Fitted 1 lake span`, `Sealed 58 cells end cuts`, `Sealed 388 cells lake shores` - all ran |

So the failure is between "the footprint supplies a correct bed" and "the carver writes `field.WorldHeights`". Note the
RIVER carve demonstrably does work (its channel is visibly cut), so whatever the gate is, it is lake-specific.

**Where to look next, in order:** the classification loss documented in §7.6b. The gates BELOW it are all clear.

### 7.6b CORRECTED — the classification is FINE; the carve just digs very little of the lake

An earlier version of this section claimed 464 of 548 basin cells lost their `Lake` class. **That was wrong** — it came
from a throwaway script of mine whose index arithmetic did not agree with the plan's. Instrumentation placed inside
the pipeline gives the authoritative answer, and it is the opposite:

```
[Hydrology] lake raster:       authoredBasinCells=548  maskedCells=548  classifiedLake=548
[Hydrology] inland bathymetry: seen(lake=584 river=920..1000)
                               skippedAboveCeiling=0
                               skippedNotInteriorBed=364..386
                               lowered=7..25
                               interiorBedMask=641601
```

**All 548 cells are classified `Lake`**, the ceiling skips nothing, and bathymetry *sees* 584 lake cells. What it does
is refuse to top up **364–386** of them because `interiorBedMask[i]` is false — and that mask is **published by the
carve**, set only for cells it dug to the hard bed floor. So the mask faithfully records the carve, and the carve is
flagging roughly **200** lake cells as interior bed out of 584.

Only **7–25 cells per pass** then need lowering, so most of those ~200 were already at or below the bed floor. The
carve is therefore not entirely inert — it digs a *small subset* of the lake — and §7.6's controlled build measured a
delta of 0.00 at 13 points spread across the disc, so the subset it digs does not include them.

**Gates that are NOT the cause** (each checked directly, so nobody re-checks them):

| gate | finding |
|---|---|
| `CarveCeilingWorldY` | `Infinity`; all 113 sampled footprint cells eligible |
| cross-section at the lake centre | `bedRadius=162.3`, `shoreline=194.3`, `bankRadius=246.3`, `bedY=107.90`, `carveSkipped=False` |
| footprint spine | 17 stations spanning z 5502–5898, `wetHalf` 26.1 rim → 198.3 centre |
| lake span clip | `clipStart: !feature.Closed && i == 0` — a CLOSED course is never clipped |
| `RasterizeLakes` | sets every masked cell unconditionally, and now logs its own count |
| pad protection | nearest protected cell 685.7 m away |

**Next step:** count, per band, how many cells `ResolveDigTarget` calls `Bed`/`Shore` versus `Bank` across the lake's
17 segments and 17 control discs. That is the only gate left unmeasured, and it is decided in
`RiverCrossSection.Evaluate`. The instrumentation pattern is now in place — two counts logged every build — and both
are worth keeping as regression guards.




### 7.8 RESOLVED — the dry wedge and the floating edge were both ordering, and both are fixed

What §7.8 recorded as open is now closed, and the cause was **ordering, twice over** - the same mistake in two places.

**The dry wedge.** Five cells inside the ring read exactly `surface + freeboard` (112.90 m) *in the coarse field*, so
not a bake artefact. `SealLakeEnds` runs a **second time in the stage's tail**, after the carve body and after the
city-pad restamp, and that re-seal was raising exactly the ground the bowl had dug. The bowl now runs **in the tail**,
after that re-seal and before the heightmap overlay is built. Behind it, two more things had to be true, both now in
place: the bowl drives from the **ring polygon** rather than `BasinCellCentersXZ`, and it **publishes
`WaterClass.Lake`** for every cell inside, so the overlay's exclusion mask (which skips `Lake`/`Ocean` cells) cannot
re-dig a settled bed.

**The floating edge.** `SealLakeShores` raises a band measured from the lake's **SPINE** - a ribbon around a line
through the middle - which does not follow a large natural outline at all, so the ground beyond most of the drawn edge
stayed below the water. `RaiseLakeRim` now lifts the band outside the **ring**, from the same authority as the bowl,
and its reach is floored at **two cells** because a band narrower than a cell cannot be relied on: the cell a
heightmap sample lands in may have its centre outside the band.

**Measured on the 7x natural lake** (880,000 m2, 48-point outline, depth 20 m):

```
INSIDE 879,696 m2, water 876,672 m2 (99%)   deepest 19.99 m      (was 96%, with a dry wedge)
RIM +10m outside the outline: above water 47/48, worst shortfall 0.08 m
RIM +20m:                    above water 46/48, worst shortfall 0.93 m
```

`RIM +5 m` reads worse (15 of 48 below) but 5 m is inside half a 15 m cell, so that sample is finer than the grid can
represent; +10 m is the first full cell outside and is the meaningful figure. Natural terrain beyond ~35 m is
expected to fall below the water level and is none of the seal's business.

**One bowl call, not two.** The bowl briefly ran both in the carve body and in the tail; the earlier call was removed,
since the later one overwrites its result.



The 7x natural lake measures 96% water coverage, 22.4 m deep, with an organic outline. **One defect remains:** a dry
wedge at the south-west inside the ring. Five sampled cells there read **exactly 112.91 m** against a 111.9 m water
level - which is `surface + freeboard` to the centimetre, so they are raised, not merely undug.

The chain, each link measured:

1. The cells ARE inside the ring, at their own cell centres, and `LakeRecord.OutlineXZ` agrees with the authored ring
   to `0.00` per vertex - so this is not a ring mismatch.
2. They are absent from `BasinCellCentersXZ`, so they were never classified `Lake`.
3. Unclassified, they are **not** excluded by `InlandWaterHeightmapOverlay` - whose `BuildExclusionMask` skips
   `Lake` and `Ocean` cells precisely so a heightmap pass cannot re-dig a settled lake bed.
4. So the overlay applies its spine-based cross-section, calls them BANK, and raises them to `surface + freeboard`.
5. This runs AFTER `CarveLakeBasins`, which is why digging them does not stick.

**Fixed so far:** `CarveLakeBasins` now drives from the RING polygon rather than the raster, and publishes
`WaterClass.Lake` for every cell inside it. Neither closed the gap, so the raise is still happening afterwards.

**Next step, and it is narrow:** check WHEN `InlandWaterHeightmapOverlay.Create` builds its exclusion mask relative to
`CarveWaterFeatures`. `Resolve` demonstrably honours `_excludedCells`, so if the mask is built before the bowl
publishes its classification, the fix is to publish earlier (or build the mask later). If the mask IS built after,
then something between the bowl and the bake is resetting those cells' class, and the count instrumentation already in
`RasterizeLakes` is the place to catch it.

**Why it was not chased further:** the lake is otherwise correct, and two prior theories in this session (the
"464 lost cells" and the vertex-alignment theory) were both wrong and cost more time than they saved. The measurement
above is the one to continue from.



### 7.10 The ring is GUARDED, and verified at 200 stations — the owner's suggestion, and it closed the gap

The owner's proposal: *"wouldn't it make sense to do say 200 points around the edge and make sure that the terrain
meeting at it is above it in every spot."* It does, and it fixed the last 12 failures.

**Why the band could not cover the outline.** The concealed band is defined by a cell's **distance to the ring**, and
the band is 5 m wide while a cell is 15 m. A cell whose CENTRE sits 3-7.5 m inside the outline is therefore past the
band and gets the BOWL - dug below the water - while the outline still passes over that same cell. Measured: 12 of 48
samples taken exactly ON the ring read below the water, worst 4.84 m, with the band's own radial profile looking
perfectly correct. The outline was being drawn across ground the carve had excavated.

Distance from the ring cannot fix a cell that **straddles** it. Naming the cells the outline actually crosses can.
`GuardLakeRing` walks the outline at **200 stations** and raises the cell each lands in **plus its eight neighbours**
to `surface + freeboard`. The 3x3 neighbourhood is not decoration: a single raised row leaves the bilinear kernel a
heightmap sample reads through dipping back under the water at the boundary.

**Verified at 200 stations over 3,472 m of outline:**

```
  terrain ABOVE the water: 200/200
  terrain below the water: 0
```

That is the owner's requirement as a checkable number rather than a claim, and it is the shape a regression guard
should take.



### 7.11 The waterline is inset inside the spline, and the outer band is concealment

The owner's spec, and it replaced a worse rule: *"make the carve size of the spline -5m and ensure it always above the
height of the mesh at each side"*.

**Before:** the bowl was one metre DEEP at the ring, putting the waterline exactly ON the spline. The rendered mesh
ends at the ring too, so its outermost edge had no ground above it to hide behind - terrain noise notched through the
water and the boundary read as stepped and ragged, i.e. the carve visibly not matching the drawn outline.

**Now** the profile has two regions that meet at exactly the water surface, so nothing is stepped:

| region | treatment |
|---|---|
| `edgeDistance <= 5 m` (inside the spline) | **concealed band**: dry, rising from the waterline to `surface + freeboard` at the spline, so the mesh's edge is always under ground higher than the water |
| `edgeDistance > 5 m` | **bowl**: from the water surface down to `depth` at the medial centre |

Both give `surface` at `edgeDistance == 5 m`, which is what keeps the shoreline a shoreline rather than a rim. The
bowl and the band are `min` and `max` writes respectively, so the band can never dig and the bowl can never raise.

**Measured**, sampling inward from each ring vertex:

```
  inset(m)   aboveWater   belowWater
         1         35         13
         5         29         19
        10         11         37
        15          2         46
        25          0         48
```

A dry concealed band inside the ring, water from roughly 10 m in - the transition is spread because the bowl's slope
and a 15 m cell grid both act over that distance, rather than the waterline landing on a hard 5 m line.



### 7.14 The ocean inlet — how the corridor was chosen, and what the working system reports

The owner's ask: *"a river inlet from ocean to this lake, it must be the most terrain efficient pad avoidant path."*

**Corridor selection was measured, not guessed.** A 72-bearing sweep from the lake scored each ray on distance to the
sea, total CLIMB, and cells of `PadProtectionMask` crossed:

```
bearing  sea  distance  climb  descent  padSteps
   180  YES      2850    111      264         0   <- chosen
   155  YES      2925    133      247         0
   185  YES      3075    190      363         0
```

**Bearing 180 - due west - wins on every axis**: shortest run, least climbing, and not one pad-protected cell. The
coast is at x = 798 on that line, so the inlet is **2,340 m** from the lake's west edge to the sea.

**A caution about the first attempt at this measurement.** It scored pad conflicts by testing each sample against
`CityFlattenPad.OuterBoundsXZ`, which reported 571-652 "hits" on every bearing - impossible for a 3 km ray, and enough
to make every route look equally bad. Those bounds are far larger than a pad's protected core. `PadProtectionMask` is
the raster that actually rejects water, and on it the same rays cross **zero** cells. Measuring against a proxy for
the thing is not measuring the thing.

**What the working system reports:**

```
[HydrologySolver] routed water: rivers=1 lakes=1 lakeRiverLinks=1 length=2463m
                  source=authored source mouth=893,5798 minClearance=62.1m
```

`lakeRiverLinks=1` is the number that matters - the inlet is joined to the lake - and `source=authored source` means it
came from the authored course rather than the solver's invented fallback. Clearance to pad protection is 62.1 m.

Both courses are in `AuthoredWaterCourses.asset`, so the lake and its inlet now survive a reload together.

**Known cosmetic gap:** the channel is a straight line, because that is what was authored - seven evenly spaced
controls due west. Terrain-efficient, pad-avoidant, and visibly artificial. Meandering is an authoring refinement, not
a carve defect, and the harmonics approach used for the lake outline would apply directly.



### 7.16 The river carve now has an acceptance test — and it found two separate defects

The owner specified the test, and it is better than anything used before on the carve:

- **200 stations along the CENTRELINE**, counting how many have the water at least 5 m above the terrain. That is the
  minimum channel depth, so this count is the difference between a river and a wet smear.
- **400 stations along the EDGES**, counting how many have the terrain MEETING the water - between 0 and 0.1 m above
  it. Below zero means the water stands proud of its bank and clips into air; well above means the ground walls the
  water in and the visible channel is narrower than the ribbon drawn.

Implemented as the `river-carve` probe (`WorldProbeCatalog.RiverCarve.cs`, budget 200,000) so it is repeatable rather
than a one-off, and so the two counts can be watched between carve changes.

**Defect 1 - the channel was two metres deep, and the obvious knob was the wrong one.**

```
                        centreline >=5m    min      mean
before                            67/200    1.98m    4.50m
after                            161/200    4.98m    6.96m
```

`min` landing on **4.98** rather than 5.00 is the profile floor working; the 39 stations counted as failures sit
2 cm under the threshold. `buried (clearance < 0) = 0` throughout - the water is never under the ground at the centre.

**The trap: there are two river-depth knobs and the TUNING ASSET wins.** `HydrologyProfile.minRiverBedDepthBelowSea`
was raised 2 -> 5 first and changed **nothing** (min still 1.99). The value the carve actually consumes is
`Point.RequestedBedClearanceMeters`, which comes from **`RiverCarveTuning.bedClearanceMeters`** - measured flat at
`2.00` on every control with the profile already at 5. Changing `bedClearanceMeters` to 5 moved it immediately. Anyone
tuning river depth from the profile will conclude the knob is broken.

**Defect 2 - the edges are still proud, and the deeper cut made it worse.**

```
                        meeting   proud   worst proud   walled
before                      4/400   345        22.21m     51
after                       5/400   332        56.26m     63
```

At 20 m from the centreline - the rendered edge - the ground is below the water on 332 of 400 stations. `SealRiverBanks`
reports sealing 582 cells and its band should cover 19.5-31.5 m from the spine, which contains the sample point, so
either the seal is not reaching there or something after it lowers the ground again. `InlandWaterHeightmapOverlay` is
the prime suspect: it re-evaluates the river cross-section at heightmap resolution and is the last writer, and river
cells are **not** excluded from it the way `Lake` and `Ocean` cells are.

The deeper cut raising `worst proud` from 22.21 to 56.26 is the tell: the channel floor dropped 3 m and the bank did
not follow, so the unsupported lip simply got taller.



### 7.18 The channel is rebuilt from the spline width alone - centreline fixed, and the overlay named as the last writer

The owner's design, implemented in `InlandWaterFootprintPlan.RiverChannel.cs`:

> *"if the left of the river is higher it should rise gently to the existing terrain, if its lower on the right it
> should rise enough to match the river spline but then naturally go lower. We can probably eliminate the bank logic
> completely and just have the width of the spline do the work."*

**Three regions, and only two are written:**

| region | treatment |
|---|---|
| `d <= halfWidth` | **channel** - a smoothstep ramp from the bed at the centre to the water surface at the edge, DUG only where it lies below natural, so a channel crossing a hill cuts a notch instead of flattening the hill |
| `halfWidth < d <= halfWidth + 12 m` | **lip** - one cell at `surface + 0.1 m`, raised only where natural is short of the water. This is now the ENTIRE edge treatment |
| beyond | **natural ground, restored** - which is what removes the old bank shoulder |

No shoulders, no slope limits, no raise targets, no seal band. The pass takes ownership of the whole river corridor and
needs `preCarveHeights` to do the restore, because the shoulder it is erasing was written by the carve it is replacing.

**Asymmetry falls out rather than being computed.** Nothing asks which side is higher. The left bank is whatever the
hill already was, because the channel only digs; the right bank is the lip and then the drop, because the lip only
lifts to the waterline. The two sides of one station are routinely different shapes and no code decided that.

**Result:**

```
                        centreline >=5m    min      mean     edges meeting
before bank removal               67/200    1.98m    4.50m          4/400
width-driven channel             194/200    4.99m   12.14m          2/400
```

`min = 4.99` against a 5 m spec is the floor working - the six counted as failures sit 1 cm under the threshold.
`buried = 0`. `River channels: rewrote 2614 cell(s)`.

**The edges did NOT move, and the evidence names the culprit.** `worst proud` is **56.26 m in both the 2 m-deep and the
5 m-deep carve, to the centimetre** - a figure that cannot survive two substantially different channels unless that
station is being written by something neither change touches. 28 of the 363 proud stations are within 250 m of the
mouth at (1054, 5795) being the worst.

**`InlandWaterHeightmapOverlay` is the last writer and re-applies the OLD cross-section.** It is built after every
carve pass and evaluated at heightmap resolution during the bake, and its `ResolveEnvelope` uses `RiverCrossSection` -
the retired bank logic - not the profile this pass writes. So the new channel is laid down at 15 m and then
re-interpreted at 1.95 m by the machinery it replaced. River cells are also **not** excluded from it, the way `Lake`
and `Ocean` cells are.

**Next step:** make the overlay consume the same width-driven profile, or exclude the corridor from it and accept 15 m
resolution. The first is correct - the second would trade a smooth channel for blocky edges.


### 7.19 The inlet's lake end was 11.5 m SHORT of the ring — fixed, and it exposed the real blocker

The owner spotted it: *"it must meet the lake, it is short on that side; the ocean side is alright."* Measured:

```
river first control = (3138, 5700)   insideRing=FALSE   distToRing=11.9m
```

The authored course started at the lake's **westernmost vertex' X** rather than at a point on the ring. The ring's
nearest point to that spot is (3149, 5704), so the river stopped **11.5 m outside the water** - close enough that
`lakeRiverLinks=1` still reported a link, which is exactly why the count looked healthy while the render did not.

**Fixed by anchoring the lake end properly rather than nudging it:** find the nearest point ON the ring, then step
along the bearing toward the lake centroid by **60 m**, so the ribbon's own half-width overlaps the lake surface
instead of merely touching its edge. Only the first control needed changing; the rest of the run west is untouched.

```
river first control = (3209, 5704)   insideRing=TRUE   distToRing=56.8m
lakes=1  rivers=1  lakeRiverLinks=1  length=2539m  source=authored source
```

**The length fix exposed the real problem, and it is 41 m tall:**

```
surfaceY at the river's lake end = 152.98
lake surfaceY                    = 111.90
MISMATCH                         =  41.08m
```

The inlet arrives at the lake **41 m ABOVE it**. The river follows terrain, and the lake's west shore is a hillside:
the lake sits at 111.9 m inside its basin while the natural ground 57 m away is ~158 m. The two surfaces cannot meet
however well the course is aligned - the channel would have to cut a 41 m gorge down the hillside to reach the water.

**This is why the link count was misleading.** `lakeRiverLinks` measures whether the courses are topologically joined;
it says nothing about whether the water is at the same height. A linked pair 41 m apart vertically is not a connection.

**Two candidate fixes, different in kind:**

1. **Cut the channel down the hillside** - the carve would follow a descending level rather than the terrain,
   producing a gorge. Honest but drastic; 41 m of cut reads as a quarry unless the banks are handled.
2. **Re-pick the lake end** - approach along lower ground, or move the outlet to the side where the shore is nearest
   the lake's own level. **The bearing-180 corridor was chosen for cost to the SEA and never considered the elevation
   of the lake's shore at that bearing** - that is the gap in how the corridor was selected.

The second is the better first move: corridor selection should score the **lake-end elevation mismatch**, not just
distance and climb.

---

### 7.21 Re-routed to the lake's LOW shore — 41.08 m → 6.60 m, and what blocks the rest

The owner's instruction: *"do it toward lower ground of the lake."*

**Every side of the lake was measured** — ground 70 m outside each ring vertex, against the lake's own 111.90 m - and the
spread is enormous:

```
LOWEST shore                          HIGHEST shore
  v17 (3374,6018)  bearing 134°  -26.5m    v20 (3192,5908)  bearing 157°  +50.1m
  v16 (3435,6042)  bearing 125°  -24.7m    v32 (3307,5218)  bearing -127° +39.4m
  v15 (3492,6068)  bearing 116°  -23.0m    v36 (3603,5151)  bearing -97°  +39.1m
  v14 (3548,6101)  bearing 108°  -13.9m
```

**The original inlet started on the worst shore.** (3192,5908) at **+50.1 m** is adjacent to where the course began,
so the 41 m mismatch was not bad luck - the outlet had been placed within a few hundred metres of the highest ground
on the entire lake.

**Corridors were then scored from all six low shores**, and v17 won on every axis:

```
v17  bearing 165°   2355m   climb 136   pads 0   score 372
v14  bearing 170°   2530m   climb 130   pads 0   score 383
v8   bearing 175°   2980m   climb 127   pads 0   score 425
```

**Result:**

```
                        mismatch    mouth           clearance   build
west shore (before)      41.08m    (893,5798)        62.1m      ok
low shore v17 (after)     6.60m    (1133,6623)       75.0m      ok
```

The lake end is 55.8 m inside the ring and the surface mismatch is down **six-fold**, with better pad clearance and a
clean build. Both courses persisted to the asset.

**The last 6.6 m is not a routing error, and this is the part worth understanding.** A bearing sweep weighted by how
high the ground rises in the first 400 m found **bearing 155° with `maxGroundNear = +0.0`** - ground that never rises
above the lake level, which is exactly what would let the two surfaces meet. It was authored and **the build failed
with 1270 `EdgeMismatch` issues** along that route's course, so it was reverted.

Bearing 160° (+2.3 m near-ground, best overall score) could not be evaluated: the failed build left **every heightmap
at zero** - ground sampled as the terrain base, -200.0 m - so measurements taken after it were meaningless. The route
was restored from the known-good bearing and rebuilt before anything else was measured. A failed build does not leave
the world in the state it was in before it.

**So the trade-off is now explicit:** the lowest-ground route to the sea fails the footprint's own edge validation, and
the cleanest route leaves a 6.6 m step at the junction. Closing it needs either the validation failure understood, or
the solver permitted to hold the river's level at the lake's rather than raising it to the terrain floor.



### 7.22 The inlet now meets the lake EDGE, the lake wins where they meet, and rivers are 2 m deep

Three changes from the owner, all in one build:

**1. "It needs to meet exactly on the lake edge, it's currently going inside of the lake."** Correct - the 60 m
inward anchor that fixed the 11.5 m shortfall overshot. The end control is now **snapped to the nearest point ON the
ring** (it landed 0.65 m off the intended shore point) and the course leaves along the shore normal blended toward the
corridor bearing, so the channel exits the lake instead of cutting into it.

```
p0 (3374.5,6019.3)  insideRing=n  distToRing=0.65   MISMATCH=+3.43m
```

`distToRing` went 55.8 m inside → **0.65 m, on the edge**. And the mismatch improved again as a side effect -
**6.60 → 3.43 m** - because the end control no longer sits in the lake's own excavated basin, whose level the solver
was fitting against.

**2. "The bits that meet the lake don't need terrain blending as well."** The river corridor now declines to write
**any** cell inside a lake outline - not the channel, not the lip, and not even the natural restore. A lake already owns
its basin (bowl, inset shoreline, ring guard), and letting the channel's ramp write across that would carve a second,
contradictory edge through the water's own shore. Restoring natural there would have been just as wrong: it would undo
the lake's carve. Where the two meet, the lake wins and the river simply stops.

**3. "We can also do 1-2m deep rivers instead."** `RiverCarveTuning.bedClearanceMeters` 5 → **2**. Note this is the knob
that works - see §7.16, where the profile's `minRiverBedDepthBelowSea` did nothing.

Build clean: `rivers=1 lakes=1 lakeRiverLinks=1 length=3025m source=authored source`, `River channels: rewrote 8809
cell(s)`.

**A zero-length segment was caught on the way.** The first version of the snapped course emitted the ring point for
*both* p0 and p1, giving a 0.0 m segment. Nothing failed, but a degenerate segment is exactly the kind of input that
produces a NaN normal somewhere downstream, so the loop now starts one step out.


### 7.24 The lake-end taper and suppression are in — and this junction cannot show them

The owner: *"the end of the spline still needs to not carve terrain, say the last 10m of the spline, but make the carve
in the centre of the spline taper so it decreases into the lake, blend with the existing lake edges."*

Both are implemented in `RiverChannel.cs`:
- **`RiverLakeEndSuppressMeters = 10`** - nothing is written at all in the last 10 m, so the lake's shore is left
  exactly as the lake made it. A cell is only suppressed if no live station also claims it.
- **`RiverLakeEndTaperMeters = 120`** - the bed clearance scales from 0 at the suppression boundary to full depth at
  the end of the taper. The DEPTH tapers, not the width, so the drawn edges stay where the spline puts them.

**The first version was inert, and the reason is worth keeping.** The taper was computed from each SEGMENT's midpoint
arc length. The first routed segment is **163 m long**, so its midpoint sits at 81.5 m - past the 10 m suppression zone
entirely, and giving a single flat `(81.5-10)/120 = 0.60` scale to the whole segment. Nothing tapered and nothing was
suppressed. It is now computed **per cell**, by projecting the cell onto the segment to get its true arc length. That
is the same class of error as the lake's cell-straddling ring problem: a per-object decision applied to a
finer-grained geometry.

**But at THIS junction neither feature can show an effect, and the measurement says why:**

```
dist(m)   surfaceY   ground    clearance
     0     115.33    112.91       2.42
    10     115.33    111.54       3.79
    20     115.33    101.72      13.62
    30     115.33     95.00      20.34
    60     115.33     86.16      29.17
```

The ground at the lake end falls **20 m within 30 m**. The channel is written as `min(natural, profile)`, so where the
terrain already lies below the bed target there is nothing to cut and nothing to taper - the taper moves the TARGET,
and the target is not what limits this junction. `dist 0` reading 112.91 is the lake's own ring guard
(`surface + freeboard`), exactly as §7.10 designed.

**So the visible defect at the junction is not the carve.** It is the **3.43 m surface mismatch**: the river's water
plane is at 115.33 m and the lake's at 111.90 m, so the channel arrives above the lake's rim and would spill over it.
That is the solver's level fitting (§7.21), not the channel geometry - `EnforceTerrainLevel` only ever raises, so
ground above the lake along the route lifts the whole upstream level with it.

**The taper will matter where a channel crosses a shelf** rather than a drop, which is the common case on this map. It
is the right fix for the stated problem; this particular confluence just is not the place to see it.



### 7.26 The lake anchor is implemented and is being OVERWRITTEN — the step did not close

The fix for the junction step, as planned: pin the river's SOURCE level to the lake it drains. Added to
`InlandWaterFootprintPlan.Core.cs` as `AnchorRiverSourceToLake`, called straight after `SolveRiverElevations`:

- finds the lake within `RiverLakeAnchorSearchMeters = 120` of the river's source control;
- sets that control's `SurfaceWorldY` to the lake's, blending back to the terrain-following level over
  `RiverLakeAnchorBlendMeters = 200` m.

Lowering the level is safe because the carve digs the channel to `level - clearance`, so the water does not end up
underground - the channel simply deepens as it enters the lake, which is what a real river does.

**It builds clean and does not work.** The measured mismatch at the source went the WRONG WAY:

```
                        mismatch at the river's lake end
before the anchor         +3.43m
after the anchor          +5.66m      <- worse, and the source control moved 6m outward
```

**A pass that runs later is re-raising the level.** Two candidates, both found by grepping every writer of
`SurfaceWorldY` rather than by reasoning:

| writer | what it does |
|---|---|
| `InlandWaterFootprintPlan.RibbonRepair.cs:122` | `points[i].SurfaceWorldY = Mathf.Max(points[i].SurfaceWorldY, points[i+1].SurfaceWorldY)` - a monotonic RAISE across controls |
| `InlandWaterFootprintPlan.WaterlineFit.cs:103` | `point.SurfaceWorldY = targets[i]` - writes fitted targets |

Both run in the **bounded repair loop** (up to 6 passes), which is after `BuildRiverFeature` returns. So the anchor is
applied at build time and then a repair pass lifts it again, which is why the number moved further from the target
rather than toward it.

**Next step:** apply the anchor AFTER the repair loop converges, not inside the build - or make the repair loop's raise
aware of the lake as a boundary condition. The second is more correct: a confluence is a boundary the repair should not
be allowed to violate, and `Mathf.Max` against a downstream control is exactly the rule that violates it.

**Why the measurement only produced one row** is a separate, minor problem: the spine's first segments are ~160 m long,
so sampling every 12th control with a 320 m window prints one line. A per-metre walk is needed to profile the profile.



### 7.28 The write ledger — the ordering conflict is now a NUMBER, not a render

Four defects in one session had the same shape: a pass computed the right answer and a later pass wrote over it. The
lake bowl was filled by the shore seal, then again by a re-seal in the stage tail; the river channel was re-interpreted
by the heightmap overlay; the river's lake-end level was lifted back up by the repair loop. Each was found by bisecting
renders, and each cost far more than it should have, because terrain that looks wrong says nothing about which of a
dozen passes is responsible.

`WaterWriteLedger` (`Hydrology/WaterWriteLedger.cs`) records which pass left each terrain height and each water level,
and reports when a LATER pass overwrites an earlier one.

**Bracket the pass; do not instrument the writes.** The obvious design is a `Note(writer, index)` call at every write
site. It is wrong twice over: there are dozens of sites, and a pass that forgets to call it becomes invisible - the
same failure mode as a seal that logs nothing when it is disabled. Snapshot-and-diff cannot be forgotten by a pass,
because the pass is not asked to participate.

**Agreement is not an overwrite.** The first report's largest entry was
`LakeBowl overwrote SealLakeShores on 2582 cell(s)   112.90 -> 112.90` - two passes leaving the *same* value, which is
them agreeing rather than one undoing the other. Suppressing that case is what makes the report readable; the entries
that matter were underneath it.

**The output, on the current seed-1 build:**

```
14 cross-pass conflict(s)
SealLakeShores    overwrote WaterRepairLoop on 3476 cell(s)   111.83 -> 112.90
LakeBowl          overwrote SealLakeShores    on 2368 cell(s)   112.90 -> 109.66
RiverChannels     overwrote WaterRepairLoop   on  981 cell(s)   108.86 -> 108.32
LakeBowl          overwrote WaterRepairLoop   on  780 cell(s)    91.90 -> 112.90
RiverChannels     overwrote SealRiverBanks    on  734 cell(s)   118.56 -> 117.66
SealRiverBanks    overwrote WaterRepairLoop   on  254 cell(s)   117.86 -> 118.56
SealLakeEnds      overwrote WaterRepairLoop   on  224 cell(s)    91.90 -> 112.90
DeepenRiverBeds   overwrote WaterRepairLoop   on  154 cell(s)   118.49 -> 115.56
```

**What it already shows.** `SealLakeEnds overwrote WaterRepairLoop on 224 cell(s): 91.90 -> 112.90` is a seal RAISING
ground the carve had dug to a lake bed - the exact shape of the dry-wedge defect (§7.8). It is currently masked
because `LakeBowl` runs afterwards and digs it back, but only `130` cells were re-dug against those `224`, so roughly
**94 cells are a live candidate for the same defect returning**. Before this ledger that would have been found, if at
all, by noticing a notch in a screenshot weeks later.

**A same-value entry is not the only thing worth ignoring.** Some conflicts are the DESIGN: the bowl is meant to run
after the shore seal, and the channel is meant to supersede the retired bank. A conflict is a question - "did you mean
to write here?" - and the answer is sometimes yes. What makes it useful is that it is a number, and that it changes
between builds.

**Scope, stated honestly.** The ledger covers the coarse planning field (`LandformField.WorldHeights`) and the water
levels (`HydrologyPlan.SurfaceWorldY`), across the passes the stage brackets: the repair loop, `SealLakeEnds`,
`DeepenRiverBeds`, `SealRiverBanks`, `SealLakeShores`, `LakeBowl` and `RiverChannels`. It does **not** cover the
heightmap overlay, which writes the baked Terrain rather than the field - so the third of the four historical defects
would still not be caught by it. That needs the same treatment on the bake, which is the obvious next extension.



### 7.30 The outlet diagnosis was RIGHT and the fix for it was WRONG — reverted

The owner's diagnosis, and it is correct:

> *"lake has a 5m bowl up so spline goes 5m past carve, so the spline doesn't meet water it meets terrain. Also the
> river depth is carved deeper than the shore."*

**Measured inward from the outlet ring point:**

```
  inset(m)   ground    vs lake surface
         0    112.91       +1.01   <- the ring: raised band, DRY
        16    112.72       +0.82
        20    112.11       +0.21
        22    111.78       -0.12   <- WATERLINE
        60    107.43       -4.47
```

The ring is **1.01 m above the water**, and the waterline is **22 m inside it** at this outlet - not the 5 m of the
inset constant, because the bowl's slope and the ring guard's influence both extend the dry zone. A spline ending on
the ring therefore meets the raised band, which is exactly what the render showed.

**So the end control was moved 30 m inside the ring**, into open water: ground 110.43 m against the lake's 111.90 m,
i.e. 1.47 m below the surface. Geometrically correct.

**And it broke the build.** The level solve went from a 3.43 m mismatch to **79.75 m**:

```
river end control (3394.5, 5996.6)  insideRing=Y  ground=110.43
  surfaceY=191.65   lake=111.90   MISMATCH=+79.75m
```

The render showed the river's water as a **flat plane floating at 191 m** over a **wall of sawtooth terrain spikes**,
with the lake intact in front of it. The channel's lip raise alternating cell-to-cell against a level 80 m above its
own ground is the likeliest reading of the sawtooth.

**REVERTED to the ring-ended course**, which builds clean at a 3.43 m mismatch with no artefacts. The diagnosis stands
and is now recorded with numbers; the fix does not belong in the course geometry.

**What this says about the right fix.** Moving the end control was treating the symptom. The end was over water and the
level was still wrong, because the level is set by the solve and then overwritten by the repair loop (§7.26) - and
putting a control inside the lake changed which of the loop's passes won, in the worst possible direction. The ordering
is the cause; the course position was only ever how it became visible.

**Order of work from here:**

1. apply the lake anchor AFTER the repair loop, or make the loop treat the lake as a boundary;
2. then re-place the end control past the waterline, once the level it reports can be trusted.

Doing 2 before 1 is what produced the 79.75 m regression, and it is worth not repeating.



### 7.32 The confluence is closed — the anchor works once it runs AFTER the solver

Step 1 of §7.30, done: `AnchorRiverSourceToLake` no longer runs inside `BuildRiverFeature`. A public
`AnchorRiversToLakes()` is called by the stage **after the repair loop has converged**, bracketed by the write ledger so
its effect is visible against everything else.

```
[CarveWaterFeatures] Anchored 1 river source level(s) to the lake they drain, blending back to the
                     terrain-following level over 200m, so a confluence is one body of water rather than
                     two planes at different heights.
```

**Measured, and this is the number the whole sequence was chasing:**

```
  control        position       distToRing   surfaceY    MISMATCH   blend
  p   0  (3375,6019)               0.7     111.90      +0.00   0.00   <- pinned to the lake
  p   1  (3235,6103)             134.4     114.70      +2.80   0.82
  p   2  (3215,6107)             147.6     115.04      +3.14   0.91
  p   3  (3208,6113)             155.6     115.19      +3.29   0.96
  p   4  (3213,6108)             148.9     115.31      +3.41   0.99
  p   5  (3200,6119)             165.2     115.33      +3.43   1.00   <- terrain-following again
```

**`MISMATCH = +0.00` at the source.** The river's surface is exactly the lake's 111.90 m where they meet, and the
3.43 m of terrain-following difference is now spread as a **200 m gradient** rather than a cliff at the confluence. The
render shows the channel arriving at the lake surface with no step.

**The history of this one number is the whole lesson:**

| approach | mismatch |
|---|---|
| original west-shore route | 41.08 m |
| re-routed to the lake's low shore | 6.60 m |
| end control snapped to the ring | 3.43 m |
| end control moved 30 m into the water | **79.75 m** - broke the build, reverted |
| **anchor applied after the repair loop** | **0.00 m** |

Four of those five were attempts to fix it by moving GEOMETRY. Only the last - imposing the boundary condition after
the solver that was violating it had stopped - actually closed it. That is the same shape as every other defect in
this document: the pass that writes last decides, so fix the ORDER before tuning the thing.

**Step 2 now unlocks.** With the level trustworthy, the end control can be placed past the waterline (§7.30 measured it
at 22 m inside the ring at this outlet) so the ribbon meets open water rather than the raised band. That was
geometrically right the whole time; it just had to wait for the level it reports to be real.



### 7.34 The channel was never carved - it was a flooded canyon, and the profile now has to FILL

The owner: *"the river carve goes straight up and down, we should make all the edges carve like a smooth tunnel along
it, for example the bottom of it should be 1-2m and taper to the edges, not just be a complete drop."*

**Two separate faults, and the second was the real one.**

**Fault 1 - the ramp ended at the waterline while the lip sat above it.** `profileY` rose to `level` at the edge, and
the lip band holds `level + 0.1`, so the cell between them compressed `clearance + 0.1` metres into one step - a 2.1 m
vertical wall at a 2 m clearance. The ramp now rises to the **rim**, so profile and lip meet at the same height and the
section is one continuous curve.

**Fault 2 - the carve only ever LOWERED, so on low ground it did nothing at all.** This is the one that mattered:

```
control 300   bed ground  94.81   surface 110.35   -> 15.5m below the water
control 500   bed ground  90.61   surface 110.35   -> 19.7m below
control 700   bed ground  96.21   surface 109.06   -> 12.9m below the water
```

`desired = Mathf.Min(natural, target)` cannot raise. Where the landforms had already left a valley below the water
level, the carve did **nothing** and the river's level plane simply flooded the valley to whatever height the solver
picked. A 15 m, near-vertical canyon wall crossing a flat water plane is exactly "goes straight up and down". **The
channel had never been carved - the water was lying in a hole the terrain happened to leave.**

It is now written **absolutely**: the reach gets the section the spline describes - a bed a metre or two under the
water, rising smoothly to the rim, and a cutting where it crosses high ground. Outside the width the natural ground is
still restored untouched, so each bank remains whatever the landscape was.

**Measured after both changes:**

```
control 300   bed 5.4m deep    smooth bowl    worst step between samples  5.67m -> 1.79m
control 500   bed 1.98m deep   flat           worst step                  0.18m
control 700   bed 12.85m deep  canyon         worst step                  9.57m
```

Control 500 is exactly right - a 1.98 m bed, matching the 2 m clearance. Control 300 went from a 5.67 m cliff to a
smooth 1.79 m bowl.

**Control 700 is still a 12.85 m canyon, and the three depths disagreeing (5.4 / 2.0 / 12.85) is itself the finding.**
They should all be ~2 m. A channel this pass wrote and that reads differently at three stations is being re-written
afterwards - and the only writer after this pass is the **heightmap overlay**, which re-evaluates the river with
`RiverCrossSection`, the retired bank logic, not the profile this pass computes (§7.18). That open defect is the
likeliest cause and is the next thing to fix, not the profile shape.



### 7.36 The overlay now shares the channel profile - half the reach is exact, and filling has a cost

The fix for the two-authority problem: the overlay no longer evaluates the retired `RiverCrossSection`. Both writers
call one function, `InlandWaterFootprintPlan.ResolveChannelHeight`, so there is nothing left for them to disagree
about. The overlay also **sets** the channel rather than applying `Mathf.Min`, for the same reason the coarse pass does.

**Measured down the reach:**

```
station   centreDepth   worstStep   shape
    200          1.98        0.60   smooth
    300          1.98        0.57   smooth
    400          1.98        0.54   smooth
    500          1.98        0.00   smooth
    600          3.14        6.82   STEPPY
    700          0.69        4.49   STEPPY
    800         34.90       24.54   STEPPY
```

**Stations 200-500 are now exactly 1.98 m against the 2 m clearance, and smooth** - one consistent channel, which is
what the whole sequence was for. Before the change the same reach read 5.4 / 2.0 / 12.85 m at three stations, because
the overlay re-dug what the coarse pass had written.

**Stations 600-800 are still wrong**, and they are the stretch nearest the mouth - where the coast assertion, the ocean
overlap controls and the descent to sea level all act. That is the next thing to look at, and it is a narrower question
than "the profile is wrong" now that 570 m of the reach measures exactly to spec.

**The cost of filling, stated plainly.** Writing the profile absolutely gives a consistent channel, and on ground that
lies BELOW the water it builds one: the render shows the reach running along a raised embankment where the land falls
away. That is the honest consequence of "the spline does the work" on a landscape that does not cooperate, and it is a
design choice rather than a bug:

| rule | on low ground | on high ground |
|---|---|---|
| `Min` (dig only) | nothing is carved; the water floods a natural canyon 15 m deep | a clean cutting |
| **absolute (now)** | a consistent 2 m channel in a raised embankment | a clean cutting |

A river that embanks its own valley for kilometres is as wrong as one that floods a canyon, in a different way. If the
embankment is unwanted, the rule that avoids both is to fill only as far as a bounded depth below the water - enough to
seat the channel, not enough to build a levee - and let the ground beyond fall away naturally. That is a single clamp
on `target[buffer]` and is the obvious next refinement.



### 7.38 The reach probe says the CARVE IS SMOOTH - the two "fixes" it implied are blocked by the coast

The owner asked whether the bank probe gave enough to fix the issue. It did not, so it was extended to run the
cross-section **at every 10th control** and to **split each step by whether it lies inside or outside the carve's
reach**. That split is the whole point: inside the corridor this pipeline wrote the ground, outside it is untouched
landscape.

```
REACH STATISTICS over 97 section(s), every 10th control:
  full spread (200m band)                median= 42.16   p90= 74.83   max= 90.33
  inner spread (carve reach)             median= 29.97   p90= 64.76   max= 78.74
  step INSIDE the carve                  median=  0.13   p90=  0.70   max= 27.71
  step OUTSIDE the carve (natural land)  median=  0.28   p90=  0.55   max= 21.35
```

**THE CARVE IS NOT THE PROBLEM.** Inside it, the median step between adjacent 1 m samples is **0.13 m** and p90 is
0.70 m - the ground this pipeline writes is smooth. The natural land is smooth too. The 5 m steps seen at the two
extreme stations are **outliers**, not the texture of the reach. Three rounds of "fix the blending" were chasing
something that was not there.

**What IS wrong is the proportion.** The terrain has a **median 42 m of relief across the 200 m band**, and the channel
is 2 m deep running through it. That is what reads as a canal.

**Two fixes followed from that, and both are blocked by the same thing.**

1. **Widen the channel.** The plan's width is 40 m, but the FOOTPRINT ends up with a **7.6 m half-width** - the repair
   loop narrows it by 62 per cent, which is why it reads as a gutter rather than a river. Widened at source to 80 m
   (carve opening 78): the solve accepts it (`rendered=80.0m carve=78.0m`, `lakeRiverLinks=1`), and then validation
   fails:

```
point 1025  BedClearance measured 1.77m  limit 2.00m  at (1100.4, 7223.2)  role=Inserted
```

2. **Give the bed a 1.75 m target** - inside the owner's stated 1-2 m range and self-consistent, since
   `bedClearanceMeters` is both the target and the validator's limit. That made it **worse**, not better: three issues
   instead of one, and two of them under-dug.

```
point  882  measured 10.10m  limit 1.75m  at (1312.6, 7220.4)
point 1025  measured  0.86m  limit 1.75m  at (1128.4, 7229.4)
point 1030  measured  0.62m  limit 1.75m  at (1089.6, 7229.5)
```

**Every failing point is within ~250 m of the mouth**, in the coastal transition, and all are `role=Inserted`
controls the repair itself added. That is the same region the reach probe flagged - stations 600-800 read 3.14, 0.69
and 34.90 m deep while 200-500 read exactly 1.98 m. **The coast is the blocker for both changes, so fixing it fixes
both.**

**Both reverted**, and the build re-verified clean. The measurements stand; only the failed edits are undone. Next
step is the coastal transition, not the channel and not the blend.


### 7.40 ROOT CAUSE: the footprint spine was not a polyline - repair inserted controls by PARAMETER, not by position

Chasing the coastal bed-clearance failures led somewhere much larger.

```
FOOTPRINT spine:   controls=962   polyline=28626m   straight=2698m   ratio=10.6x   reversals=541/961
SOURCE polyline:   points=209     polyline= 3025m   straight=2698m   ratio= 1.12x   reversals=  0/208
```

**56 per cent of the spine's steps went BACKWARDS**, and the accumulated length was **10.6 times** the straight-line
distance. The source polyline is clean in both respects, so the whole defect was introduced during repair.

**The mechanism.** `ApplyRepairInserts` passed the caller's index straight to `InsertPoint`, and that index comes from
`ResolveControlIndex`, which maps a ribbon SAMPLE's parameter along the spline to a control index:

```csharp
var t = sampleIndex / (float)(sampler.Count - 1);
return Mathf.RoundToInt(t * (sampler.ControlCount - 1));
```

That is consistent with how the sampler lays its samples out, so it looked right - but it is not where the control
BELONGS in the list once earlier inserts exist. Measured on the seed-1 inlet, **186 inserts piled into a 340 x 140 m box
near the lake end** while consecutive controls zigzagged inside it:

```
    1  (3235,6103)  Inserted  src=-186
    3  (3208,6113)  Inserted  src=-184
    4  (3213,6108)  Inserted  src=-183   <- steps BACK
    6  (3223,6105)  Inserted  src=-181   <- back again
    8  (3024,6220)  MajorBend            src=31   <- jumps 200m forward
```

**A polyline whose steps reverse is not a polyline.** Everything downstream walks segments between CONSECUTIVE
controls, so a scrambled order cuts channels between controls nowhere near each other. That single defect explains the
vertical walls, the 27 m outlier steps measured inside the carve, the coastal bed-clearance failures, the segments
spanning a kilometre, and why three earlier rounds of bank and profile work changed nothing.

**The fix: insert into the NEAREST SEGMENT.** A point that projects inside segment (i, i+1) belongs between those two
controls and nowhere else, so the order is preserved by construction whatever the caller believed the index was. That
is why it belongs here rather than in the sampler.

```
AFTER:   controls=294   polyline= 3354m   ratio= 1.24x   reversals= 45/293   longest step=220m
```

The spine is now a polyline, 3,354 m against a 2,698 m straight line. Controls 0-11 progress monotonically where they
previously zigzagged.

**It exposes 438 `EdgeMismatch` issues that the scramble was hiding**, and the build currently fails on them:

```
point 3  EdgeMismatch measured 10.63m  limit 19.50m  at (3338.4, 6045.2)
point 5  EdgeMismatch measured  9.87m  limit 19.50m  at (3328.8, 6048.5)
(+432 more)
```

The ribbon measures roughly half its required width at those controls. With the spine correct, the validator is finally
measuring the ribbon the carve actually uses - so this is a real defect that was previously masked, not a new one
introduced by the fix. **That is the honest position, and it is a fork**: keep a verified structural fix and chase the
defect it revealed, or revert to a green build on a spine that is 10.6x wrong.



### 7.42 The EdgeMismatch is a symptom - the river's water plane sits ABOVE the landscape for 120m either side

Measuring the actual wet half-width by walking outward from the centreline until the ground rises above the water:

```
i    target    measuredWetHalf
   1     19.5    L=120.0  R=120.0
   3     19.5    L=120.0  R=120.0
 120     19.5    L=120.0  R=120.0
 280     19.5    L=120.0  R=120.0
```

**120 m is the search cap.** The ground does not rise above the water level within 120 m of the centreline **at any
station on the reach**. The rendered ribbon stops at 19.5 m, so the water's edge stands proud of ground that is lower
than it - which is what `EdgeMismatch` is ultimately reporting, and what all the edge and bank work has been trying to
dress.

**THE RIVER IS NOT IN A VALLEY. IT IS A PLANE ABOVE THE LAND.** That is consistent with the level profile measured
earlier - the surface sits at exactly 110.35 m for roughly 14 km of a route whose terrain has a median 42 m of relief,
then drops 90 m in the last kilometre to the sea. A water plane above the ground, with a 12 m berm holding its edges
up, is a canal on an embankment, and no bank rule can make that read as a river.

**So the remaining defect is the LEVEL profile, not the carve and not the blend.** `followTerrain` is on
(`followTerrain: 1`), yet the surface is flat over 14 km, and `authoredSurfaces=0` on the river record shows the
authored Y levels are being DISCARDED rather than honoured - so there is currently no lever that makes the surface
descend with the land.

**Order of work from here:**

1. Find why the surface is flat over 14 km despite `followTerrain` - the two candidates are `RibbonRepair`'s
   `Mathf.Max(points[i].SurfaceWorldY, points[i+1].SurfaceWorldY)` monotone raise, and `ElevateToTerrainFloor` only ever
   raising. Both can hold a surface up; neither can bring it down.
2. Make the authored surface (`SurfaceWorldYMeters`, currently empty) reach the plan, so the descent is authorable
   rather than emergent.
3. **Then** re-examine the 438 `EdgeMismatch` - most are likely to resolve themselves once the water sits in the land
   rather than above it.

Doing the edge work before the level is what the last three rounds did, and the spine fix has now shown why that could
not have worked.



### 7.44 The carve works again - three fixes, in the order the spine fix made possible

**1. The surface was a staircase, not a plateau.** The earlier "flat over 14 km" reading was taken on the SCRAMBLED
spine and is void. Re-measured after the fix, the surface was a staircase - held at exactly 117.1 m for 35 consecutive
controls, then 98.2 m for 21 - while the natural ground 120 m either side swung between 33 m and 133 m.

That is `RibbonRepair.EnforceDownhillHeights`:

```csharp
points[i].SurfaceWorldY = Mathf.Max(points[i].SurfaceWorldY, points[i + 1].SurfaceWorldY);
```

Strict monotonicity is right for a GRADED surface and wrong for a terrain-following one: one high control sets a
plateau for everything upstream until the local ground happens to exceed it. Fixed with a **2 m ripple tolerance** -
enough for the water to follow the land's local rise as well as its fall, small enough that it never reads as running
uphill:

```
   0  111.9     6   89.8    18  108.4    42  112.1    78   95.0
```

and `surface - natural` is now mostly **negative**, so the water sits IN the land rather than above it.

**2. Repair packed controls tighter than the ribbon is wide.** `RepairInsertMinGapMeters` was half a cell (7.5 m), so
inserts landed 8-15 m apart through a ribbon 19.5 m in radius and `WaterRibbonSampler.ResolveOverlaps` did exactly its
job - it narrowed the ribbon where consecutive stations overlapped. The validator measured the result: **438
`EdgeMismatch` issues, the ribbon at roughly half width, every one in the first few controls at the confluence** where
repair inserts most densely. The floor is now the ribbon's own radius (`max(cellSize, riverWidth/2)`), which is the
width contract stated as a spacing.

**3. A control inside a lake is carve-skipped**, because the lake owns that ground - the same "the lake wins where they
meet" rule (§7.22) applied where the control is BUILT rather than where the ground is written.

**Build green**, `rivers=1 lakes=1 lakeRiverLinks=1`, and the render shows the channel running in the landscape with
the water in it rather than a plane above it.

**The spine fix is what made all three findable.** Every measurement before it - the reach statistics, the flat-surface
reading, the wet-half-width of 120 m - was taken on a polyline that was not a polyline. That is worth remembering as a
rule: **before tuning a thing, check that the thing is the shape you think it is.**

**Still open:** `SurfaceWorldYMeters` remains empty on the river record, so the descent is emergent rather than
authorable (step 2 of the plan). The surface now follows the terrain well enough that this is an authoring convenience
rather than a blocker.



### 7.46 Both probes on the fixed spine - and a fix that improved five numbers and broke a sixth

**The acceptance test had a stale threshold.** `river-carve` still required 5 m of centreline clearance - the owner's
FIRST spec - long after the target became 1.75-2 m. It read 34 of 200 passing while the carve was in fact hitting its
target. The requirement is now read from each station's own `RequestedBedClearanceMeters`, so the test tracks the spec
instead of a constant. **A test that measures a stale number is worse than no test, because it looks like a result.**
Corrected, the same build read 145 of 200.

**Probes on the corrected spine (96 controls, was 962):**

```
CENTRELINE 200: 145 at the station's own required clearance
  min=-27.50m  mean=2.36m  buried (clearance < 0): 16
EDGES 400: 84 meeting · 65 proud (worst 6.02m) · 251 "walled" (worst 39.61m)

step INSIDE the carve                  median= 0.16   p90= 0.65   max= 11.12
step OUTSIDE the carve (natural land)  median= 0.18   p90= 0.50   max=  0.62
full spread (200m band)                median= 39.71  p90= 91.16
```

**The 251 "walled" stations are CORRECT, not a fault.** The bank is `max(natural, rim)`, so where the land is higher the
bank is higher - that is the owner's "terrain meeting at it is above it" requirement being met. The real edge failure
is the 65 **proud**, where the ground is below the water and the surface clips into air.

**The natural land is smooth** - max 0.62 m between adjacent 1 m samples. The carve is smooth except one 11.12 m step.
So the carve's quality is good and the failures are concentrated.

**Fix attempted: the segment midpoint.** `EnforceTerrainLevel` sampled the ground AT each control, but the level between
two controls is an interpolation and the land is not - at ~31 m spacing over a 3 km reach there is a lot of land the
controls never sample, and every one of the 16 buried stations sat BETWEEN controls while the controls themselves all
cleared. Each segment's midpoint is now sampled and both its controls lifted.

**The result is genuinely two-sided and is NOT being reported as a win:**

```
                        before   after
centreline at requirement   145      82     <- WORSE, and not yet explained
buried stations              16      14
worst buried             -27.50  -22.88
edges meeting                84      90
proud edges                  65      49
worst proud                6.02    2.82
```

Five numbers improved, one got substantially worse. Raising the surface should increase clearance rather than reduce
it, so the at-requirement collapse is not the obvious consequence of the change - which means something else is
responding to the raised level, and it has NOT been identified. Recorded as an open question rather than left as a
trade-off to accept.



### 7.48 THE INSTRUMENT: a three-way trace, and it names the bake as the dominant rewriter

Reasoning about code had failed twice in a row, so the question was made measurable instead. `river-trace`
(`WorldProbeCatalog.RiverTrace.cs`, 200 stations, budget 200,000) records for every station **three** heights that were
previously conflated into one:

| column | meaning |
|---|---|
| `EXPECTED` | what the carve's own profile says the channel should be at its centreline, taper included |
| `FIELD` | what the coarse planning field actually holds - the ground the carve wrote |
| `BAKED` | what the terrain reads after the heightmap bake |

plus the two deltas that attribute a fault, and the flags (`SKIP`, `OCEAN`, `MOUTH`, `BELOWFLOOR`) that decide whether a
station is carved at all.

**The split is the point.** `expected != field` means the CARVE failed to write; `field != baked` means the BAKE rewrote
it; both agree means the DESIGN is wrong. Those need opposite fixes, and until now the three were indistinguishable.

**Result:**

```
stations traced: 200
  carve wrote what it intended (|exp-field| <= 0.05): 115   worst  9.82m at (1275, 7201)
  bake agrees with the field (|field-baked| <= 0.05):  99   worst 26.79m at (1079, 7226)
  end to end (|exp-baked| <= 0.05):                   105
```

```
st  along   EXPECTED  FIELD   BAKED   exp-field  field-baked
 15    195      94.39  94.43   96.62       0.05         2.19
 20    260      97.52  97.50   93.52       0.02         3.98
 21    271      97.52  97.52   94.72       0.00         2.80
 42    550     107.98 107.98  105.63       0.00         2.35
```

**`exp-field` is 0.00-0.05 at the working stations - the carve writes exactly what its profile says.** **The bake
disagrees with the coarse field at 101 of 200 stations, by up to 26.79 m.** So `InlandWaterHeightmapOverlay` is the
dominant rewriter, which §7.18 suspected and §7.36 only half-fixed: sharing `ResolveChannelHeight` was necessary but
is evidently not sufficient.

**The likely mechanism, to be confirmed rather than assumed.** The overlay classifies a sample by its own distance to
the segment it resolves, and a cell the carve wrote as CHANNEL can be classified by the overlay as LIP - whose profile
is `max(natural, rim)`, i.e. the PRE-CARVE ground. That would raise a carved bed back to the natural terrain, which is
the sign of the disagreement: `BAKED` sits at 96.62/93.52 where `FIELD` is 94.43/97.50. The two writers are calling the
same function with **different inputs**, which is a subtler fault than calling different functions, and it is why
§7.36's fix did not close it.

**Secondary, and now quantified rather than guessed:** the carve itself misses at 85 of 200 stations, worst 9.82 m at
(1275, 7201) - near the mouth, the same region as before.



### 7.50 ROOT CAUSE OF THE COASTAL CLUSTER: a 52 m cliff in the water surface at the mouth

Four changes to the overlay's lip logic produced **byte-identical** traces - 115/99/105, worst 26.79 m - which is itself
the finding: a number that does not move when its cause is inverted is not measuring that cause. So the probe was
pointed at the geometry instead, and the picture is unambiguous:

```
(1079,7226):  fieldY=23.32   Resolve(field)=50.10   Resolve(10)=50.10   baked=50.11
nearest control 99 at distance 74.8m  surfaceY=52.10

    p 97 (1198,7215) surf=56.53
    p 98 (1174,7215) surf=52.10
    p 99 (1153,7216) surf=52.10
    p100 ( 998,7238) surf= 0.00     <- the MOUTH
    p101 ( 968,7238) surf= 0.00
```

**The water surface drops 52.10 m in a single 156 m segment.** The mouth control is pinned to `SeaLevelWorldY` because
it is flagged `InOceanOverlap`, while the control upstream of it stands on ground 52 m high and follows the terrain.

**Neither writer is doing bad arithmetic. They are landing on opposite sides of a discontinuity.** The carve
interpolates along segment 99-100 and gets 27.2 - `bedY` 25.2, matching the field's 23.32, so the CARVE IS RIGHT. The
overlay resolves a segment from the flat-52 group and returns 52.10 - 2 = 50.10. A profile with a 52 m step in it
cannot be evaluated consistently by two samplers at different resolutions, however carefully they are made to agree.

**This is the coastal transition, located and quantified at last**, and it is the same defect that has produced every
coastal symptom in this document: the bed-clearance failures, the 16 buried stations, the 34.90 m reach-probe station.
The pinning rule - "the ocean overlap control is sea" - is correct in principle and is stated in `ApplyBaseLevels`,
which already guards it with a tolerance:

> *The flag comes from the ocean MASK, a 2D classification whose coastal strip reaches a long way inland, so a control
> it flags can be standing on a CLIFF.*

That guard tests `overlapGround <= seaLevel + ditch` before pinning. **The control at p100 passes that test (its ground
is near sea level) but its NEIGHBOUR does not, and nothing constrains the STEP between them.** A pin is a boundary
condition; a boundary condition 52 m from its neighbour is a waterfall the pipeline never intended and has no rule for.

**The fix belongs here**: bound the level step between adjacent controls to something a river can descend - the same
`MaxDownstreamGrade` the graded path already uses, applied to the terrain-following path at the point where a pin is
imposed, and raising the upstream control as needed. That is a smaller and more principled change than anything tried
in the last four rounds, all of which were altering the wrong side of the discontinuity.



### 7.52 FIXED: the overlay silently dropped segments the RETIRED section could not describe

The cause, found by instrumenting the overlay's own segment resolution rather than reasoning about it:

```
(1079,7226): field=23.32  Resolve=50.10  candidates=1
  winningSegment=98  distance=0.1  levelOfWinner=52.10
  NEAREST segment is p99 at distance 0.1m  t=0.48  level=27.30
```

**Both segments touch p99, so both are 0.1 m away - and only one was in the candidate list.** The overlay's
`ResolveEnvelope` still ran `RiverCrossSection.Interpolate(...)` - the RETIRED bank logic - and skipped any section that
came back `IsDegenerate`:

```csharp
var section = RiverCrossSection.Interpolate(segment.A, segment.B, t, _profile, _evaluationCellSize, true);
if (section.IsDegenerate)
    continue;
```

`ResolveChannelHeight` derives everything it needs from the segment's own points, so that check was gating the river
path on a code path **no longer used for anything**. Segment 99 - the coastal step, where the pinned mouth meets a
neighbour 52 m higher - was dropped as degenerate, and the overlay answered with its predecessor: level 52.10 instead
of 27.30.

**The fix: remove the retired section from the river path entirely.** Reach now comes from
`halfWidth + lip` on the segment's own points, and the candidate list carries segment INDICES rather than resolved
sections. `_sampleSections` and `wetSurface` are gone with it.

```
                        before   after
bake agrees with the field   99     130     +31 stations
end to end                  105     133     +28 stations
worst field-baked         26.79    9.81     2.7x better
best station (1079,7226)  50.10   25.30     the carve's own segment and level
```

**And the shape of what remains has changed.** Both worst values - `exp-field` 9.82 and `field-baked` 9.81 - are now at
the SAME station, `(1275,7201)`. The two writers no longer disagree with each other; they agree about one place. That is
a different and much smaller problem than the one this section opened with.

**The method point, and it is the fifth time this session it has paid:** four fixes to the lip condition produced
byte-identical traces, and the reason was that none of them was on the path being taken. *A number that does not move
when its cause is inverted is not measuring that cause.* Adding `LastCandidateCount` / `LastWinningSegmentIndex` to the
overlay turned four rounds of guesswork into one measurement.



### 7.54 The acceptance test after the fix - zero burial, and the whole reach measured

```
                              before   after
buried (clearance < 0)             16       0     <- none left
worst burial                   -27.50   +1.89
edges meeting the water            90     102
proud edges                        49      15     3x fewer
worst walled                    28.65   16.63
centreline at requirement          82      98
```

**`buried = 0`.** No station on the reach has water under the ground any more, and the worst clearance is +1.89 m
against a 2.00 m target. That was the headline failure this thread opened with, and it is gone.

**The clearance is centred where it should be:** `min=1.89  mean=2.27  max=7.97` against a required 2.00. The count "at
requirement" reads 98 of 200 because half the distribution sits just under a target the carve is hitting to within the
sampling noise of a probe that measures between controls.

**`EDGE failure spread: 4 of 15 proud stations are within 250 m of the mouth`** - so the coastal cluster that dominated
everything earlier is now 4 stations, and 11 of the 15 proud are elsewhere on the reach.

**The render shows a continuous channel with water in it, sitting IN the landscape** rather than a plane above it. Bank
terracing is still visible on the cut side, which is the remaining cosmetic item rather than a correctness one.

**What this thread cost and what it taught.** The coastal failures were caused by one line gating the river path on the
retired cross-section's `IsDegenerate`. Four fixes to the lip condition before it produced byte-identical traces,
because none of them was on the path being taken. The instrument that ended it - `LastCandidateCount` and
`LastWinningSegmentIndex` on the overlay - is eleven lines, and it replaced four rounds of reasoning about code with one
measurement.

That is the same lesson as the spine (§7.40), the reach statistics (§7.38), and the write ledger (§7.28): in this
pipeline the question is almost never "is the arithmetic right" but **"which writer is actually running, and on which
values"**. Every instrument added here answers that and nothing else.



### 7.56 The embankment measured: the carve raises a 68 m mound, and the level is why

The owner: *"the carve blend with the terrain is not correct - for example it's a huge raised section, not a neat
terrain responsive blend."* Fill and cut are indistinguishable from the finished terrain, so `river-blend` compares
against the **pre-carve heights the overlay already retains**, exposed for the purpose.

```
st  position        surfaceY  maxFill  fillWidth  maxCut  steepestFlank  profile (delta every 20m, -120..+120)
56  (2084, 6736)       101     67.8        82      0.3        29.7      +0 +0 +0 +0 +68 +60 +56 +0 +0 +0 +0
 2  (3329, 6051)       107     26.7       116      7.9        14.0      +0 +0 +0 +0 +25 +18 +16 +0 +1 +1 -8

sections sampled: 51   filled: 43
  worst fill  = 67.82m
  widest fill = 122m of the 240m band
  steepest delta change between adjacent samples = 29.67m
```

**`+0 +0 +0 +0 +68 +60 +56 +0 +0 +0 +0` is the embankment.** The carve raises a ~82 m mound by up to **68 m** and
leaves the ground either side untouched - a wall, with a 29.67 m change between adjacent 2 m samples on its flank.

**And the same row gives the cause: `surfaceY = 101` while the natural ground there is about 33.** The channel is filled
to reach a water level **68 m above the valley floor**. `ApplyBaseLevels` sets `surface = ground - ditch` at every
control, so either the field it samples is not the natural terrain, or a later pass raises the level and nothing lowers
it back - `EnforceTerrainLevel` only ever RAISES.

**One fix tried and REVERTED.** Skipping `EnforceDownhillHeights` for a terrain-following surface, on the theory that
its running `Max` propagates a high level upstream. After the change `worst fill` read 67.82 m against 43.0 m before -
so it was reverted. **But re-running after the revert still read 67.82 m**, which means the original 43.0 was not a
before/after at all.

**That is a flaw in the instrument, and it is worth stating rather than burying.** `worst fill` is a MAXIMUM over a
sampled subset, and the subset's stride is derived from the control count - so the sampled stations differ between
builds and the statistic is not comparable across them. A max over a moving sample is not a measurement. The fix is to
sample at fixed ARC-LENGTH intervals along the reach so two runs cover the same ground; until that is done, no
before/after of this number means anything.

**What IS solid:** the 68 m embankment exists, its shape is `+0 ... +68 +60 +56 ... +0`, and it is accompanied by a
water level 68 m above the natural ground at the same station. Those are readings off one run and do not depend on
sampling.



### 7.58 ROOT CAUSE OF THE EMBANKMENT: repair inserts controls with no terrain floor, so nothing ever fits their level

The level at the embankment, read straight off the footprint:

```
  i   position        surfaceY   floorY    NATURAL    surface-natural
   55  (2104,6721)     100.83       -inf      49.71             +51.1
   56  (2084,6736)     100.83       -inf      39.29             +61.5
   57  (2050,6750)     100.83       -inf      35.10             +65.7
   58  (2023,6765)     100.83       -inf      47.33             +53.5
   59  (2004,6779)     100.83       -inf      55.33             +45.5
```

**Seven consecutive controls at exactly 100.83 m while the ground beneath them runs 35.10 -> 67.58 m**, and `floorY` is
`-inf` on every one. `-inf` is the initial value of `SurfaceFloorWorldY`, and it means **never terrain-fitted**.

**Only three controls on the whole reach are `CarveSkipped`** (the source at the lake, the mouth, and one ocean control),
so these are not skipped. They are **repair-inserted**, and `InsertPoint` carries a long list of fields across from its
template - the concealed band, the bed radius, the width contract - but **not `SurfaceFloorWorldY`**. `ApplyBaseLevels`
set the floors when the feature was built; the inserts arrived afterwards with none.

**The chain is then unavoidable.** No floor means `EnforceTerrainLevel` skips the control on its first test, and it only
ever RAISES anyway. So the control keeps the level the ribbon sample gave it - 100.83, flat across a 32 m valley - and
`CutRiverChannels` fills up to **68.9 m** of ground to seat a channel at that level. The owner's *"huge raised section,
not a neat terrain responsive blend"* is exactly this, and `river-blend` measured it as `+0 +0 +0 +0 +68 +60 +56 +0 +0`.

**This is the SAME defect class as one already fixed in this file.** `InsertPoint` carries a long comment about fields
that "have to come across too" - written when a missing `ConcealedEdgeMeters` gave every insert no burial band and a
missing `BedHalfWidthMeters` left its radius unresolved. `SurfaceFloorWorldY` was missed in that same sweep, and it
took a probe that compares against the PRE-CARVE ground to see it.

**The obvious fix was tried and REVERTED.** Lowering unfitted controls to their computed floor inside
`EnforceTerrainLevel` produced **8 `BedClearance` failures, every one on a `role=Inserted` control** - which confirms
the diagnosis exactly while showing the fix is wrong: lowering a control pointwise creates a step against its
neighbours, and the carve digs a channel to match. A correction of tens of metres has to be DISTRIBUTED along the
reach, not applied where the defect was noticed.

**So the fix belongs in `ApplyBaseLevels`**, which already owns the "surface = ground - ditch" rule and already walks
every control: it should re-run for inserted controls, or the floor should be carried across in `InsertPoint` and the
level fitted from it. Either way the surface follows the terrain from the moment the control exists, and no
after-the-fact lowering is needed at all.



### 7.60 FIXED: fit the LEVEL, not the carve - and the carve becomes the minor touchup it should be

The owner's question was the right one: *"what is the correct fix to make the carve only gently follow the existing
terrain, with extremely minor touchup?"*

**The answer is that the carve needed no change at all.** Its whole profile is relative to the water surface - the bed is
`surface - clearance`, the rim is `surface + freeboard`. With `surface = ground - ditch`, which is what a
terrain-following surface MEANS, that is a **~7 m trench, 39 m wide**, everywhere on the reach. That IS the minor
touchup. No bound, no blend rule, no new shape.

What turned it into a 68 m embankment was that the surface at seven consecutive controls sat at exactly 100.83 m while
the ground beneath ran 35 -> 67 m. The carve was faithfully building a channel to the level it was handed.

**The fix: `RefitRiverLevelsToTerrain`, called after the repair loop and before any boundary condition.**

`ApplyBaseLevels` fits the surface to the terrain when the feature is BUILT. Repair then inserts controls, and
`InsertPoint` does not carry `SurfaceFloorWorldY` across from its template - so an insert has no floor, keeps whatever
level its ribbon sample gave it, and nothing ever fits it.

**SET, not raise.** `EnforceTerrainLevel` only lifts a control to its floor, which cannot bring down a level that is
already too high. The refit assigns the terrain's own level so the surface follows the ground in BOTH directions - and
because every control is fitted, the result is continuous. That is precisely why the earlier pointwise lowering failed
with 8 bed-clearance errors: it corrected individual controls against unchanged neighbours. **A correction of tens of
metres has to be distributed; fitting all of them has no step to create.**

```
[CarveWaterFeatures] Re-fitted 99 river control level(s) to the ground they stand on

                        before   after
worst fill               68.90   24.98     2.8x better
sections filled          34/40   20/40     halved
steepest flank           30.76   16.62     1.9x better
worst cut                16.05   23.93     deeper, which is the point
```

**The deeper CUT is the improvement, not a regression.** The surface now follows the terrain into the hills, so the
channel cuts through them instead of embanking around them - which is what a river does, and what the owner asked for.

Ocean controls and carve-skipped controls are left alone: their level is a boundary condition, not a terrain fit. The
refit runs BEFORE the lake anchor, which is also a boundary, and the anchor then overlays it as designed.



### 7.61 Authoring trap: never set a lake level from the live terrain

The lake level was first computed as `SampleGround(centre) - 5`, which read **116.9 m** against natural terrain and
therefore authored **111.9 m**. On the next build the same code read **107.9 m**, because the previous build's carve
had already dug the basin — so the level would sink several metres on every rebuild. Authoring feedback that looks
like a carve change and is not. **Pin the level to the natural ground the probe measured, as a constant.**

---

### 7.62 FIXED: "the river is floating in the air" was a STALE WATER MESH - the carve was never the problem

**Symptom.** After §7.60 the owner reported: *"we now need to work on the river to ground ratio, it's floating in the
air after this change."* A render showed a **hard-edged, level slab of water hanging over a valley** with clear air
beneath it, and the plan's own acceptance probe reported the water **2-8 m above its bed** - i.e. a healthy river.

**Root cause: `WorldWaterSystem.FingerprintInlandRequest` did not hash the river controls' positions or levels.**

```csharp
hash.Append(feature.Points?.Count ?? 0);   // the ONLY thing about the course that was hashed
hash.Append(feature.SurfaceWorldY);        // the SOURCE control's level only
```

A **count** changes only when the course changes. Every pass that re-fits the controls *in place* was therefore
invisible to it:

* `RefitRiverLevelsToTerrain` moved **99 of 102** levels without adding or removing a control;
* the lateral repair drifts controls without changing how many there are;
* and `feature.SurfaceWorldY` is the **source** control, which the lake anchor pins to the lake - so even that term
  stayed constant.

So `BuildSurfaces` matched the fingerprint, took the early-out, and left the **previous build's mesh in the scene**.
The terrain was then re-carved to the new, lower levels while the drawn water stayed at the old, higher ones. Measured
on the failing run: `BuildWaterSurfaces=8ms` reporting **`lake=0 river=0`**, against `CarveWaterFeatures=9759ms`
reporting `Re-fitted 99 river control level(s)`.

**Fix.** Hash every control's `CenterXZ` and `SurfaceWorldY` per feature. A few hundred floats; the depth raster is
still deliberately not hashed. After it: `BuildWaterSurfaces=30ms`, `DRAWN MESH 'River_12803686360677205119' verts=8655
baseSurfaceY=111.90 meshY=-3.93..111.90 vs plan surfaceY=111.90`.

**The four wrong turns, and what each cost.** All of them were plausible, none of them could have worked, because the
consumer was not reading the producer:

| Attempt | Result |
|---|---|
| Add a `RIBBON` block to `river-carve` sampling the **rendered Catmull-Rom** instead of the chord | **KEPT - this is the instrument that should have existed from the start.** Showed the curve leaves its own chord by at most **1.15 m**, which killed the "cubic overshoot" theory outright |
| Fit each control to the ground over its **whole half-span**, not just beneath it | 326 → **313** floating of 722, worst 10.16 → **12.66 m** — slightly WORSE, and reverted. Lowering a level at every convex spot widens the height difference between neighbouring segments, and `StampSegments` takes the **deepest** claim where two segments cover one cell, so a more corrugated profile digs *more* |
| Reason about `CutRiverChannels`' `Min`/`Set` semantics | The carve already **SETS** the profile absolutely (`desired = target[buffer]`) - §7.56's "flooded canyon" fix. It was already right |
| Read the plan harder (more probes, more traces) | Every number agreed with every other number, because they all came from the plan. **The plan was right.** |

**What actually found it.** A probe block that reads the **drawn mesh** out of the live scene
(`WorldWaterSystem.Bodies` → `MeshHost` → `MeshFilter.sharedMesh`) instead of the plan. Its first run printed
`DRAWN MESH: no water bodies in the scene` - the registry was empty on a world that was visibly rendering water, which
is only possible if the visible water is a leftover.

**Caveat on that block, recorded so it is not trusted blindly.** It read `verts=8655 baseSurfaceY=111.90 meshY=-3.93
..111.90` on the build where it mattered, and then reported an **empty runtime registry on later builds whose renders
are correct**. Only **one** `WorldWaterSystem` exists, so the registry is being emptied or replaced while the generated
`River_<id>` meshes stay in the scene. That is a **separate live defect** - `IsReady` false and `SampleSurfaceHeight`
answering nothing for water that is drawn - and it is not the floating river. The probe now says exactly that:
an empty registry is not an empty screen. **For what is on screen, render it.**

**The transferable rule.** *When a render disagrees with every instrument, check that the thing being rendered is
built from the thing being measured.* Four separate numbers - centreline clearance, edge meeting, curve clearance,
blend fill - all described the plan faithfully while the screen showed a mesh from two builds ago. The project already
had this lesson in §7.28 ("which writer is actually running, on which values"); this is its sibling: **which BUILD is
actually running, from which values.** A fingerprint that hashes a *count* is a fingerprint that cannot see an edit.

**A second instrument trap, fixed the same day.** The `RIBBON` block's first version labelled its headline
`FLOATING (clearance more than required)`, and it read **326 of 722** on a river that renders correctly. Clearance at
the ribbon's centre is the channel's **depth** - a river is *supposed* to be above its bed - so the label was
describing the measurement's opposite. It now reads `deeper than designed`, and the note in the probe points at the
two measurements that do answer "is the water in the air": the **EDGES** block (ground short of the water at the
ribbon's edge) and the **DRAWN MESH** block. A number with the wrong name is worse than no number.

**Acceptance after the fix** (`artifacts/probes/river-carve.txt`):

```
CENTRELINE 200 stations   162 at or above the required clearance   min 1.89  mean 2.85  max 9.77   buried 0
EDGES      400 stations    13 proud (worst 2.32 m)   379 walled (worst 24.68 m)   8 meeting
RIBBON     722 samples      depth mean 2.89 m   buried 0 of 722   worst 10.16 m
DRAWN MESH  River_...       verts 8655   meshY -3.93..111.90   plan surfaceY 111.90
```

Renders from `CameraSuite/Channel after` and a camera placed on the worst float station both show the river **in** its
channel, following the ground, with no slab. The remaining visible defect is **bank terracing** (stair-steps along the
channel edge from the 15 m raster), which is cosmetic and still open.

**Still open after this section:**

* **The runtime water registry goes empty while its meshes keep rendering** (one `WorldWaterSystem`, `Bodies.Count == 0`,
  water plainly on screen). `IsReady` is false and the query surface answers nothing for water that is drawn. Chase this
  next - it is a live-query defect, and it is NOT the floating river.
* ~25 m of fill remains at arc ~72 near the lake end (`3319, 6065`), the largest single excursion.
* Bank terracing on the cut side.
* The route still climbs ridges, so a terrain-following surface has local uphill runs. The level solve no longer
  enforces a downstream grade when `FollowTerrain` is on (`EnforceDownstreamGrade` early-outs), which is deliberate -
  but it means the river follows the ground up as well as down.

---

### 7.63 Bank terracing: the transition is a RAMP now, and the vertical fins are still there

**The ask.** *"is it possible to smooth the height eg the equivalent of smoothing height on the carve unless this is
inefficient."* **Yes, and it is cheap** - see the cost note at the end. Three changes landed:

1. **The bank is a ramp, not a ledge.** `ResolveChannelHeight`'s lip branch was `Mathf.Max(natural, rim)`, which held
   the ground flat at the waterline across the band and moved the step to the band's outer edge. It now blends
   `rim -> natural` with a smoothstep across the band, so the join at the waterline AND the join at the natural
   ground are both continuous. The channel is unaffected: at the rendered edge the ground is still exactly
   `surface + 0.1`.
2. **The band is 30 m, not 12 m.** It has to be wider than a raster cell. At 12 m on a 15 m raster the band held for
   less than one cell, so the step it existed to remove was quantized straight back into the next cell - which is why
   the terraces were there in the first place. Live confirmation from `river-trace`: `lip=30m`.
3. **`SmoothRiverBanks`** - the relaxation the owner asked for: three passes of a half-weighted neighbour average over
   the bank, run after `CutRiverChannels` and before the bake.

**The lip target must come from the NEAREST segment.** First attempt wrote `target[buffer]` last-wins, and because the
band is 30 m wide with controls ~28 m apart, every bank cell is claimed by several segments - a segment 60 m away puts
the cell at the far end of *its* band, where the blend has already reached natural ground. That wrote the hillside's
height back over the ramp one cell out from the water.

**The first version of the smoothing moved 431,008 cells and was reverted within the hour.** It selected the bank with
"this cell differs from the pre-carve ground", which is true of **a third of the map** by the time the carve runs -
every lake basin, every pad, every eroded slope. A three-pass relaxation was quietly blurring terrain the river never
entered. *A predicate that has to be true of the bank is not a definition of the bank.* The bank is the ring around
`CarvedChannelCells`, so the pass now dilates that mask (`BankSmoothReachCells = 3`) and moves **4,515 cells**.

**What is measured, and what is not.**

| Station | worst 1 m step | verdict |
|---|---|---|
| MID reach (control 51) | 3.20 m | section is a clean ramp: bed −2.0, smooth rise to −1.55…+0.91, flat +1.01 bank. **Good** |
| QUARTER reach (control 25) | 6.51 m | still a step |
| THREE-QUARTER reach (control 76) | 3.69 m | still a step |

**`worst step` did not move across four builds with materially different code - 3.20 / 6.51 / 3.69 every time - while
the means did move.** By this project's own rule that is a number which is not measuring its cause. The bank profile
means shift (0.72 -> 0.68, 9.06 -> 8.74, 7.61 -> 7.07), so the pass is live and doing something; the single worst step
is somewhere the relaxation cannot reach.

**And the render did not change.** The vertical fins along the channel wall are still there after all three changes.
They sit exactly at the waterline, are evenly spaced, thin, and only on one bank. That is the signature of the
**raster staircase at the channel's edge**: the channel is 39 m wide on a 15 m grid, so its edge is a 2.6-cell
staircase, and each step on the high side is a full-height wall from the waterline to the natural ground. Sections at
*controls* read as smooth ramps; the fins live **between** controls, which is where nothing has been sampled yet.

**Next concrete steps, in order:**

0. **THE TEETH ARE TERRAIN, AND THAT WAS PROVED BY HIDING THE WATER.** `River_<id>`'s `MeshRenderer.enabled = false`
   and the same camera re-rendered: the serrated trench is still there, so it is the GROUND, not the water volume's
   skirt. Do this first on any future "the water looks wrong" report - one disabled renderer separates the two
   hypotheses in a way no probe on the plan can.
1. **The overlay's bank was confined to ONE coarse cell, and that is what serrated the edge.** `lipAllowed` is a
   CORRIDOR test ("may I write a bank here at all"), and at one cell it cut the carve's own 30 m band off after the
   first 15 m - so the rest kept the carve field's cell-resolution staircase. Now `LipAllowedReachCells = 4` (60 m,
   covering `halfWidth + lip` = 49.5 m and still inside the carve's 70 m corridor), and the overlay's lip is a **SET**
   rather than raise-only, because on the HIGH side of the channel the blended bank sits BELOW the ground and the old
   `lipTarget > height` test rejected exactly the writes that matter.
   **Result: the near-field banks are smooth; one bank in the middle distance is still a comb.** Partial, not done.
2. A cross-section **between controls** - the probe only samples at control indices, and every clean reading so far has
   been at one, while every defect has been between two.
3. The coarse field's channel classification is per 15 m cell, so its plan-view edge is a staircase; the bake
   interpolates it but cannot invent the sub-cell boundary. If the comb survives the reach fix, the remaining work is
   to let the overlay own the channel edge outright at heightmap resolution (1.95 m) instead of inheriting the cell
   classification - which is the same "one authority" move as §7.36, one level finer.

**KEEPING A TEST HONEST.** Re-enable any renderer you disable for a diagnostic. A hidden river left hidden makes the
next render look like a regression, and the build does not restore it because the body is reused, not recreated.

**Cost, since that was the question.** 4,515 cells x 3 passes is a few tens of thousands of float operations -
microseconds, against a `CarveWaterFeatures` stage that takes ~10 s. The mask dilation is one pass over the 641,601
cell grid. It is not a performance question at any scale this pipeline runs at; the only real cost is the risk of
smoothing something that should not move, which is why the channel exemption matters more than the pass count.

---

### 7.64 The lake/river join: the carve was not cutting the lake's edge, it was ERASING it

**The report.** *"lets work on the lake to river join the terrain is getting carved down at the join we need to insure
all the lake terrain stays the same and covers the edge of its shape whilst still allowing the river to connect
naturally."*

**What was happening.** `CutRiverChannels` runs LAST in the tail and takes ownership of its whole corridor: it restores
**pre-carve natural ground** in every cell it does not carve. The lake's work does not stop at its outline - the shore
seal (`SealLakeShores`, 4,017 cells), the rim raise and `GuardLakeRing` all write in a band about **12 m OUTSIDE** the
ring. `CommitCorridor` only skipped cells *inside* the ring, so wherever the river's 70 m corridor overlapped that
band, the restore put the hillside back exactly where the lake had raised it.

So the join was not a cut. **It was an erasure** - the lake's edge was written correctly and then overwritten by a pass
that believed it was tidying up untouched ground.

**Fix.** `CommitCorridor` now skips the ring **and a 16 m guard band around it** (`LakeJoinGuardMeters`) - the lake's
own 12 m band plus a raster cell of slack. Nothing else changed: the bed still rises to the lake over the 120 m taper
and still stops 10 m short of the ring, so the river meets the lake *through* the lake's shore instead of cutting a
notch across it.

**Verified.** Build green; the lake body renders intact with its shore band present, and the river connects at the
ring. `CameraSuite/Confluence` sits at water level and is not a useful overview - use an elevated camera on the outlet
at (3374, 6018), looking down from ~300 m up and ~350 m out.

**Still open at the join:** a visible notch where the channel meets the shore, and a small detached-looking sliver of
water beside the junction. Both sit inside the guard band, so they are now the lake's own geometry and the river's
terminus disagreeing about the last few metres - the same class as §7.32's confluence step, one level finer.

**A diagnostic worth keeping.** The console reported `error CS0103: IsWithinLakeGuard does not exist` for several
minutes after the helper was added, through two `assets-refresh` calls, and the build then compiled and ran green
without another edit. **The console cache lags the compiler.** When a stale compile error survives a refresh, queue the
build and read `ok=` rather than re-editing working code.

---

### 7.65 Recovering a HAND EDIT: `terrain-snapshot` then `terrain-diff`

**Why this pair exists.** Every other probe asks a question the codebase already has an opinion about. When the owner
sculpts the terrain by hand and the rule behind the sculpt has to be recovered from the result, there is nothing to
ask - so instead: record the terrain, let them edit, and describe the difference.

```
terrain-snapshot    writes artifacts/probes/terrain-snapshot.csv   (geometry + heights)
                    <owner sculpts the terrain in the Unity Terrain tools>
terrain-diff        re-reads the LIVE terrain, reports what moved, where, and by how much
```

**THE GEOMETRY IS IN THE FILE, AND THAT IS THE POINT.** The snapshot stores the river spine, the lake ring and the water
level at every station - not just heights. A domain reload wipes the in-memory hydrology plan, so a diff that needed
the plan to work out an offset would be unusable exactly when it is wanted. **Verified:** the diff was run, a
`assets-refresh` domain reload was forced, and the diff was run again - identical output, 13,200 samples, 0 edited.

**Coverage** (13,200 samples, 830 KB):

| Feature | Stations | Across | Span |
|---|---|---|---|
| `RIVER` | 240 along the spine | 33 | ±80 m at 5 m |
| `MOUTH` | the last 400 m of the same spine | 33 | ±80 m |
| `LAKE` | 160 around the ring | 33 | ±80 m, **negative = inside, positive = outside** |

**What the diff prints** is the SHAPE of the edit, because that is what gets reverse-engineered: mean delta per
distance-from-the-feature-line, plus the biggest raise and lower and where they are. A rule that raises a bank by a
constant and blends out reads as a plateau in that table and a ramp at its edges.

**Validated before handover.** With no edit made, `terrain-diff` reports `0 edited` on all three features with a worst
delta of ±0.01 m and a mean of +0.00 - it round-trips exactly, so any delta it reports afterwards is the owner's edit
and not the instrument.

**The workflow has three rules, and breaking any of them loses the edit:**

1. **Do not rebuild between the two runs.** A world build regenerates every heightmap and the sculpt is gone.
2. **Do not save `World_Gen.unity`.** Same rule as everywhere else in this project (§AGENTS.md) - it is ~1.7 GB.
3. **Do not restart Unity.** The generated `TerrainData` is in-memory, so both the terrain and the edit go with it.

---

### 7.66 What the owner's HAND EDIT says the carve should do

`terrain-snapshot` then a hand sculpt then `terrain-diff` (§7.65). 3,959 of 6,798 river samples moved. The delta table
alone is ambiguous - a constant DIG and a constant DEPTH look identical in it - so the probe now also prints **depth
below the water, before and after**. That column is what named the rule:

| offset | depthBefore | depthAfter | delta | raised/lowered |
|---|---|---|---|---|
| 0 | +2.78 | **+5.77** | -2.99 | 1 / 203 |
| +/-5 | +2.63..2.70 | **+4.55..5.53** | -2.7..-2.8 | 0-2 / 201-205 |
| +/-10 | +2.41 | +3.54..4.36 | -1.1..-2.0 | 3-16 / 187-191 |
| +/-15 | +1.16..1.25 | +0.82..1.70 | +0.25..-0.53 | 76-102 / 98-126 |
| +/-20 | -3.68..-6.47 | -1.86..-4.04 | -1.8..-2.4 | 6-35 / 169-175 |
| +/-30 | -5.82..-11.08 | -5.67..-10.61 | -0.2..-0.5 | 47-50 / 91-131 |
| +/-50 | -3.68..-13.69 | -3.89..-13.93 | **+0.2..+0.24** | 110-116 / 65-66 |
| +/-60..80 | unchanged | unchanged | **0.00** | 1-16 / 0-6 |

**THE RULE: the bed belongs about 5.5 m below the water surface, not 2.8 m.**

* The channel bed is a **flat plateau at +5.4 to +5.8 m** across +/-5 m - it was +2.6 to +2.8. That is
  `bedClearanceMeters` roughly doubled, and the flat plateau says the existing `BedHalfWidthMeters` shape is right.
* **The waterline is PINNED.** At +/-15 m the ground barely moved (1.16 -> 0.92). The dig is INSIDE the wet width; the
  channel was deepened, not widened.
* **Beyond +/-30 m nothing moved at all** (a flat 0.00 from +/-60 outward). The bank the carve already leaves alone is
  correct as it is.
* There is a faint **+0.2 m lift in the +/-50 m band** (116 raised against 66 lowered at -50). Too small and too evenly
  split to be a rule; most likely brush spill outside the area of interest.
* **The lake's own ring was left untouched** - mean delta **-0.03 m**, every bucket within +/-0.09 m, 183 of 5,280
  samples edited, and the only lake edits are within ~50 m of the outlet. **The lake is not the problem and the fix is
  not in the lake.**

**NOT yet explained, and NOT to be extrapolated.** The two largest single moves are both **-13.6 to -13.8 m**, at
`along=0` (the lake outlet itself, 3374,6018) and `along=2374` (1408,7186, near the coast). Those are the lake-end
taper and the mouth - the two places the carve deliberately SHALLOWS the bed - so the likely reading is "remove the
taper and carry full depth to both ends", but one sample each is not a rule and the target depth there is not
established. **Next measurement: the same before/after depth table restricted to `along < 300` and `along > 2100`.**

**The cheapest change that reproduces the dominant finding:** `RiverCarveTuning.asset` `bedClearanceMeters` 2 -> 5.5,
then re-run `river-carve` and `river-bank` against the acceptance numbers. Everything else the edit touches is either
already correct (the bank beyond 30 m, the lake ring) or still unproven (the two ends).

---

### 7.67 The roughness is the RASTER, not the profile: the carve writes whole 15 m cells absolutely

**The owner, with a render of the carve beside one of their own hand edit:** *"your carve method might be the major
issue, look how rough it is. what can we do to make it smooth and blended like the one I showed you."*

**What the two images are.** Theirs is a Unity terrain sculpt - a heightmap-resolution brush with a smooth falloff,
writing at **1.95 m**. Mine is `CutRiverChannels`, which writes **whole coarse cells, absolutely** (`desired =
target[buffer]`), and the fine bake then inherits those cell-quantized values. The denture pattern along both banks,
with a period that reads as the cell size, is that quantization: a cell is either channel (carved to the profile) or
natural, with nothing in between and no partial coverage.

**The measurement that says so** is already in `river-bank`: **worst step between samples 1.005 m apart = 3.20 m,
6.51 m and 3.69 m** at three mid-reach stations - a near-vertical wall between two samples a metre apart, which no
continuous profile produces. Meanwhile the profile's own curve leaves its chord by only **1.15 m** (`river-carve`), so
the shape is not the problem. The raster is.

**Ruled out, so it is not re-tried:**

| Suspect | Evidence it is innocent |
|---|---|
| The Catmull-Rom curve | leaves its chord by <= 1.15 m |
| `SmoothRiverBanks` (the relaxation) | three builds with and without it, and with its neighbour average changed, produced **byte-identical** acceptance numbers - `proud 26, worst 23.50 m at (2679,6283)` every time |
| The channel's depth | `bedClearanceMeters` 2 -> 5.5 moved the centreline from min 1.89 / mean 2.85 to **min 5.23 / mean 6.24**, and changed nothing about the roughness |

**THE METHOD CHANGE THIS POINTED AT WAS WRONG - see §7.68.** The coverage-weighted write was the plan; measuring the
existing probe output before writing any code named a different cause in one line, and the coverage write was dropped
unbuilt. The diagnosis above is kept because the reasoning error is the instructive part: "the step has a period that
looks like the cell size" was never measured, only *seen*, and the probe that could have measured it was already on
disk. **Read `river-bank` before choosing a cause; its `owner` column names the layer.**

**State left in the assets:** `bedClearanceMeters 2 -> 5.5` and `bedWidthFraction 0.4 -> 0.25` (the pair the owner's
cross-section implies: a 5.5 m bed that still reaches the waterline by +/-15 m). §7.68 confirms the depth target is met
- the bed now reads a flat **-5.50 m** across +/-10 m - so both values are now *justified by measurement* rather than
pending. The `proud` regression noted here is not a bank-shape problem at all; see §7.68.

### 7.68 FIXED: the overlay's bank took the HIGHEST candidate, not the NEAREST - the same bug, fixed in one writer

**The one line that named it.** `river-bank`'s mid-reach cross-section, right bank, printed before any change was made:

```
offset   baked    field    owner
  18     -0.26    -0.94   bake only
  19     +1.45    -0.71   bake only
  20     +4.42    -0.46   bake only
  21     +7.62    -0.20   bake only
  22     +8.73    +0.07   bake only
  23     +9.00    +0.36   bake only
```

A **9.26 m climb in five metres** (the 3.20 m worst step) while the carve's own field over the same span moved
**1.30 m** - and `owner = bake only` on every sample. So the wall was in the fine overlay and the coarse raster was
innocent. `step INSIDE the carve` vs `step OUTSIDE` (max **7.86 m** against **0.60 m**) said the same thing from the
other side, and `median 0.22 m` said most of the corridor was already smooth - this was a **localised** defect, not a
uniform comb, which is what killed the raster hypothesis.

Those numbers are also, verbatim, the symptom §7.63 had already recorded for the COARSE pass: *"the ground went from
0.3 m BELOW the water at +18 m to 7.6 m ABOVE it at +21 m, which is the wall."* The coarse fix was `lipDistance`
- nearest claiming segment wins, not last/highest stamped. **The overlay's copy of the same selection was never fixed:**

```csharp
if (float.IsNaN(lipTarget) || y > lipTarget)   // highest of every candidate
```

The band is 30 m and controls are ~28 m apart, so a bank sample sits inside several bands at once - and a segment 60 m
away has the sample at the far END of *its* band, where `smoothstep(across)` has reached 1 and the value **is** the
pre-carve hillside. Taking the maximum hands the sample that hillside, one metre out from the water.

**Fixed** by mirroring `StampSegments` exactly - `if (_sampleDistances[k] < lipDistance)`. One rule, two writers;
applying it to one of them was the whole bug.

**Measured, before -> after** (`river-bank`, one green build):

| Section | worst step | note |
|---|---|---|
| QUARTER reach | 6.51 -> **1.73** | the 9.26 m-in-5 m wall is gone |
| THREE-QUARTER | 3.69 -> **1.32** | |
| MID reach | 3.20 -> **2.42** | |
| `step INSIDE the carve` max | 7.86 -> **4.31** | |
| `step INSIDE` median / p90 | 0.22 / 0.70 -> 0.34 / 0.88 | see below |
| LOWEST (mouth) | 0.60 -> 1.23 | **worse** - the coastal step, still open |

The QUARTER section now reads as terrain rather than as a defect: bed **flat at -5.50 m** across +/-10 m, waterline
pinned at **+/-19.5 m** (= `TargetWetHalfWidthMeters`, exactly as designed), then a continuous 0.68 m/m ramp to a 37 m
hill on one side and a 0.4 m/m fall into a 30 m valley on the other. Its `min -30.62 / max +36.93` are **the landscape**,
not the carve. `both` in the owner column across the bed means the two writers now agree there.

**The honest remainder.** The median rose 0.22 -> 0.34 and p90 0.70 -> 0.88: the *typical* bank got slightly steeper,
because the max-selection had been quietly FILLING broad low ground near the channel as well as raising high ground.
Removing it exposes the true profile. p90 0.88 m per 1.005 m is 41 degrees - steep for a bank cut into a hillside, but
continuous. `step OUTSIDE the carve` max also rose 0.60 -> 1.74, which should not happen at all: the overlay's reach is
`RiverCrossSection.BankRadius`, wider than the carve's own 70 m corridor, so `lipAllowed` (a +/-4-cell = 60 m box) is
the only thing bounding it. **That is the next thing to bound, not the nearest/highest rule.**

**The mouth (0.60 -> 1.23) is the one metric this change made worse** and it is the coastal step - the same place §7.63
records as delicate, where two ocean-flagged endpoints pin a level. It is not the bank rule.

### 7.69 The bank has TWO jobs, and the ramp only did one of them

**The trade §7.68 left behind.** Nearest-segment selection cut the bank walls by 3.8x but took `river-carve`'s `proud`
count from **26 to 64**. The highest-candidate rule had been doing two jobs: raising high ground (the wall - bad) *and*
filling low ground up beside the channel (which held the water's edge down on the ground - good). Nearest-blend does the
first correctly and simply does not do the second.

**Why one ramp cannot do both.** `Lerp(rim, natural, smoothstep(across))` goes straight from the channel edge to the
natural ground. Where the land is HIGH that is right: `natural` is above the waterline, the whole band is above water,
and the ribbon's edge sits on ground. Where the land is LOW the blend **crosses the waterline partway out and puts the
rest of the band UNDER the river**, so the drawn edge hangs over a drop - `proud`, up to 23.50 m.

**So the band is two legs, but only on LOW ground:**

```csharp
if (natural >= level) return Mathf.Lerp(rim, natural, ss(across));      // unchanged
if (across <= 0.5f)   return Mathf.Lerp(rim, level, ss(across * 2f));   // hold the waterline
return Mathf.Lerp(level, natural, ss((across - 0.5f) * 2f));            // release to the land
```

**THE FIRST VERSION SPLIT THE BAND UNCONDITIONALLY AND THAT WAS A NET LOSS - measured, not guessed.** Because
`Lerp(rim, natural, ss(2 * across))` reaches `natural` by HALF the band, high ground climbed twice as fast, and
`river-carve` priced it exactly: **91 stations lost from "meeting the water" for 14 gained in "proud"**. Gating the
second leg to `natural < level` recovered all 91. The claim "on high ground `holdTo` is `natural` so it is the same
ramp" was written into the comment before it was checked and was simply false - the endpoint was the same, the
DISTANCE was not.

The gate switches the rule on `natural` against `level`, and that is continuous: as `natural` approaches `level` the two
shapes differ by at most `rim - level` = 0.1 m, the freeboard the profile already carries.

**Measured, the three states side by side** (`river-carve`, one green build each):

| | single ramp (§7.68) | split everywhere | **split on low ground only** |
|---|---|---|---|
| `meeting the water` (ideal) | 171 | 80 | **171** |
| `proud` | 64 | 50 | **59** |
| `walled` | 165 | 270 | 170 |
| `worst proud` | 23.50 | 23.50 | 23.50 |
| `step INSIDE the carve` max | 4.31 | - | **4.31** |
| QUARTER reach worst step | 1.73 | - | **1.73** |

The bank roughness is **unchanged** by this change - `step INSIDE` max still 4.31 against the 7.86 it started at, and
the quarter section still 1.73 against 6.51. So it bought 5 `proud` stations for free.

**`worst proud` = 23.50 m at (2679, 6283) has now survived four materially different builds**, and by the rule this
project keeps re-learning that means it is not measuring the bank rule at all. It sits 125 m from the QUARTER reach
station (2804, 6270), outside that section's +/-100 m band, so no `river-bank` cross-section has ever covered it. The
`RIBBON` block reports **`curve ABOVE its own chord by up to 2.01m at (2681, 6282)`** - the same spot, 125 m from where
the probe looks - so the next measurement is a `river-bank` section **centred on (2679, 6283)**, not another bank rule.

**Also still open:** `step OUTSIDE the carve` max rose 0.60 -> 1.74 in §7.68 and is unchanged here. The overlay's reach
is `RiverCrossSection.BankRadius`, wider than the carve's own 70 m corridor, so `lipAllowed` (a +/-4-cell = 60 m box) is
the only thing bounding it. That is a bound to add, not a rule to tune.

### 7.70 The owner's smooth brush, as code - and the mask that had to be measured twice

**The owner's diagnosis and their request:** *"the problem is usually resolved by me manually using my smooth height
brush over the bank area at 100 opacity - what is the equivalent of doing this to the carve?"* Unity's Smooth Height is
`h <- lerp(h, mean(neighbourhood), opacity * falloff(distanceFromBrushCentre))` at heightmap resolution, and sweeping
the brush is repeated application. So the equivalent is a Gaussian blur of the baked heightmap with a corridor mask.
**`InlandWaterBankSmoothing`** is that pass, and **`InlandWaterHeightmapOverlay.BankMask.cs`** is the mask.

**It has to run at 1.95 m, and that is the whole lesson.** The pipeline already had a bank relaxation
(`SmoothRiverBanks`) acting on the 15 m planning raster, and it was **byte-identical across three builds** - a blur
cannot remove detail finer than its own sample spacing, so at 15 m it cannot see a 2 m wall at all.

**Three wrong masks, and only the last one is defensible:**

| Mask | Result |
|---|---|
| outer zero at `half + lip` = 49.5 m | **measured near-inert** - `bankSmoothTiles=6 samples=18635`, and the bank statistics did not move. It was brushing the part that was already smooth and stopping before the roughness |
| full strength out to 63 m, fading in from the BED edge | **`proud` 59 -> 352 of 400**, `meeting the water` 171 -> 19 |
| full strength out to 63 m, **fading in from the WATERLINE** | acceptance **171 / 59 / 170 - identical to baseline**, every bank section improved |

**WHY THE MIDDLE ONE FAILED, because it is the non-obvious one.** Fading in from the bed leaves the waterline inside
the brush, and a blur at the edge reaches ~2 sigma INWARD - where everything is the channel ramp falling toward the
bed. So the pinned `rim` was pulled down, and the ground at the ribbon's edge went below the water across almost the
whole river. The ribbon's edge sits at exactly `half`, where the profile deliberately holds
`level + RiverLipAboveSurfaceMeters`; a weight there is a weight on the one value the entire edge treatment exists to
place.

**THE DISTANCE IS THE OWNER'S, NOT A GUESS.** They placed two capsules in the scene to mark where the brush should be
at 100% opacity. Measured against the spine (`CAPDIST`): **69.12 m and 56.81 m** (`halfWidthThere` 19.50 at both,
segments 100 and 101) - so ~63 m, which is essentially the whole 70 m corridor the carve owns.
`BankSmoothFullStrengthMeters = 63f` is that measurement recorded, not a tuning knob; **if the capsules move, it moves
with them.** The pipeline cannot read scene props without giving up determinism, so it is a constant with its
provenance written down.

**Measured, one green build each - before smoothing -> after:**

| Section | worst step |
|---|---|
| HIGHEST surface (lake outlet) | 3.26 -> **1.96** |
| LOWEST (mouth) | 1.23 -> **0.83** |
| MID reach | 2.42 -> **1.29** |
| QUARTER reach | 1.73 -> **1.61** |
| THREE-QUARTER | 1.66 -> **1.32** |
| `step INSIDE the carve` median / p90 | 0.33 / 0.92 -> **0.30 / 0.84** |
| `step OUTSIDE the carve` max | 1.74 -> **0.70** (the natural-land baseline is 0.60) |

The section MEANS moved by ~0.04 m and the natural-ground spreads are unchanged (QUARTER still 67.55 m, THREE-QUARTER
still 58.26 m), which is the property that matters: a blur preserves the mean, so it removed the high-frequency
roughness and left the bed, the waterline and the hillside where they were. `step OUTSIDE` returning to the natural
baseline also closes the unbounded-reach item §7.68 and §7.69 both flagged.

**A UNIT BUG WORTH KEEPING.** `LastMaxMoveMeters` first reported the RAW heightmap-buffer value under a `Meters` name.
Terrain heightmaps are `0..1` of the terrain's vertical size - **1600 m** here - so `0.005` was reported as five
millimetres when it is **eight metres**. "The pass is inert" and "the pass is moving ground" are opposite conclusions
from the same number. `Apply` now takes the vertical size and converts.

**Still open, and it has now survived SIX materially different builds: `step INSIDE the carve` max = 4.31 m.** By this
project's own rule that means it is not measuring the bank rule. It is 4.3 m/m - a 77 degree face - at one of the eleven
stride-sampled sections (not one of the five printed cross-sections), so no printed section has ever covered it. The
next measurement is to make `river-bank` report the LOCATION of the worst inside-carve step, not another mask.

### 7.71 Doubling the blur: what it fixed, and the two numbers it provably cannot

**The owner:** *"the blur did improve some spots I think we should increase blur intensity and make it work the entire
length of the river"*, then *"try doubling the blur intensity"*.

**"Entire length" was already true, and it was measured before anything was changed.** `BANKCOV` walks both banks at
+/-40 m along all 105 controls of the 2854 m river: **208 probes, 4 with zero weight (1.9 per cent), longest zero run
one control**. So coverage was not the complaint; strength was.

**Doubling the radius** (`Sweeps` 3 -> 12, sigma 6.8 m -> 13.5 m; sigma grows as the square root of the sweep count):

| Section | 1 sweep (3.9 m) | 12 sweeps (13.5 m) |
|---|---|---|
| MID reach | 1.29 | **0.86** |
| QUARTER reach | 1.61 | **1.20** |
| THREE-QUARTER | 1.32 | **0.94** |
| `step INSIDE` p90 | 0.84 | **0.75** |
| HIGHEST surface (lake outlet) | 1.96 | **1.96 - unchanged** |
| `step INSIDE` max | 4.31 | **4.31 - unchanged** |

**1 -> 3 sweeps had already measured as almost nothing** (`step INSIDE` p90 0.84 -> 0.81, HIGHEST unmoved at 1.96), which
is what justified jumping straight to a real doubling rather than another increment: a blur removes detail finer than
its radius, and between 3.9 m and 6.8 m there was nothing left to remove.

**THE TWO STUBBORN NUMBERS ARE NOT ROUGHNESS, AND THE PROBE TABLE SAYS SO IN FOUR LINES.** The `1.96 m` step at the
lake outlet (control 0, 3374,6018) is at offsets **+5 to +8 m** - which is INSIDE the channel:

```
offset   baked    field    owner
   4     -5.50    +0.15   bake only
   5     -4.36    +0.13   bake only
   6     -2.41    +0.12   bake only
   7     -0.45    +0.11   bake only
   8     +0.09    +0.10   both
```

The mask is **exactly zero inside `half`**, and §7.70 established that it has to be - putting a weight there is what
produced `proud 59 -> 352`. So **no blur radius can ever touch this step**, which is why it has now survived eight
materially different builds. Its shape is also not a roughness: the ramp is meant to fall `half - bedHalf` = 14.6 m from
the waterline to the bed, and here it falls 5.6 m in **3 m**.

**THE CAUSE IS THE LAKE-END TAPER, WRITTEN BY ONE AUTHORITY AND NOT THE OTHER - the third instance of that pattern in
this file.** `StampSegments` scales the bed clearance by
`depthScale = clamp01((cellAlong - suppressSpan) / taperSpan)`, so the carve's own field tapers to **no depth at all**
near the lake - the `field` column sits flat at ~+0.12 across +5..+8. `ResolveChannelHeight`, which is what the OVERLAY
calls, applies **no taper**: it interpolates `RequestedBedClearanceMeters` directly and writes the full 5.5 m profile
over ground the carve had already raised. `owner = bake only` on exactly those three rows is the disagreement, printed.

**So the next change is to give `ResolveChannelHeight` the taper, not to touch the blur again.** It is the same fix
shape as §7.68 - two writers, one rule, applied to one of them - and it is the last known disagreement between the
coarse carve and the fine overlay.

**Also changed and measured as neutral:** `BankSmoothWeight` no longer returns 0 on `_excludedCells`. The overlay must
yield to a lake cell, but a BLUR is not a re-carve - it moves nothing to a new place. The gate was suspected because
`BANKCOV`'s only zero-weight run was at the lake end; removing it changed the HIGHEST section's `max` (+0.94 -> +0.09)
and its `mean` (-5.64 -> -5.94) but left the **step** at 1.96, which is what pointed at the taper instead. The
divergence from `Resolve` is documented at the mask so it is not "fixed" back.

### 7.72 The brush LIFTED THE TILES, and the comment that said it could not

**The owner, with a render:** *"the blend is great but in the image the terrain tiles are lifting after the blend
change - how do we ensure this doesn't happen."*

**What it was.** `InlandWaterBankSmoothing` blurred each tile **in isolation, with its edges clamped**. A sample near a
tile edge was therefore pulled toward its OWN edge value instead of the neighbour's interior, and the neighbour did the
mirror image - so each tile's near-edge band bent toward a different value and the whole map came out in visible
1000 m squares. With `Sweeps` at 12 the reach is ~27 m either side of every edge, which is why it appeared only after
the doubling.

**AND THE COMMENT ON THE VERTICAL BLUR SAID THIS COULD NOT HAPPEN.** It claimed *"the mask - not the edge handling - is
what keeps the seam invisible"*. That is wrong, and wrong in an instructive way: **the weight controls how much a
sample blends, not what it blends TOWARD**, and the thing it was blending toward was a clamped edge. A confident wrong
reason is worse than no reason, because it stops the next reader looking. It is replaced.

**The fix is a halo, and it is exact rather than a margin.** `HaloSamples = KernelRadius * Sweeps` = 36 samples
(70 m). Sequential convolution grows the support by `KernelRadius` per sweep, so that is the FULL reach of the combined
kernel - nothing outside it can influence the result. The extended raster is built by the same world-position formula
as the tile's own samples (`RentExtendedWorldXScratch`/`Z`), so this tile's halo and the neighbour's interior are the
**same numbers by construction** - which is what makes the join disappear rather than merely shrink. Only the inner
`res x res` region is written back; the halo is scaffolding.

**Cost, measured:** `avgOverlayLoopMs` 55 -> **68** on the six tiles the river reaches, with the other 138 unchanged.
The halo is +30 per cent of the samples on those tiles and nothing anywhere else.

```
bankSmoothTiles=6 bankSmoothSamples=53204 bankSmoothMaxMove=13.187m
```

**A SECOND UNIT BUG, CAUGHT BY THE FIRST FIX.** `bankSmoothMaxMove` now reads in metres, and 13.187 m is what the pass
is actually moving. The earlier `0.005` was the normalised buffer value under a `Meters` name, i.e. 8 m - so the pass
was never inert, and "increase the intensity" was the right call from the owner on a number that was lying.

**Verified:** a render from the river mouth (the area of the owner's photograph) shows the bank running smoothly into
the coast with no tile edge visible. **The stronger check - a numeric discontinuity measured across a shared tile
boundary inside the corridor - has NOT been run**, so this is visually confirmed and not yet measured.

### 7.73 ONE TIGHT MEANDER explains the floating water AND the 23.50 m outlier AND the 4.31 m step

**The owner, with two renders and orange spline handles drawn on:** *"we are down to two issues so in the centre the
spline gets too wavy and fold on itself making the water float."*

**Measured, one call, no build (`CURV`):**

```
minTurnRadius = 17.7 m at control 29  pos=(2676, 6289)
halfWidthThere = 19.5 m
controlsTighterThan1.5xHalfWidth = 6
ribbon folds when radius < 19.5
```

**The centreline turns tighter than the ribbon is wide.** The rendered edge is an OFFSET of the centreline by
`TargetWetHalfWidthMeters`; when the turn radius falls below that offset the inner offset curve reverses direction and
passes through itself. Overlapping geometry, self-intersecting triangles, and water that reads as floating because part
of the ribbon is no longer above the channel that was carved for it.

**AND (2676, 6289) IS WHERE THREE SEPARATE UNEXPLAINED NUMBERS LIVE.** This is the unification, and it is why none of
them ever responded to a fix aimed at something else:

| Long-standing number | Location |
|---|---|
| `proud` worst **23.50 m** - survived EIGHT materially different builds (§7.68, §7.70, §7.71, §7.72) | (2679, 6283) |
| `RIBBON`: curve ABOVE its own chord by **2.01 m** | (2681, 6282) |
| `river-bank`: `step INSIDE the carve` max **4.31 m** - survived SIX builds | inside that fold |

They are all inside ~10 m of the fold at control 29. Every previous attempt treated `proud 23.50` as a bank problem and
`step INSIDE 4.31` as a bank problem; both are the same GEOMETRY problem, and the bank rules were being asked to fix a
place where the ribbon has passed through itself. The `EDGE` stations there are not measuring the channel's edge at
all - they are sampling a strip of ribbon that belongs to a different part of the river.

**So the fix is upstream of everything §7.68 through §7.72 did: limit the centreline's curvature.** A relaxation over
the spine's control points, in the same shape as `SmoothRiverBanks` - walk the interior controls, take the circumradius
of each `(i-1, i, i+1)` triple, and where it falls under a minimum, move the control toward the midpoint of its
neighbours. Its natural home is a new `InlandWaterFootprintPlan.Curvature.cs` partial, called from
`CarveWaterFeaturesStage` BEFORE `CutRiverChannels` and before `RefitRiverLevelsToTerrain`, so the levels re-fit to the
corrected course rather than the old one.

**The minimum should be a multiple of the width, not an absolute** - `max(MinTurnRadiusMetres, halfWidth * k)` with
`k` about 2 - because it is the RATIO that decides whether the offset folds, and the width varies along the reach.

**NOT IMPLEMENTED, AND THE API IS NOW CONFIRMED SO THE NEXT STEP IS UNCONDITIONAL.** `Point` is a
`public sealed class` in `InlandWaterFootprintPlan.Core.cs` with **public fields** - `public Vector2 CenterXZ;` (line 22)
and `public float TargetWetHalfWidthMeters;` (line 52) - so a relaxation may simply write them. No setter plumbing, no
`InsertPoint`-style construction. The pass is a small partial and one call site; it was not written only because the
build-and-measure cycle to verify it would have been started without the room to finish.

**Six controls violate at 1.5x half-width, so this is a handful of control points, not a re-route** - the authored
course is otherwise fine. Expect the fix to move `proud worst` off its eight-build stand at 23.50 m, and to take
`step INSIDE the carve` max with it; if those two do NOT move, the fold is not where it was measured to be and the
measurement should be repeated rather than the relaxation retuned.

### 7.74 The lake join: the spine STOPS ON the ring, and the lip paves a flat apron at water level

**The owner:** *"the other is the spline that connect the lake near its entry it needs to be longer leading into the
lake, currently the lake is not merging with the river and edges of the lake in this area need to be higher to clip the
outside of the lake."*

**Measured (`LAKEEND`), and note the spine runs LAKE -> OCEAN, so control 0 is the lake end:**

```
ctrl=0  pos=(3374,6018)  surfY=111.90  distToRing=0.2  insideLake=True   nearestRingPt=(3374,6018)
ctrl=1  pos=(3342,6053)  surfY=104.57  distToRing=47.0  insideLake=False
ctrl=2  pos=(3322,6062)  surfY=101.44  distToRing=67.7  insideLake=False
lakeSurfaceY=111.90   riverCtrl0SurfaceY=111.90
```

**ISSUE ONE: THERE IS NO REACH INSIDE THE LAKE.** Control 0's nearest ring point **is its own position** - the spline
begins exactly ON a lake outline vertex and every subsequent control is outside. So the river can only ever *touch* the
lake at a point; there is no channel and no ribbon inside the water for it to merge with, and
`RiverLakeEndSuppressMeters = 10` additionally refuses to write the first 10 m of arc. The fix is to extend the spine
INWARD past the ring - the owner's *"needs to be longer leading into the lake"* - not to weaken the suppression, which
would only carve a notch in the shore at the same one-point contact.

**The level step is a second, separate symptom of the same short spine.** Control 0 sits at the lake's level (111.90
both) and control 1 is already **7.33 m lower** 47 m away. So the river leaves the lake as a near-waterfall, and there
is no length of channel at lake level for the two surfaces to meet along.

**ISSUE TWO: THE GROUND OUTSIDE THE RING IS FLAT AT WATER LEVEL, SO NOTHING CONTAINS THE LAKE.**

```
ground +10m east of ctrl0 = 111.95
ground +25m east of ctrl0 = 112.04
ground +40m east of ctrl0 = 111.87
ground +55m east of ctrl0 = 111.95
```

Every one of those is `lakeSurfaceY + ~0.1` - and `0.1` is `RiverLipAboveSurfaceMeters`. **That apron is the RIVER'S
OWN LIP**, written as a flat shelf at `rim` across the ~50 m band east of control 0 (`half` 19.5 + `RiverLipWidthMeters`
30). It is not the lake's shore and not the landform; it is the river's edge treatment paving a level shelf right where
the lake needs a bank to sit in. That is exactly *"edges of the lake in this area need to be higher to clip the outside
of the lake"*.

**So both requests are one location with two layers, and the order matters.** Extending the spine into the lake (one)
changes what the lip writes there, because the lip follows the spine; raising the lake's rim first (two) would be
raising ground the river's lip then re-paves at `rim`. **Extend the spine first, then raise the rim, then re-measure.**

**Neither is implemented.** Both need the build-and-measure cycle, and the spine extension in particular has a design
question that should not be guessed: whether to append controls to the authored course asset or to let
`AnchorRiversToLakes` (§7.32) push the existing end inward. Those differ in whether the change survives an authoring
round-trip, which is the owner's call and not something to decide silently.

### 7.75 The lake entry: the spine extension WORKS geometrically and does NOT produce the merge

**Route chosen: derive it, do not edit the authored course asset.** `AnchorRiverSourceToLake` only ever writes
`SurfaceWorldY` - it cannot move a control - so neither existing mechanism could extend a course. Deriving the
extension means the asset keeps describing the route's INTENT while the pipeline supplies how far into the receiving
water the course must reach; editing the asset would fix one lake on one route and be discarded on the next
re-author. It is also safe at build time where the level anchor is not: this is GEOMETRY, and the repair loop rebuilds
the footprint from the same routed course each pass, so the extension is recomputed identically and never fought over.

**Implemented:** `InlandWaterFootprintPlan.LakeEntry.cs` - `ExtendSourceIntoLake`, called from `BuildRiverFeature`
after `OrderUpstreamToMouth` and before the roles and the level solve. New controls carry the lake's level, the
source's widths, and `CarveSkipped`.

**Measured, build green - the extension is real:**

```
ctrl=0  pos=(3380,6012)  surfY=111.90  distToRing=8.6   insideLake=True  carveSkipped=True
ctrl=1  pos=(3416,5975)  surfY=111.90  distToRing=60.6  insideLake=True  carveSkipped=True
ctrl=2  pos=(3311,6052)  surfY=88.95   distToRing=60.5  insideLake=False carveSkipped=False
RIBBON samples 734 -> 755   (more geometry exists)
```

**IT STILL DOES NOT MERGE, AND THE REASON IS A SECOND GATE.** `IsRibbonSampleSkipped` (Ribbon.cs:313) rejects a sample
on `CarveSkipped` **and again on `!IsCarveOwned(originXZ)`** - and a lake is by rule not carve-owned. So the ribbon is
only drawn where the carve owns the ground, which is why the render still shows a dark strip at the entry. The
extension is necessary but not sufficient. **`CarveSkipped` is doing two jobs - "do not dig" and "do not render" - and
the lake entry needs the first without the second.**

**AND IT IS A NET REGRESSION AS IT STANDS** (`river-carve`, same build):

| | before | after |
|---|---|---|
| CENTRELINE `buried` | 0 | **1** (worst -0.46 m at (3361,6015) - the lake entry) |
| RIBBON `buried` | 0 of 734 | **3 of 755** |
| `proud` | 59 | **73** |
| `walled` worst | 4.44 | **12.21** |
| `proud` worst | 23.50 at (2679,6283) | **7.67 at (2503,6412)** |

The `worst proud` improvement is NOT evidence the §7.73 fold was fixed - the curvature was not touched. Blending the
lake level over a longer reach moved every level near the entry, which moved which station is worst. **Do not read it
as progress on the fold.**

**So: either finish it or revert it, and do not leave it here.** Finishing means (a) splitting the two jobs of
`CarveSkipped` so a lake-entry continuation renders but does not dig, and (b) fixing the buried bed at the entry, which
is the level anchor now blending from a source 60 m further into the lake and shallowing the first reach. Reverting
means deleting the `ExtendSourceIntoLake` call - the file can stay.

### 7.76 I REPEATED THE §7.32 MISTAKE IN THE SAME FILE, AND IT DESTROYED THE RIVER

**What I did:** implemented the curvature limit from §7.73 as `InlandWaterFootprintPlan.Curvature.cs`
(`RelaxTightBends`, a Laplacian step on controls whose circumradius is under `2.5 x halfWidth`), and called it from
`BuildRiverFeature` right after `OrderUpstreamToMouth`.

**What it did:**

| | before | after |
|---|---|---|
| `controls` | 105 | **3** |
| CENTRELINE min / mean / max | 5.23 / 6.24 / 15.77 | **5.25 / 5.41 / 5.52** |
| `proud` | 59 | **175 of 400** |
| RIBBON `deeper than designed` | 276 of 734 | **0 of 676** |

The course collapsed to three points and the channel flattened into a uniform 5.4 m ditch. **Reverted; baseline
verified restored** (105 controls, 5.23/6.24/15.77, `buried 0`, 734 ribbon samples, `worst proud` back at 23.50 m).

**WHY, AND IT IS WRITTEN IN THE SAME FILE TWENTY LINES BELOW WHERE I PUT THE CALL.** `BuildRiverFeature` runs INSIDE
the repair loop, which rebuilds the footprint **up to six times**. So the relaxation was applied six times to its own
output - and a Laplacian step SHRINKS a curve as well as smoothing it, so compounding it does not converge to a
slightly straighter course, it collapses the course toward its chord.

That is exactly the trap recorded for `AnchorRiversToLakes`: *"was first called from `BuildRiverFeature`, which is
inside the footprint build the repair loop re-runs - so the loop's own passes wrote over it every iteration."* I read
that comment, quoted it in my own note in §7.75, and then placed a new pass in the same wrong place.

**THE LESSON IS NOT "READ THE COMMENT".** It is that a **stateful transform** - anything whose output is not a
function of its input alone - is unsafe anywhere the pipeline can re-run, and this pipeline re-runs the footprint build
by design. A relaxation is stateful in that sense. The fix must be applied **once, from the stage, after the repair
loop has stopped**, exactly as the lake anchor is.

**What is NOT in doubt:** the fold at control 29 (§7.73) is still real, still measured, and still unaddressed.
`Curvature.cs` is kept - the detection and the ratio-based floor are right, the PLACEMENT was wrong. Re-applying it
from the stage is the next attempt, and it should be measured against this baseline, not trusted.

### 7.77 The curvature limit failed from BOTH placements identically - so §7.76's diagnosis was wrong

**Second attempt, and it was built to avoid the first one's mistake.** `InlandWaterCurvatureLimit` now relaxes
`HydrologyPlan.Rivers[].PointsXZ` - the ROUTE - once, from `CarveWaterFeaturesStage` before `CarveWithRepairLoop`.
That placement was chosen because the route array is what `BuildRiverFeature` **rebuilds from** on every repair pass,
so a change there is seen identically by every pass and cannot compound. It also carries a **shrink guard** that
restores the route and refuses its own work if the polyline loses more than 3%.

**The transform works, and it is measured:**

```
[CarveWaterFeatures] Curvature limit moved 78 route control(s);
                     tightest bend 8.7m -> 32.0m (floor 50m), refused=0.
ROUTE 0 points=209 length=2995 minRadius=32.0 at=177 violationsUnder50m=7
```

The tightest bend on the route was **8.7 m** - a near-cusp, on a course whose ribbon is 19.5 m half-width. Six passes
took it to 32.0 m, the route kept its length, and the guard did not fire.

**AND THE FOOTPRINT COLLAPSED ANYWAY, IDENTICALLY:**

| | baseline | route-level attempt | build-level attempt (§7.76) |
|---|---|---|---|
| `controls` | 105 | **3** | **3** |
| CENTRELINE min/mean/max | 5.23/6.24/15.77 | **5.25/5.41/5.52** | **5.25/5.41/5.52** |
| `proud` | 59 | **175 of 400** | **175 of 400** |

**BYTE-IDENTICAL OUTCOMES FROM TWO DIFFERENT PLACEMENTS MEANS THE COMPOUNDING WAS NOT THE CAUSE.** §7.76 blamed the
repair loop re-running the build six times; that explanation is now falsified, because a route-level change is applied
exactly once and produces the same collapse. The `controls 105 -> 3` regression was already in the tree at 06:00 and
again at 06:10 with the relaxation nowhere near the same code path.

**What is actually ruled out:** the route does not collapse (2995 m retained, guard silent); the relaxation is not
over-applied; and the failure is not a compounding artefact.

**The leading hypothesis, and it is testable in one build.** The relaxation mutates `plan.Rivers[].PointsXZ` from the
CARVE stage - **after `HydrologySolver` has already built everything derived from that route** (the water-class raster,
the topology links, the lake outlet, the authored-source conversion). The footprint build then reads a NEW route
alongside STALE derived data, and a route/derived mismatch is a plausible way to discard almost every control. If that
is it, the fix is to relax the route **inside the solver, before the derived structures are built**, not later.

**The third attempt must be preceded by instrumentation, not another placement.** Specifically: log the footprint's
control count on entry and exit of `BuildRiverFeature`, and per pass of the repair loop, for both the baseline and the
relaxed route. Which pass drops 105 to 3 names the responsible step directly. **Three placements have now each cost a
build and taught nothing about the mechanism; the cheap measurement has not been taken.**

**Reverted, baseline verified: `controls=105`, CENTRELINE 5.23/6.24/15.77, `buried 0`, 734 ribbon samples,
`proud 60` worst 23.50 m at (2679,6283).** `InlandWaterCurvatureLimit.cs` is kept unwired. The fold (§7.73) is still
real, still measured, still the cause of the floating water, and still unfixed.

### 7.78 THE MECHANISM: the route is simplified to EIGHT controls, and the repair loop BUILDS the course

**Instrumented, and it took one build to end three failed attempts.** Counts either side of the repair loop:

```
[CurvatureDiag] routePoints=209
[CurvatureDiag] BEFORE loop: features=2 rivers=1 riverControls=8
[CurvatureDiag] AFTER loop:  features=2 rivers=1 riverControls=105 passes=4
```

**THE FOOTPRINT DOES NOT START WITH 105 CONTROLS. IT STARTS WITH EIGHT, AND THE REPAIR LOOP DENSIFIES IT TO 105 BY
INSERTING.** That single fact invalidates the model all three earlier attempts were built on - each assumed the course
existed before the loop and only needed straightening.

**The chain, now measured rather than inferred:**

| Step | Count |
|---|---|
| `HydrologySolver` routed course (`Rivers[].PointsXZ`) | 209 |
| `InlandWaterFootprintPlan.Adaptive.SimplifyFeature`, `LateralToleranceMeters = 8` | **8** |
| Repair loop inserts where the rendered ribbon drifts | **105** |

**SO THE FOLD AT CONTROL 29 (radius 17.7 m against a 19.5 m half-width) DOES NOT EXIST IN THE INPUT - IT IS CREATED BY
THE INSERTS.** A tight bend is something the repair loop builds, in the act of fixing ribbon drift.

**Which explains both failures exactly, and neither for the reason previously recorded:**

- **Relaxing the route or the features (before simplification)** removed the very lateral deviation
  `SimplifyFeature` keys on. It kept 3 controls instead of 8, the repair loop then had no drift to key on either, and
  the loop inserted NOTHING - `BEFORE=3, AFTER=3`. The result is a near-straight ditch that still passes validation,
  so it fails silently: there is no error path, only a different river. **The 3% shrink guard could never have caught
  it, because the route never lost its length - the loss was in the control COUNT, two steps downstream.** §7.76 and
  §7.77 are both superseded on causation; the compounding theory was already falsified, and this is why.
- **Relaxing after simplification (the current placement)** is a **measured no-op**: on 8 controls spread over 2995 m
  every circumradius is enormous, nothing is under the 50 m floor, and the pass reports `moved 0`. It neither fixes nor
  breaks anything.

**WHERE THE FIX ACTUALLY BELONGS.** Either inside the repair loop's insert logic - refuse an insert that would create a
bend tighter than the ribbon can carry, which is the only place the bend is created - or after the loop, which then
requires a re-carve of the final geometry. The first is targeted and cheap; the second is structural. **Do not try a
fourth placement of a pre-loop relaxation.**

**State left in the tree:** `RelaxFootprintControls` is wired before the loop and is a measured no-op; it is kept as a
guard for a simplified set that already contains a tight bend, which is legal input even if it is not today's. The two
`[CurvatureDiag]` logs stay until the fold is fixed.

**Baseline verified after all of it:** `controls=105`, CENTRELINE 5.23/6.24/15.77, `buried 0`, 734 ribbon samples,
`proud 60` worst 23.50 m at (2679,6283), `walled` 168.

### 7.79 FIXED: relax before every carve, in the loop - and the eight-build outlier is gone

**The placement that works, after three that did not: at the TOP OF EACH REPAIR PASS, immediately before
`HydrologyCarver.Carve`.**

That is the only moment that satisfies all three constraints at once:

| Constraint | Why this moment satisfies it |
|---|---|
| the fold must be corrected AFTER it is created | the loop's own inserts create it (§7.78), and a pass boundary is after the previous pass's repair |
| the correction must be CARVED | the very next statement excavates along the corrected centreline |
| it must not touch what the repair logic keys on | `SimplifyFeature` and the drift detector run in the repair step, AFTER the carve, so they see the un-relaxed course and keep their deviation signal |

**Second, targeted change: `RelaxAroundInsert`.** `InsertPoint` is the single funnel for every repair insert and
`HasRoomForInsert` guarded the GAP but never the SHAPE, so this repairs the turn radius at the insert and its two
neighbours - at most three controls, only while they violate. Measured `insertRepairs=18`.

**Measured, one green build:**

| | baseline | now |
|---|---|---|
| `proud` | 60 | **43** |
| **`worst proud`** | **23.50 m at (2679,6283)** | **2.79 m at (3268,6092)** |
| `walled` worst | 4.44 | **1.58** |
| `meeting the water` | 172 | **182** |
| CENTRELINE min/mean/max | 5.23/6.24/15.77 | 5.23/6.06/10.50 |
| `buried` | 0 | **0** |
| RIBBON buried | 0 of 734 | **0 of 715** |

**THE 23.50 m `proud` OUTLIER - WHICH SURVIVED EIGHT MATERIALLY DIFFERENT BUILDS AND WAS THE SUBJECT OF §7.68 THROUGH
§7.72 - IS GONE**, and it did not merely shrink: it moved to a different place entirely, at (3268,6092), an 8.4x
reduction in the worst case. That is the fold's signature leaving, exactly as §7.73 predicted when it located the tight
bend at (2676,6289).

Curvature, measured on the footprint: **`minTurnRadius` was 17.7 m at control 29 (the fold) and is now 32.6 m at
control 69 - a different place entirely**, so the fold is no longer the tightest bend on the course, and
`violationsUnderFloor` fell 12 -> 6.

**Rendered at the fold coordinates: a smooth continuous channel, no loop, no overlapping ribbon.** The owner's
screenshot and this one are the same ground.

**Two honest caveats.** `minTurnRadius` 32.6 m is still under the 48.75 m floor and six controls still violate, so the
course retains bends tighter than the rule wants - they are simply no longer the ones that fold, because a fold needs
the radius under the HALF-WIDTH (19.5 m), not under the margin. And CENTRELINE `max` fell 15.77 -> 10.50, i.e.
over-deep stations were reduced; that is a side effect of moving the centreline and has not been assessed for whether
the remaining depth spread is the one the design wants.

### 7.80 The lake entry, measured: there is a SUBMERGED SILL across the river's mouth

**The owner, after §7.79 closed the fold:** *"lets work on the entry to the lake and river now, thats our last fix
needed - we need the water to merge with the lake well and the lakespline to be covered except at the width of the
river spline."*

**Measured (`ENTRY`), perpendicular to the river at control 0 - which sits ON the lake ring:**

```
lakeSurfaceY = 111.90   riverCtrl0SurfaceY = 111.90   halfWidth = 19.5
off=-20  ground=111.38  vsLake=-0.52
off=-10  ground=112.00  vsLake=+0.10
off=  0  ground=112.27  vsLake=+0.37
off=+10  ground=111.95  vsLake=+0.05
off=+20  ground=110.89  vsLake=-1.01
off=+30  ground=109.70  vsLake=-2.20
off=+50  ground=106.80  vsLake=-5.10
off=-50  ground=100.43  vsLake=-11.47
```

**THE GROUND UNDER THE RIVER'S MOUTH IS AT LAKE LEVEL - NOT BELOW IT.** Across roughly +/-20 m, which is exactly the
river's `halfWidth`, the terrain sits within half a metre of the lake surface and even rises to **+0.37 m above it** at
the centreline. So the river arrives at the lake over a **submerged sill** rather than through an opening: the two
bodies are technically connected, but a bar at the waterline separates them and the transition reads as a ledge rather
than a confluence. That is the "not merging" in the owner's render, and it is the same apron §7.74 identified as the
river's own lip (`rim = level + 0.1`) - here it is a metre wide instead of a shelf, because the taper has already
shallowed the channel to nothing by this point.

**The two requirements are one change each, and they are independent:**

1. **Dig the sill out.** The last stretch is suppressed (`RiverLakeEndSuppressMeters = 10`) and tapered
   (`RiverLakeEndTaperMeters = 120`) so the channel arrives at ~zero depth. For the waters to merge the bed must be
   BELOW the lake surface at the ring - the taper should stop short of it, or the suppression should end before the
   ring rather than at it.
2. **Raise the shore either side.** "Covered except at the width of the river spline" is exactly a rim: ground at or
   above the lake surface everywhere on the ring the channel does not occupy, and open only across `halfWidth`. The
   measurement shows no such rim - the ground falls away to -5 m and -11 m within 50 m of the centreline.

**Section 7.75 is relevant and NOT the same fix.** `LakeEntry.cs` extends the SPINE into the lake, which was routed and
reverted because the ribbon is gated on `IsCarveOwned` and a lake is not carve-owned. That gate still stands between
this and a rendered merge, so requirement 1 above must be paired with it - or the merge will be underwater-only and
invisible.

**Not implemented.** Both changes are small, but each needs a build, and this section's own history (§7.76, §7.77) is
that an unmeasured change to this junction costs a build and can cost the river. The measurement above is the starting
point the next attempt should use, and the two requirements should be tried ONE AT A TIME in the order given: a rim
built before the sill is dug would be a wall across the river's own mouth.

**§7.81 SUPERSEDES THIS SECTION'S CONCLUSION, AND THE MEASUREMENT ABOVE IS WRONG.** The `ENTRY` numbers were taken ad
hoc, and the "ground" column was read at a point that is not the repaired control 0 - so `112.27 at off=0` describes
the ring guard's berm beside the mouth, not the ground under it. Re-measured with a REGISTERED probe (`lake-entry`) the
channel at control 0 is **5.51 m BELOW the lake surface**, not above it. **There is no sill, and the taper/suppression
constants are not the cause.** Do not spend a build on requirement 1 as written here.

### 7.81 The lake entry, measured properly: there is NO sill, and the SHORE was being blurred away

**The instrument came first, because two rounds of reasoning about this junction had already been wrong.** `lake-entry`
is a registered probe (`WorldProbeCatalog.LakeEntry.cs`) that takes cross-sections **perpendicular** to the river at its
lake end and reports four heights per sample, so the author of a wrong ground height is a number rather than an
argument:

| column | what it is |
|---|---|
| `NAT` | the PRE-CARVE landform - did ground at this height ever exist here? |
| `FIELD` | the coarse 15 m planning raster the carve wrote |
| `RESOLV` | what the overlay WOULD write, re-evaluated live |
| `BAKED` | the terrain heightmap as it stands (1.95 m) |

The probe took three builds to trust: it printed the ring distance **unsigned** when the whole question is which side
of the outline a sample is on, and its ring walk charged `step` per sample instead of the sub-edge length, reporting
`covered = 3837 m` of a `3472 m` perimeter. **110.5 per cent is impossible, and that is what caught it** - the report
now prints a `self-check` line so the three buckets must sum to the perimeter.

**At control 0 (3374, 6018), on the land side, versus the 111.90 lake surface:**

```
 off     NAT   FIELD   RESOLV   BAKED   RIM   ring
 -40   91.33  105.07   105.62  104.35  -7.55    23
 -35   91.33  105.07   111.83  107.10  -4.80    20   <- overlay says 111.83, terrain holds 107.10
 -30   92.89  111.06   111.92  109.61  -2.29    17
 -25   90.54  111.18   111.97  111.31  -0.59    14
 -20   90.54  111.18   112.00  111.90  +0.00    11
 -15   90.54  111.18   109.52  109.50  -2.40     8
   0   95.56  112.76   106.40  106.39  -5.51     0
```

**TWO THINGS FALL OUT, AND NEITHER IS THE TAPER.**

**First, the channel at the mouth is already deep.** `BAKED` at off 0 is **106.39**, which is 5.51 m of water - and it
matches `ResolveChannelHeight`'s untapered bed to the centimetre. `river-trace` agrees from the other direction: its
worst field-vs-baked disagreement on the entire river is **6.37 m at the lake mouth**, because the coarse carve skips
the cell (control 0 is `SKIP`ped as inside a lake outline) and the overlay does not. So requirement 1 of §7.80 is
already met and always was: the two bodies are connected by a deep channel.

**Second, `NAT` is 90-99 m across the whole profile.** The pre-carve landform at the outlet is **13-22 m BELOW the lake
surface** - there is no natural shore there at all. Every metre of the 111-112 m the ground holds is artificial, put
there by `GuardLakeRing` (which raises the cells the outline crosses and their neighbours to `surface + freeboard` =
112.90) and by the overlay's lip. **That berm is the only thing covering the lake's edge at the outlet.**

**AND THE BANK-SMOOTHING PASS WAS FLATTENING IT.** The shortfall between `RESOLV` and `BAKED` peaks at **4.73 m at
off -35** and is gone by off -15, which is that pass's own weight ramp and nothing else. `InlandWaterBankSmoothing` is
the only writer after the overlay in `LandformHeightmapBaker.BakeTerrain`, and its own `LastMaxMoveMeters` already
reported 13.187 m at the extreme. Worse, at off -45 the blur **raised** the ground 5.76 m - it was filling as well as
cutting, because a blur cannot tell a shore from a bank, and a berm standing 20 m proud of the ground beside it is, to
the kernel, just a step to be removed.

**This was self-inflicted.** `BankSmoothWeight` had deliberately DELETED its lake exclusion, and the comment recording
why is worth keeping: the exclusion was costing the two stations that most needed brushing, and `river-bank` read its
worst surviving step - 1.96 m - at this same control 0.

**THE FIX IS NOT A REVERT, BECAUSE THE BRUSH STILL HAS A JOB HERE.** The mask is now the corridor weight TIMES a
lake-shore guard: no authority at all within 45 m of an outline, back to full strength 30 m beyond that
(`InlandWaterHeightmapOverlay.LakeShore.cs`). 45 m is `GuardLakeRing`'s 3x3 cells - one coarse cell either side of the
outline - with a cell of margin for the bilinear kernel a heightmap sample reads through. The brush still reaches the
river bank all the way to the corridor edge; it is stopped only on ground the river does not own. The guard rejects by
bounds before it walks a ring, because the mask is evaluated ~49 million times per build and the shore band is about
0.15 per cent of the map.

**Measured, both ways, with the guard as the only variable:**

| | guard off | guard 45 m |
|---|---|---|
| outline covered | 3353 m (96.6%) | **3395 m (97.8%)** |
| open WITHIN the river's 19.5 m half-width | 30 m | 30 m |
| **open BEYOND the river's width** | **89 m (2.6%)** | **47 m (1.3%)** |
| longest open run beyond the width | 56 m | 33 m |
| worst deficit beyond the width | 2.73 m at (3335, 6002) | 7.74 m at (3420, 6036) |
| perimeter | 3472 m | 3472 m |

**And the river acceptance is untouched: `proud` 43, worst `proud` 2.79 m at (3268, 6092), `meeting the water` 182,
`walled` 175 worst 1.58, CENTRELINE 5.23/6.06/10.50, `buried` 0, RIBBON `buried` 0 of 715 - every number identical to
§7.79.** The guard only ever reduces the brush's authority on lake ground, and the acceptance test does not measure
lake ground, so this is a pure win on the shore at no cost to the river.

**RESTORING THE CONSTANT WAS VERIFIED, NOT ASSUMED.** Setting both guard constants to `0f` reproduces the pre-fix
cross-section byte for byte - `off -35 = 107.10`, `-30 = 109.61`, `-25 = 111.31` - and setting them back reproduces
3395/47/33/7.74 exactly.

**WHAT IS LEFT, AND IT IS NOT CLOSED.** 47 m of the lake's outline beyond the river's width is still below the surface,
in one 33 m run from (3420, 6036), and its worst deficit is **7.74 m - deeper than the 2.73 m it replaced**. Removing
the blur did not create that hole; it STOPPED HIDING it, because the blur had been filling it.

**AND THE HOLE'S CAUSE IS NOW NAMED, WHICH IS THE USEFUL PART.** The probe puts it at **49 m from the spine and 0 m
from the outline** - it is ON the ring, and 49 m is just inside the overlay's own reach of `half + RiverLipWidthMeters`
= 49.5 m. That combination is a gap between two rules that each look correct alone:

- the COARSE carve writes nothing there, because `CommitCorridor` skips every cell inside a lake or within
  `IsWithinLakeGuard` - 16 m of the ring - and this cell is on the ring;
- the OVERLAY refuses to build its lip there, because `lipAllowed` is a corridor test keyed on
  `WasCarvedAsChannel` / `AnyNeighbourCarvedAsChannel`, and the carve carved nothing, so there is no nearby carved
  cell to key on.

So the shore on the ring has no author. That is the same shape as §7.75's finding - `CarveSkipped` doing two jobs,
"do not dig" and "do not render", which must be split - and it is a CARVE fix, not a mask fix. **The owner's
requirement is 97.8 per cent met, not met**, and the remaining 1.3 per cent is one 33 m stretch with a known address.

**The honest summary of the round:** §7.80's two "requirements" were misdiagnosed. Requirement 1 was already satisfied.
Requirement 2 was real, its cause was this project's own smoothing pass rather than any lake or river geometry, and the
fix for it halved the defect. The probe that established all of this did not exist before this round.

### 7.82 Raising the shore before the blur: the owner's hypothesis, measured, and it does not work - because the LAND is below the LAKE

**The owner, on reading §7.81:** *"it needs the blur still - we just need to add more height before we blur id say,
and dig the spline further into the lake."*

**Both halves of the first sentence are right, and they turn out to be in tension.** The blur stays - it is what makes
the bank read as ground rather than as a cut. But `lake-entry`'s own cross-section says the two requirements cannot
both be met by a height floor, and this section is that measurement.

**FIRST, A CORRECTION TO §7.81's OWN INSTRUMENT.** Its ring walk compared every sample against the LAKE's surface.
Near the outlet the river's surface falls 10 m in its first 63 m, so ground correctly standing 3 m above the RIVER
scored as 7 m under the LAKE - which is where §7.81's `worst deficit 7.74 m at 49 m from the spine` came from. The
reference is now the LOCAL water: the river's level where the sample is inside the river's 70 m corridor, the lake's
otherwise. Re-measured on the same build, the post-guard numbers are:

| build | covered | open beyond the river's width | longest run |
|---|---|---|---|
| §7.81, old metric | 3395 m (97.8%) | 47 m | 33 m |
| §7.81, corrected metric | 3381 m (97.4%) | **47 m** | **33 m** |

The correction did not move the answer, so §7.81's conclusion stands - but two of the three numbers that described it
did change, and a metric that measures the wrong water is the same class of error as §7.80's ad-hoc `ENTRY` read.

**THEN THE FLOOR, THREE WAYS. All three raise the land side of a lake outline to `local water + freeboard + 3 m`,
fading to nothing by 45 m; they differ only in when they stand down.**

| | covered | open beyond the width | `meeting the water` | `walled` worst | land at off -60 |
|---|---|---|---|---|---|
| brush guard only (§7.81) | 3381 m | 47 m | **182** | **1.58 m** | 94.61 |
| floor, ungated | 3412 m | **16 m** | 180 | 3.15 m | **113.81** |
| floor bounded to existing shore | 3412 m | 16 m | 180 | 3.15 m | 94.90 |
| floor, and standing down where the carve wrote a LIP | 3381 m | 47 m | **182** | **1.58 m** | 94.90 |
| **floor removed (shipped)** | **3381 m** | **47 m** | **182** | **1.58 m** | **94.61** |

**THE UNGATED FLOOR "FIXES" THE SHORE BY BUILDING A 19 m DAM.** It took coverage from 47 m open to 16 m - and it did
it by raising ground at off -60 from **94.61 to 113.81**, on a landform that is genuinely 18 m below the water, leaving
a 19 m step down at the floor's own 45 m edge. It cost the river as well: `walled` worst 1.58 -> 3.15 m and
`meeting the water` 182 -> 180. **A floor cannot tell ground that is almost a shore from ground that is a valley
floor, because it only ever compares against a target.** Bounding it to ground already within 1 m of the waterline
removes the dam (off -60 back to 94.90) at no cost in coverage - so the dam was pure loss.

**BUT THE BOUNDED FLOOR STILL COSTS THE RIVER, AND THAT IS THE FINDING.** It re-raises the carve's own lip - the
`level + RiverLipAboveSurfaceMeters` the whole edge treatment exists to pin, and that the brush mask already protects
for exactly this reason. `walled` worst 1.58 -> 3.15 m, `meeting the water` 182 -> 180. Standing the floor down
wherever the overlay wrote a lip recovers the river EXACTLY (182 / 43 / 2.79 / 175 / 1.58) - and gives back the entire
shore gain, because on this lake's ring the ground the lift would raise IS the ground the carve's lip claims. The
cross-section is byte-identical to the guard-only build: off -35 = 111.59, -30 = 111.89, -25 = 111.94, -20 = 111.90.

**SO THE FLOOR IS INERT WHERE IT WAS MEANT TO WORK AND NEGATIVE EVERYWHERE ELSE, AND IT IS REMOVED.** The shipped
state is §7.81's brush guard alone. Verified: the revert reproduces `meeting the water` 182, `proud` 43 worst 2.79 m,
`walled` 175 worst 1.58 m, CENTRELINE 5.23/6.06/10.50, RIBBON `buried` 0 of 715.

**WHAT THIS ACTUALLY ESTABLISHES, AND IT IS NOT ABOUT THE BLUR.** The 16 m result was reachable only by filling
ground that is 18 m below the water. That is not a masking problem or a blur problem; it is arithmetic about the
LAKE'S LEVEL. `lake-entry`'s `NAT` column puts the pre-carve landform at **90-99 m around the whole outlet profile
while the lake surface is 111.90** - the lake's water plane stands 13-22 m above the land beside it, and is held in
only by `GuardLakeRing`'s artificial berm. **A lake in that position cannot have a covered shore without an
embankment, at any blur setting.** The open question is therefore not "how do we raise the shore" but **"is 111.90 the
right level for this lake"** - it is currently set equal to the river's control-0 surface, not derived from the
basin's own spill point, and that has not been measured.

**"Dig the spline further into the lake" IS NOT IMPLEMENTED.** `InlandWaterFootprintPlan.LakeEntry.cs` still holds
`ExtendSourceIntoLake` / `RiverLakePenetrationMeters = 60`, unwired since §7.75. It remains the more promising of the
owner's two suggestions, because it acts on the MERGE - making the river's water plane continuous with the lake's -
rather than on the shore, which the measurement above shows is a level problem.

### 7.83 The guard was wrong and is GONE: raise the bank, then blend it

**The owner, looking at the §7.82 build:** *"a section got unblurred back to the original hard carve. we dont
necessarily need to dig deeper but we need the mesh side to meet flat with each other, then I think we could increase
the height of the bank of the river near this part of the carve then blend it. this should equal a higher area around
the lake join."*

**§7.82's guard CAUSED that, and the blame is unambiguous.** Zeroing the brush inside 45 m of a lake outline protected
the shore and left the carve's own staircase standing bare exactly where the brush was needed most. The bake line
measures how much of the brush the guard removed in total - `bankSmoothSamples` 53,204 with no guard, **49,751** with
it, so only 6.5 per cent of the work was lost - which is precisely why it was not caught by any number here: the loss
was concentrated in the one place the owner was looking, and no aggregate was pointed at that place.

**THE OWNER'S REMEDY REPLACES IT, AND IT IS THE BETTER SHAPE.** The guard was a way of stopping the brush pulling a
low shore down. Raising the bank first achieves the same thing without disarming the brush: a blur conserves the LOCAL
MEAN, so give it more to conserve. That is *"increase the height of the bank of the river near this part of the carve
then blend it"*, and the blend is not optional - it is what turns the raise into *"a higher area around the lake
join"* rather than into a berm.

**Shipped:** the lake-shore brush guard is **deleted**; `BankSmoothWeight` is the plain corridor weight again. In its
place `ApplyLakeShoreBank` raises the ground on the land side of a lake outline to `local river level + freeboard +
3 m`, at full strength to 15 m from the outline and fading out by 45 m, run in `BakeTerrain` immediately after the
overlay and BEFORE the brush.

**Three properties it keeps from the failed attempts, each of which cost a build to learn:**

- **measured from the LOCAL water, not the lake.** The river's surface falls 10 m in its first 63 m, so a bank raised
  against the lake's 111.90 would stand 10 m proud of the water it borders. This is §7.82's correction and it applies
  to the bank exactly as it did to the metric.
- **raise only, and never inside the ring.** Inside the outline is the lake's own bed; filling it builds a shelf in
  the lake.
- **never the channel, and never ground already far below the water.** §7.82 measured the unbounded version taking
  ground at off -60 from 94.61 to 113.81 - a 19 m dam on a landform genuinely 18 m below the water. The bound at 1 m
  is what separates "reinforce a bank" from "manufacture one".

**Measured, and it improves BOTH axes at once:**

| | §7.81 guard | §7.83 raise + full blur |
|---|---|---|
| outline covered | 3381 m (97.4%) | **3395 m (97.8%)** |
| open beyond the river's width | 47 m | **33 m (0.9%)** |
| worst deficit beyond the width | 5.58 m | **1.85 m** |
| `bankSmoothSamples` (brush actually run) | 49,751 | **52,427** (full = 53,204) |
| `meeting the water` | 182 | 180 |
| `proud` worst | 2.79 m | 2.79 m |
| `walled` worst | 1.58 m | **3.08 m** |

**The worst deficit falling 5.58 -> 1.85 m is the headline**: the deepest gap in the lake's outline is now under 2 m,
where §7.80 started at a claimed 0.37 m *above* the surface and §7.81 measured 7.74 m below it.

**AND THE CROSS-SECTION IS A BANK NOW INSTEAD OF A PLATEAU OVER A CLIFF.** Land side at control 0, versus the
111.90 lake surface:

```
 off     guard only     raise + blur
 -60        96.16          95.59
 -50       105.55          99.83
 -45       105.55         102.57
 -40       104.35         105.75
 -35       111.59         109.22
 -30       111.89         112.47
 -25       111.94         114.73
 -20       111.90         114.98
```

The old profile was flat at the waterline for 20 m and then fell 15 m in two steps. The new one climbs monotonically
from 95.6 m at 60 m out to 115.0 m at the join - a 20 m rise over 40 m, about 26 degrees - which is the "higher area
around the lake join" the owner asked for.

**Two honest costs.** `meeting the water` 182 -> 180 (2 stations of 400, the ones whose edge ground is now above the
waterline rather than on it) and `walled` worst 1.58 -> 3.08 m - which is the 3 m raise appearing where the acceptance
test measures the bank at the ribbon's edge, and is the intended effect rather than a defect. Both are dialled by
`LakeBankLiftMeters` alone. The raise also costs about **700 ms on the bake** (`avgOverlayLoopMs` 67 -> 179, loopMs
2222 -> 2939), because it makes a second `ResolveCellSegments` call per sample; that is worth optimising if the lift
survives.

**Mesh-to-mesh is still open.** *"We need the mesh side to meet flat with each other"* has NOT been addressed. The
river's control-0 surface is 111.90, equal to the lake's, so the two surfaces are coplanar AT the join - but the
ribbon still ends there rather than continuing into the lake, which is what §7.75's `ExtendSourceIntoLake` was for and
what remains unwired. That is the next change, and it is the one that acts on the merge the owner can see.

### 7.84 "Connect at the same height as the lake edge": the heights ALREADY match, and the seam is not the raise

**The owner, looking at the §7.83 build:** *"so we need to make the river spline connect at the same height as the lake
edge so it appears as if they are the same water body."*

**THE HEIGHTS ALREADY MATCH, AND THAT WAS MEASURED BEFORE ANYTHING WAS CHANGED.** `lake-entry`'s first station is
control 0, on the ring: `surfY=111.90 vsLake=+0.00`, against the lake's `surfaceY=111.90`. `AnchorRiverSourceToLake`
is the reason - it holds a river's source at the surface of the lake it drains and blends back over
`RiverLakeAnchorBlendMeters = 200` - and `river-trace` confirms the join end to end. There is no step in the water
surface at the crossing, so "connect at the same height" is not the defect.

**THE RIBBON IS NOT CLIPPED EITHER.** `river-clip` reads the rendered mesh lane by lane:

```
'River_12803686360677205119' verts=8580
  LEFT edge  buried=2860/2860 (100.0%) worst=8.92m at 3349,6012
  CENTRE     buried=0/2860 (0.0%)       worst=0.00m
  RIGHT edge buried=2860/2860 (100.0%) worst=8.96m at 3375,6043
```

CENTRE burial is zero, so no open water is under the ground anywhere. The edge lanes are 100 per cent buried, which is
the concealment they exist for, not a fault.

**AND THE BANK AT THE OUTLET DOES NOT BLOCK THE WATER.** `walled worst` is 1.58 m - the highest ground at the ribbon's
edge anywhere on the reach - so whatever the dark band beside the mouth is, it stands under two metres above the
waterline and cannot be damming two bodies at one level.

**THE RAISE WAS ISOLATED, AND IT IS NOT THE CAUSE.** `LakeBankLiftMeters = 0f` now switches the raise off outright, and
the A/B was run rather than argued:

| | raise 3 m | raise 0 m |
|---|---|---|
| LEFT edge burial | 8.92 m at (3349,6012) | **8.56 m at (3349,6012)** |
| RIGHT edge burial | 8.96 m at (3375,6043) | **7.66 m at (2074,6765)** |
| `meeting the water` | 180 | **182** |
| `proud` worst | 2.79 m | 2.79 m |
| `walled` worst | 3.08 m | **1.58 m** |
| outline covered | 3395 m (97.8%) | 3381 m (97.4%) |
| worst shore deficit | **1.85 m** | 5.58 m |

**The raise moves the outlet's bank by 0.36 m.** The 8.5 m band was there before it and survives without it, so the dark
seam the owner photographed is pre-existing geometry - most likely the cut bank the carve leaves along the river's left
side as it leaves the lake.

**SHIPPED: the raise is OFF, and the state is the §7.79 acceptance EXACTLY** - `meeting the water` 182, `proud` 43 worst
2.79 m, `walled` 175 worst 1.58 m, CENTRELINE 5.23/6.06/10.50, RIBBON `buried` 0 of 715 - with the brush running the
whole corridor (`bankSmoothSamples` 52,427 of 53,204). That is the honest trade: the raise buys the lake's shore
(worst deficit 5.58 -> 1.85 m) and pays for it with a bank 1.5 m higher at the water's edge right where the owner now
wants the two bodies to read as one. **`LakeBankLiftMeters` is the single dial and 0 or 3 are both measured.**

**WHAT IS LEFT, AND IT IS A QUESTION FOR THE OWNER RATHER THAN A HYPOTHESIS.** With the water surfaces coplanar, the
ribbon unclipped, and the bank under 1.58 m, the remaining candidates for the visible seam are: the bank standing that
~1.5 m proud along the left side of the river where it leaves the lake, and the ribbon ENDING at the ring rather than
continuing into the lake. The second is §7.75's unwired `ExtendSourceIntoLake`, and it is the only one of the two that
makes the water itself continuous rather than merely flush.

### 7.85 WIRED: the course is carried into the lake, and the flag that blocked it for two rounds

**The owner:** *"do recommended"* - wire `ExtendSourceIntoLake`, which §7.75 built, measured as geometrically correct,
and reverted because it produced no merge.

**THE BLOCKER WAS ONE METHOD DOING TWO JOBS, AND §7.75 NAMED IT WITHOUT FIXING IT.** `IsRibbonSampleSkipped` refused a
sample for three reasons, and only the third is about the ribbon:

```csharp
if (control >= 0 && ... && feature.Points[control].CarveSkipped) return true;   // (A) not mine to DIG
if (!IsCarveOwned(originXZ)) return true;                                        // (B) not my GROUND
return IsAboveCarveCeiling(originXZ, field);                                     // (C) the ribbon's own test
```

The extension sets `CarveSkipped = true` deliberately - the lake keeps the ground, §7.64 - so (A) refused every control
it added, and (B) would have refused them again, because they are inside the lake. **Two reasons, both about carving,
silently deciding a question about water.** The extension was geometrically perfect and drew nothing.

**THE FIX IS `Point.InLakeOverlap`, AND IT IS A MIRROR RATHER THAN AN INVENTION.** `InOceanOverlap` has meant exactly
this for the sea since the router started appending course past the shoreline - *"so the ribbon overlaps the ocean
instead of stopping at it"*. The lake simply had no equivalent, so its rivers could only ever stop ON the ring.
`IsRibbonSampleSkipped` now asks the ribbon's own question first:

```csharp
if (feature.Points[control].InLakeOverlap) return false;   // RIBBON-owned is not CARVE-owned
if (feature.Points[control].CarveSkipped) return true;
```

**`InOceanOverlap` is deliberately NOT given the same treatment.** The ocean join already works, whatever keeps it
working is demonstrably not this test, and changing two things at once on the strength of one measurement is exactly
how §7.76 happened.

**WIRED FROM `AnchorRiversToLakes`, AFTER THE REPAIR LOOP, AND AFTER THE ANCHOR.** The order is load-bearing in both
directions. After the loop, because §7.32 proved anything the loop can rewrite must be imposed once the loop has
stopped. After the ANCHOR, because the anchor sets the junction's level from the authored course and the extension
copies that level onto the new controls - reversed, the anchor would measure its 200 m blend from a control 60 m
inside the lake and lift the junction above the lake it is supposed to meet.

**Measured on seed 1:**

```
[CarveWaterFeatures] Anchored 1 river source level(s) to the lake they drain ...
[CarveWaterFeatures] Carried the course 60m into its lake with 1 ribbon control(s) ...
river stableId=... controls=101 surfaceY=111.90        (was 100)
RIBBON (rendered Catmull-Rom, 731 samples)             (was 715 - 16 samples now inside the lake)
  buried (water under the ground): 0 of 731
```

One control, not several: `RiverLakePenetrationMeters = 60` and the course's own control spacing is 63 m, so a single
control carries the ribbon 63 m into the water.

**THE ACCEPTANCE TEST HAD TO LEARN THE SAME DISTINCTION, AND THAT IS NOT A CONVENIENCE.** `river-carve`'s rule is
"water above ground means the water is clipping into air", which is a statement about a CHANNEL. Over a lake bed it is
simply what a lake is. With the extension wired but the test unchanged, the reading was `meeting the water 182 -> 169`
and `proud worst 2.79 -> 5.13 m at (3426, 5982)` - a point INSIDE the lake, where 5.13 m of water over the bed is not a
defect but the definition of the place. Both loops now count lake-interior stations SEPARATELY and REPORT the count
(`in the lake (...): 2` centreline, `4` edges) rather than dropping them, because a test that quietly discards the
stations it would fail is the §7.79 failure mode with better manners.

**With the split in place:**

| | §7.79 baseline | extension wired |
|---|---|---|
| controls | 100 | **101** |
| RIBBON samples | 715 | **731** |
| RIBBON buried | 0 of 715 | **0 of 731** |
| CENTRELINE worst | 5.23 m | **5.23 m at the same (968,7238)** |
| `proud` worst | 2.79 m | **1.89 m** |
| `walled` worst | 1.58 m | 1.74 m |
| `meeting the water` | 182 | 169 |

**`meeting the water` 182 -> 169 IS NOT ATTRIBUTED, AND THE HONEST READING IS THAT IT IS RE-SAMPLING.** Both loops
walk the course by CONTROL INDEX -

```csharp
var along = s / (float)(perSide - 1) * (points.Count - 1);
```

- so adding one control moves all 400 edge stations to slightly different ground. `walled` rose by 11 and `proud` fell
by 2, i.e. the movement is a redistribution between adjacent bands, not a new failure; `walled worst` barely moved
(1.58 -> 1.74 m) and `proud worst` IMPROVED. **But that is an argument, not a measurement**, and the way to settle it
is to make the sampling arc-length based so a longer course does not re-sample the same test. That is the next thing
to fix in this probe, and until it is, the 13-station delta should be treated as unresolved rather than as benign.

**A RISK THAT IS NOT YET MEASURED: the overlap is COPLANAR.** The extension controls are pinned to
`lake.SurfaceWorldY` exactly, so for 63 m the ribbon and the lake's own surface are the same plane - the same
situation as the ocean overlap, which pins to sea level and has been accepted, but coplanar water meshes can z-fight. If
the join flickers, the fix is a small lift on the extension controls, and it should be sized from a render rather than
guessed.

---

## 8. Current state / restart checklist

**Verified working:** the editor restart + MCP-bridge automation in `scripts/` is live, and the lake's PLAN is
correct end to end (24-point outline, 550 basin cells, a 17-station spine with a 162 m bed radius). **The lake carve
itself is INERT — it changes no terrain (§7.6)** — so treat "the lake has a basin" as UNVERIFIED until that is fixed.
All three shore/end seals fire, including `SealRiverBanks` which had never run before (§7.2).

**If the editor is wedged and needs a restart, use `scripts\Restart-Unity.ps1`** — the procedure and every hazard are
documented in `AGENTS.md` §9 rule 7. The block that used to sit here described restarting it by hand; it is superseded.



A queued `ResetGeneratedWorld..BuildWaterSurfaces` job never finished, and the main thread stopped producing log
output. Do **not** kill or relaunch Unity from a shell.

**On-disk source state:**

| File | State |
|---|---|
| `InlandWaterFootprintPlan.Core.cs` | §2.3 two-sided re-level **REVERTED** (byte-identical to original); §2.4 `RepairInsertMinGapMeters` assignment **ADDED** |
| `InlandWaterFootprintPlan.BankSeal.cs` | §9.3 `SealLakeShores` **ADDED** |
| `CarveWaterFeaturesStage.cs` | §9.3 lake-shore seal call **ADDED** |
| `RiverCarveTuning.asset` | §1.1 shoulder retune **REVERTED** to `maxBankShoulderMeters: 48`, `maxBankSlopeDegrees: 14`; §9.2 `bankFreeboardMeters` **0 → 1**; §7.16 `bedClearanceMeters` **2 → 5** (this is the river-depth knob that works - see §7.16) |
| `HydrologyProfile.asset` | `minLakeBedDepthBelowSea` **4 → 20**; `minRiverBedDepthBelowSea` **2 → 5** — NOTE: the river value has NO effect, see §7.16 |
| `InlandWaterFootprintPlan.LakeBasin.cs` | **NEW** — the ring-authority bowl, the 5 m inset shoreline, the ring-driven rim and `GuardLakeRing` |
| `InlandWaterFootprintPlan.RiverChannel.cs` | **NEW** — the width-driven channel: one profile shared by the carve and the overlay, the lake taper/suppression, and the lake-interior skip |
| `WaterWriteLedger.cs` | **NEW** — reports when a later pass overwrites a value an earlier one left (§7.28) |
| `InlandWaterFootprintPlan.Core.cs` | `AnchorRiversToLakes`, called by the stage AFTER the repair loop — the confluence fix (§7.32) |
| `InlandWaterHeightmapOverlay.cs` | the river resolve now calls the shared channel profile instead of `RiverCrossSection` (§7.36); §7.68 the LIP comes from the **nearest** reaching segment (`if (_sampleDistances[k] < lipDistance)`), not the highest - the wall in the owner's render. **This file is 586 lines and needs splitting** (`Build`/`BuildExclusionMask`/`SamplePreCarve*` into a `.Bake.cs` partial) |
| `WorldRiverCourseAsset.cs` | **NEW** — the persistence asset (§6) |
| `AuthoredWaterCourses.asset` | **NEW** — holds the authored lake AND ocean inlet; both survive a reload |
| `WorldProbeCatalog.RiverCarve.cs` | **NEW** — the 200-centreline / 400-edge acceptance test (§7.16); §7.62 adds the **RIBBON** block (the rendered Catmull-Rom, not the chord) and the **DRAWN MESH** block (`WorldWaterSystem.Bodies` → `MeshHost` mesh, the measurement that found the stale mesh) |
| `WorldWaterSystem.Inland.cs` | §7.62 `FingerprintInlandRequest` now hashes every control's `CenterXZ` and `SurfaceWorldY` — hashing the control COUNT could not see a re-fit in place, so the inland build was skipped and the drawn water kept the previous build's levels |
| `InlandWaterFootprintPlan.Ribbon.cs` | §7.62 `TrySampleRenderedRibbon` is now the ONE way to sample the ribbon that is drawn; `TrySampleFeature` (a duplicate) is gone, and four call sites use it |
| `InlandWaterFootprintPlan.Adaptive.cs` | §7.62 `InsertPoint` now carries `SurfaceFloorWorldY` from the level it was placed at — the other half of the §7.58 root cause |
| `InlandWaterFootprintPlan.Core.cs` | §7.62 the half-span ground fit was tried in `RefitRiverLevelsToTerrain` and **REVERTED** (measured worse); the reasoning is recorded there so it is not re-derived |
| `InlandWaterFootprintPlan.BankSmooth.cs` | **NEW** — §7.63 the bank relaxation (`SmoothRiverBanks`), bounded to the ring around `CarvedChannelCells` |
| `InlandWaterFootprintPlan.RiverChannel.cs` | §7.63 the lip is a `rim -> natural` smoothstep over 30 m (`RiverLipWidthMeters` 12 → 30) and its target comes from the **nearest** claiming segment; §7.69 the band is **two legs on LOW ground only** (hold the waterline to the half-way point, then release to the land) and stays the single ramp on high ground - splitting it unconditionally cost 91 acceptance stations. **This file is 594 lines and needs splitting** (move `ResolveChannelHeight`/`ProjectOnto` and the lip constants into a `ChannelProfile` partial) |
| `CarveWaterFeaturesStage.cs` | §7.63 `BankSmooth` pass, bracketed by the write ledger, after `RiverChannels` and before the bake |
| `WorldProbeCatalog.RiverBank.cs` | §7.63 now samples **MID / QUARTER / THREE-QUARTER** reach as well as the two extremes (the extremes are not where the terracing is), and prints the carve's own **FIELD** beside the baked terrain so "the carve wrote it" and "the bake put it back" are distinguishable |
| `WorldWaterSystem.Inland.cs` | render subdivision split, fingerprint render inputs, cumulative-fall flow — all KEPT |
| `WorldWaterSystem.Reconcile.cs` | null-material warning — KEPT |
| `WorldProbeCatalog.RiverClip.cs` | exhaustive lane-split clip probe — KEPT |
| `WorldProbeCatalog.LakeSite.cs` | §9.4 pad-aware + carved-shelf tier — KEPT |
| `RiverWaterLiveProbe.cs` | mouth fix, flow profile, source-cascade dump with SKIPPED column — KEPT |

**The authored lake and its ocean inlet are in `AuthoredWaterCourses.asset` and survive a domain reload** (§6). No
re-authoring is needed between carve changes. The lake level is the **constant 111.9 m** — never sampled from the live
terrain, which reads the previous build's carve and sinks the lake on every rebuild (§7.19).

---

## 9. Method notes

- **Look at a render before trusting a number.** Two rounds were spent building probes to infer what hiding the
  terrain showed in one shot. The shoulder retune that broke the build was visible in a before/after pair that was
  already on disk.
- **Bisect, do not reason.** The 526-issue failure was attributed in one build by reverting a single asset and
  re-running.
- **Diagnose at the layer the symptom lives in.** Three numeric probes inferred an edge burial that
  `Edge.cs`'s own comment explains in a sentence.
- **A probe that cannot fail is not a probe.** Two of the three bugs in this session's own tooling produced confident
  clean results (`0/0 (0.0%)` twice) from reading no data at all.
