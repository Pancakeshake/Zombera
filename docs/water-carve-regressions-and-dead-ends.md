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



### 7.12 Authoring trap: never set a lake level from the live terrain

The lake level was first computed as `SampleGround(centre) - 5`, which read **116.9 m** against natural terrain and
therefore authored **111.9 m**. On the next build the same code read **107.9 m**, because the previous build's carve
had already dug the basin — so the level would sink several metres on every rebuild. Authoring feedback that looks
like a carve change and is not. **Pin the level to the natural ground the probe measured, as a constant.**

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
| `RiverCarveTuning.asset` | §1.1 shoulder retune **REVERTED** to `maxBankShoulderMeters: 48`, `maxBankSlopeDegrees: 14`; §9.2 `bankFreeboardMeters` **0 → 1** |
| `WorldWaterSystem.Inland.cs` | render subdivision split, fingerprint render inputs, cumulative-fall flow — all KEPT |
| `WorldWaterSystem.Reconcile.cs` | null-material warning — KEPT |
| `WorldProbeCatalog.RiverClip.cs` | exhaustive lane-split clip probe — KEPT |
| `WorldProbeCatalog.LakeSite.cs` | §9.4 pad-aware + carved-shelf tier — KEPT |
| `RiverWaterLiveProbe.cs` | mouth fix, flow profile, source-cascade dump with SKIPPED column — KEPT |

**The authored lake is in-memory only and is gone after any domain reload** (§6). Re-author it before building, with
the level at the **constant 111.9 m** from §9.6 — never from the live terrain.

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
