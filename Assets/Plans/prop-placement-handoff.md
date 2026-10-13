# Prop Placement — Handoff

**Date:** 2026-10-12 (revised after the seating/orientation work, then again after the wall-face and generator-frame work)
**Branch state:** uncommitted working tree — **not** all prop-placement work. Read §7 before staging.
**Harness (the only diagnostic for this subsystem):**

```powershell
unity command run_script --file AgentScripts/PlacementHarness.cs --entry PlacementHarness.Run --project-path A:\Zombera
```

**After editing any file under `Assets/`, run `unity recompile --project-path A:\Zombera` first.**
Without it the CLI answers from the stale assembly and a correct fix looks like it did nothing — see §6.

---

## 1. The objective, in the user's own terms

> "this prop placers idea is to auto place props as close to correct as possible then i move it if i
> must then use the tool to save the prefab then the modular building generator will use prop placement
> configuration to pick from a list and place it avoiding doors etc"

> "to be correct a prop needs to be completely just touching floor not sunken and same with walls
> needing to be touching on side of the prop not sunken into walls"

> "add randomisation per place with different pieces ideally the placer will get it looking like a
> plausible realistic bathroom without any intervention"

| Criterion | Definition | Pass |
|---|---|---|
| **Floor seating** | `lowest geometry Y − floor surface Y` | `0.000` (never negative) |
| **Wall seating** | `nearest geometry edge − that wall's face` | `+WallBackGap` (0.020) for wall-backed; `≥ 0` always |
| **Variety** | two rooms of the same size, different seeds, different layout | yes |

---

## 2. Status — everything below is fixed and measured

Thirteen defects, all confirmed against the harness or against the generator's own output. Seven were **not** in
the previous versions of this document, and three of those it recorded as already correct — those three records
were wrong. Four more (14–17) came out of the randomisation and door work below.

**Twelve are fixed in this change set. Defect 12 is NOT** — it was found while checking the generator path and
has been reverted, because the generator is not in scope yet: the prop work here authors per-room placements,
and the generator will later just place them. See §4.2 for the finding and the fix.

### 2.4 Randomisation — each Place is a re-roll, and it stays correct

Every press of **Place** draws a fresh seed (`RoomPropPlacementTool.NewSeed`), reported in the result and
re-enterable in the panel's **Seed** field (`0` = a new room each time). The seed is threaded into the
auto-save, because a layout written from a different seed than the one on screen saves a room nobody has seen.
The seed is MIXED rather than added (`Mix`), since `Seed + roleIndex` moved the wall choice and the piece
choice together and neighbouring seeds returned the same room; two first-found choices are now seeded as well
(the anchor tie-break among equally-clear masks, and the accessory pick among comparable pieces).

Measured over 400 rolls per shape (`AgentScripts/RandomisationReport.cs`): **0 refusals** and **148–221 distinct
layouts** on four shapes, every piece reachable, and the accessory count constant at 1. One bias the sweep
found and fixed: the three vanities are 0.785/1.042/1.042 m of run, so the 0.20 m choice band admitted only the
smallest and every room on every seed got the same vanity — it now widens by one size step.

`RoomPropRandomisationTests` sweeps 200 seeds per shape and asserts every accepted room is inside its walls,
shares no floor, and carries every required role; plus a distribution test that fails if a role comes out as
one prefab or one wall on every seed. `PlacementHarness` measures every seed it prints and reports `FAULTS:` —
that column is what found defects 15 and 16, and it reads **empty on all 8 seeds** now.

| # | Defect | Where | Before | After |
|---|---|---|---|---|
| 1 | `RunMin`/`RunMax` permuted axes — the run read the DEPTH | `RoomPropTypes.cs` | slab 0.103 m for a 0.843 m rail | run cursor exact on all four |
| 2 | Wall-mounted branch ignored the geometry | `RoomPropPlacer.cs` `BuildPlacement` | rail −0.083 | +0.020 |
| 3 | No seed reached the placer from the generator | `BathroomPacker`, generator, tool | 1 layout per size | 8 seeds → 8 layouts |
| 4 | Every fixture on one wall | `RoomPropPlacer.Spread.cs` (new) | all 4 on +X | spread over 3 walls |
| 5 | **`InwardYaw` was 90° off** — every prop stood SIDEWAYS | `RoomPropPlacer.cs` | run across the wall | run along the wall |
| 6 | **`WallBackGap` subtracted instead of added** | `RoomPropPlacer.cs` | −0.020 (buried by exactly the gap) | +0.020 |
| 7 | **`RoomVolume.FloorY` is not the visible floor** | `RoomFloorProbe.cs` (new) | 0.100 inside `SM_Floor` | bottoms on `SM_Floor` at 0.200 |
| 8 | **Two fixtures on different walls shared floor** | `RoomPropPlacer.Spread.cs` | toilet + vanity shared **0.614 × 0.337 m** | `OVERLAP ... none` |
| 9 | **A prop's front is a measurement, not a convention** | `RoomPropTypes.FrontIsNegativeZ` | vanity drawer **inside the wall** | `frontIsNegativeZ: 1` on all three vanities |
| 10 | **Wall clutter hung off the volume plane, not the floor** | `MountHeight` semantics | rail ~1.05 m above the floor | logical **1.5 m above the floor** |
| 11 | **A wall's face is not the volume's bound** | `RoomWallProbe.cs` (new) | tub and rail **0.079 m into the plaster**, toilet end 0.049 | all four props `+0.020` off the measured face |
| 12 | **The generator converted a building-local pose through the room folder** — FOUND, NOT FIXED | `ModularSingleLevelHouseGeneratorTool.Layouts.cs` | every authored layout lands **one room outside the building** | deliberately reverted; see §4.1 |
| 13 | **A toilet's front was read off its SEAT RING, which is its hinge end** | both prop lists | every toilet **faced the wall**, bowl in the plaster | yaw 90 → 270; tank at the wall, bowl into the room |
| 14 | **A doorway was converted to room-local TWICE** — the request's doorway landed 12 m outside the room | `RoomPropPlacementTool.BuildRequest` | no doorway rule did anything: furniture across the doorway on **8 of 8 seeds** | rail 0.843 → clear, tub 0.450 → clear, vanity 0.035 → clear |
| 15 | **A run is mirrored by the wall's own yaw** — the seated extreme ignored it | `RoomPropPlacer.SeatedRunMin` | `BathTub06` **0.126 through a wall** and 0.776 across a doorway | 0.050 off both walls; only the one asymmetric run could reach it |
| 16 | **A child was placed on its parent's PIVOT** | `InstantiateChildren`, `InstantiateLocalChildren` | basin **0.076 m inside the plaster**, 3 of 8 seeds | `+0.020`, the same wall gap its vanity has |
| 17 | **Only one wall per fixture, so a corner bath cannot be seated** | `RoomPropTypes` | `BathTub06` (flat **−X** and **−Z**, curve facing +X/+Z) seated as freestanding on one wall | **not fixed** — see §4.1 |

### 2.3 Defect 11 — the walls, measured rather than assumed

A `RoomVolume` carries a floor PLAN, and its edges are not the wall faces any more than its plane was the
floor. Measured on the 5x5 bathroom against the volume's own bounds:

| wall | bound | innermost wall mesh | inset |
|---|---|---|---|
| **+X** | 43.500 | 43.401 | **0.099 inside** |
| **+Z** | 13.500 | 13.401 | **0.100 inside** |
| −X | 40.500 | 40.501 | 0.000 (flush) |
| −Z | 7.500 | 7.501 | 0.000 (flush) |

Two of the four walls stand a decimetre inside their bound, so a prop seated `WallBackGap` off the bound is
buried on those two walls and correct on the other two — which is exactly the pattern reported (`vanity
correct, bathtub inside the wall, towel rack going into the wall, toilet wrong direction`; the vanity was the
one prop that landed on a flush wall, and the toilet's *own* facing was right — its far end was simply 0.049 m
inside the +Z plaster).

`RoomWallProbe` reads the finished interior from **renderer mesh bounds**, not raycasts: a wall's collider is
not guaranteed to be active on a staged prefab, and a raycast from inside the room also hits any prop already
standing against that wall. Wall-like means tall, thin across the axis it faces, and standing on that wall's
plane — which is what keeps the foundation slab out, since it spans the whole building and its building-wide
edge otherwise reads as a 3.000 m inset on all four walls. Three samples per wall, median, and a wall must be
found by two of them before any inset is applied.

**Measured across all 27 shipped buildings (864 rooms): 834 have a measured inset, 0 exceed 0.20 m, and 12
have fewer than four walls found** (those fall back to the bound on the wall that was not found, which is the
safe direction). This was never a 5x5 quirk.

### 2.2 The front datum, and why no yaw formula could have worked

`InwardYaw` carried local **+Z** onto the wall's inward normal — one convention for every prop. The props
do not share one. Measured from the only part of each that cannot be symmetric, because a vanity's depth
extents (−0.251..+0.231) say nothing about which end is the drawer:

| prop | how the front was measured | result |
|---|---|---|
| `BathroomVanity01/03/05` | the `…Drawer` face overhangs local −0.247 / −0.240 / −0.268 | front is local **−Z** |
| `Toilet01/02/04` | the **tall** half — raised lid, handle, flush button, all at +Z — with bowl and seat reaching −Z | front is local **−Z** |
| `TowelHanger03/04`, `TissueHanger01` | no marker part exists; the plate is authored ON the pivot plane, so the plate end is the wall end | front is local **−Z** |

So the vanity was seated with its **drawer in the wall** while the toilet was right. `FrontIsNegativeZ` is now authored per module — in **both** the palette and `BathroomModuleCatalog`, which are separate lists —
and drives three things: `FacingYaw` (a 180° turn), `WallSideDepth` (which edge goes to the wall) and
`SeatedRunMin` (a 180° turn mirrors local X onto the run axis, so the extreme that lands on a slab's low
edge flips too; the slab's WIDTH does not).

**THE HALF-MEASURE THAT COST A CYCLE:** with the flip, the wall-side extreme is `MaxDepth` but its
coordinate ALONG THE INWARD NORMAL is `−MaxDepth`. Returning `+MaxDepth` seated the vanity **4 cm through
the wall** (box z 7.54 against a face at 7.500). A flip reverses the sign as well as the end.

**AND THE MEASUREMENT THAT COST TWO MORE ROUNDS: reading a SYMMETRIC part.** The toilet's flag was first set
from `ToiletSeat0n`'s offset (+0.091 / +0.117 / +0.101), read as "the seat is at +Z, so the front is +Z". A
seat ring spans the whole bowl, so that offset is its HINGE end — the opposite end from the bowl. Every toilet
was therefore placed with its **bowl in the wall and its tank in the room**, and it was reported correct twice,
because a front/back swap leaves every clearance in the harness table reading `ok`. Settled by measuring the
shape instead: a toilet is 0.83 m tall at the tank and 0.40 m at the bowl rim, and in all seven prefabs the
tall half is at +Z. Fixed in both lists; the toilet's yaw on the −X wall went **90 → 270**.

`MeasurePropFronts.cs` reproduces the overhanging-part rows from the geometry, and
`MeasureToiletFacing.cs` prints `frontIsNegativeZ should be …` for every toilet from the tall half — so the
flags can be re-derived rather than trusted. `BathroomPropDataTests` pins both shipped lists, because this datum
is DATA and a wrong one produces no symptom any clearance table can see.
`RoomPropMeasure.ConventionalWallHeight = 1.5` is the wall-clutter default.

### 2.1 Defect 8, and why five green checks missed it

Spreading roles across walls introduced this: every wall's run belongs to one of the room's four
corners, and `AnchorAtStart` only ever considered the doorway, so two ADJACENT walls could both lay
their fixtures out FROM THE SAME CORNER. On the 5x5 the toilet (on −X) occupied x 0.02..0.66 /
z 0.05..0.39 and the vanity (on −Z) occupied x 0.05..0.83 / z 0.02..0.50.

**Every other column read `ok`** — floor clearance, wall clearance and axis assignment all compare a
prop to a WALL, and each was correctly seated on its own wall. Nothing compared a prop to another prop.
A greedy "try the other end, keep the smaller clash" fix did **not** work either: in a 3 m-wide room
both ends of the end wall are crowded by the two long walls, so it kept a 0.207 m² clash over a
0.265 m² one and left the room wrong.

The fix is a bounded search — at most four walls, so at most sixteen anchor combinations, evaluated in
mask order, preferring a clash-free arrangement and then the fewest flips from the doorway choice. On
the 5x5 it settles on ONE flip (the toilet moves to the far end of −X), which is also the minimal
change to a room that was otherwise right.

There are now two guards, and **both are needed**: the harness prints an `OVERLAP` table, and
`TryPack_NoTwoFixturesShareFloor` asserts it. Add a check of this kind whenever placement gains a new
degree of freedom — the existing five checks were all in one direction.

Current harness, 5x5 bathroom (3.0 × 6.0 m):

```
PLANES    floor y=0.200   x=[10.500..13.500]   z=[7.500..13.500]
FLOOR     surface at/below FloorY: y=0.200   (9/9 columns)
          nothing above FloorY=0.200, so props bottom on the visible floor

prop                 yaw  wall(yaw)  contact   floorClr   backClr   verdict
BathTub03             270         +X       +X     -0.002     0.020   ok
Toilet02               90         -X       -X      0.000     0.020   ok
BathroomVanity01        0         -Z       -Z      0.000     0.020   ok
TowelHanger03         270         +X       +X      1.096     0.020   ok
```

`BathTub03`'s `-0.002` is the prefab's own geometry (its local `min.y` is −0.001), not the placer.
`TowelHanger03`'s `floorClr` is 1.096 because it is a wall accessory mounted at y = 1.13.

**Tests: 18/18**, assembly `Zombera.Tests.BathroomLayout`:

```powershell
unity command run_script --file AgentScripts/BathroomTestScene.cs --entry BathroomTestScene.Before --project-path A:\Zombera
unity command run_tests --project-path A:\Zombera -- --mode editor --filter BathroomPackerTests
unity command run_script --file AgentScripts/BathroomTestScene.cs --entry BathroomTestScene.After --project-path A:\Zombera
```

`BathroomTestScene` clears the open scenes' dirty flags at both ends — the runner refuses to start on a
dirty scene and offers to save it, which writes a ~1.7 GB scene that is fully regenerated. **Never save it.**

---

## 3. The orientation convention, and the reference that settles it

**A prop's depth is its local Z and its front is its local +Z, so the yaw carrying it onto a wall is
`Atan2(inwardNormal.x, inwardNormal.z)` in degrees — nothing added or subtracted.**

The reference is **hand-authored, not derived**: `Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x3/BathroomLayout_B.prefab`
is instanced in the 3x5 building's `Bathroom_L0` (RoomVolume x −1.5..1.5, z 10.5..13.5) at identity
rotation, and four of its props are backed on the **−Z** wall at **yaw 0** with their back edges on that
wall's face to within 4 mm:

| Prop | pivot z | depthMin | back edge | wall face |
|---|---|---|---|---|
| Toilet01 | 10.84 | −0.341 | **10.499** | 10.500 |
| TowelHanger03 | 10.60 | −0.103 | **10.497** | 10.500 |
| TissueHanger01 | 10.61 | −0.114 | **10.496** | 10.500 |
| BathroomVanity05 | 10.77 | −0.268 | **10.502** | 10.500 |

The −Z wall's inward normal is +Z and `Atan2(0, 1)` is 0. That is the whole verification, and it is a
measurement rather than an argument. **Do not re-derive the yaw from reasoning** — that is what produced
the 90° error and then two separate comments claiming it had been verified.

A second, independent anchor is any prop's own geometry: a wall-mounted towel rail 0.842 m long and
0.103 m deep can only have its depth perpendicular to the wall, and its run along it.

---

## 4. Open items

0. **A KITCHEN IS A RUN, NOT A SET OF FIXTURES — the next placement mode.**
   `Assets/02_Shared/Prefabs/Prop_Placement/Kitchen/KitchenLayout1.prefab` is a hand-authored complete kitchen
   and measures as an **L-shaped assembly**, not a scatter of props (`MeasureReferenceLayout.cs` reads it;
   nothing is instantiated):

   - Footprint **5.22 x 1.62 m**, wall cabinets topping out at **2.215 m**.
   - Base units at **y = 0**, every one **0.60 m deep** and **0.92 m tall**, spaced 0.40-0.45 m apart with
     widths 0.42-0.60 — i.e. they **tile the run contiguously, with no gaps**.
   - **Slots are specialisations of a run position**, not separate props: `KitchenOven01` sits in the run with
     `GasStove07` ON it at y = 0.92 and `KitchenExhaust05` above that at 1.89; `Sink02` sits on
     `CabinetA_Sink` at y = 0.93.
   - Wall cabinets (`CabinetA05/06/07`, 0.63 tall, 0.42 wide) repeat the same tiling at **y = 2.21**.
   - **A corner unit joins two runs**: `CabinetACorner01` (0.78 x 0.78) with its wall cabinet above, and the
     second run (`CabinetA02` x2 at **yaw 270**, plus a wall cabinet and a microwave) turns along the
     perpendicular wall.
   - `Refrigerator03` (0.93 x 1.85 x 0.93) stands **at the END of the run, proud of the wall** (z = 0.46 against
     the run's z = 0) — a tall appliance bookends the run rather than tiling into it.

   **What the code needs, and why none of it exists yet:** a run whose members share ONE depth and ONE top
   height, seated from a corner; slots reserved inside it for a sink and for a stacked appliance + hob +
   extractor; a second run meeting it at the corner; and wall cabinets on the same tiling at their own height.
   Today every module is seated independently from its own measured extents at `WallBackGap` and one piece is
   placed per role — the opposite of a tiled run, and the reason a Kitchen currently gets four unrelated props.

1. **A CORNER BATH CANNOT BE PLACED CORRECTLY YET** — the next piece of work. `BathTub06` is a 1.20 x 1.20
   corner unit: measured from its MESH VERTICES, its geometry hugs its local **−X** and **−Z** box edges
   (54% of each, against 21% for +X/+Z), so it has two flat sides and its curve faces +X/+Z. `BathTub03` and
   `BathTub04` hug all four sides equally and are straight units. A module knows exactly ONE wall side, so a
   corner unit is seated as if freestanding (`wallBacked = false`) against a single wall — one wall short of
   where it belongs. What it needs:
   - **Module data: which two local sides are flat**, per prefab, like the front datum. Not derivable from
     extents, and `MeasurePropShape.cs` measures it (edge-hug fraction per side).
   - **A corner, not a run.** The corner fixes the yaw, so the module's four orientations are the room's four
     corners, chosen by the seed and skipped when either of that corner's two walls carries a doorway span.
     Clearance is tested against BOTH walls, and `wallBacked` becomes true so it seats at `WallBackGap`.
   - **A change to the slot model**, which is the part that is not a tweak: `CollectWallSlots`/`EmitPlanned`
     treat a fixture as a stretch of ONE run, and a corner unit occupies the END of two runs at once
     (1.18 m along each wall here), so both must be reserved and the other roles packed around them.
   - **A decision the code cannot make:** prefer a corner and fall back to a wall, or treat a corner as the
     only legal seat (in which case a room with both corners taken gets no bath at all, and by the placer's
     own rule is left bare).
2. **The generator's two instantiation sites are wrong, and the fix is known — deferred, not applied.**
   `StampLayout` and `InstantiatePackedRoom` both take a pose that is already in the BUILDING ROOT's frame and
   convert it through `container` — the room's own folder, which sits at the room's centre — so the centre is
   added twice. Measured: the 5x5's bathroom stamped `BathroomLayout_C` at world (24.0, 0.2, 21.0) for a room
   centred at (12.0, 10.5), a whole room outside the building. The fix is `root.TransformPoint(pose)` in place
   of `container.TransformPoint(pose)` (and `root.rotation` for the rotation) in `StampLayout`,
   `InstantiatePackedRoom`'s fixture and its basin, with `StampLayout` taking the root as a parameter.
   **Verified when applied**, then reverted with the rest of the generator edits — see below.
2. **A stamp rotates a NON-SQUARE layout by 90°, which cannot fit the room it matched.** `ResolveStampYaw`
   answers only from the door walls, and `StampLayout` applies whatever it returns, so a 3x6 layout whose
   authored door is `MinZ` is turned 90° for a room whose door is `MinX` — a footprint that no longer matches,
   swinging its off-pivot furniture out of the room. Measured: `yaw=90 authoredDoorWall=MinZ
   actualDoorWall=MinX footprint=3.0x6.0`, leaving layout C's fixtures 1.5 m outside a 3 m wide room.
   **`BathroomLayout_C` itself is authored CORRECTLY** — it is labelled "galley bath, 3x6 m" and its furniture
   sits against that room's −Z wall exactly as B does against its own walls; both A and B are centred on their
   pivots, and no content change is wanted. `CollectFittingLayouts` already states the rule ("only a footprint
   that fits by ROTATION has to be square", via `RoomLayoutFitter.IsRotationSafe`), but nothing applies it to
   the chosen yaw. The fix belongs there: allow only 0°/180° for a non-square footprint.
3. **The generator's packed path has no verified instance.** Every bathroom in every footprint tried so far is
   dressed by an authored layout, so `InstantiatePackedRoom` has not been observed end to end. The studio
   tool's own path — the one the user works in — is verified by the harness.
4. **Authored layouts are not inset to the measured walls.** A layout is a whole arrangement authored against
   the volume's bounds and stamped as one piece — B's props sit on the volume's own −Z bound to within 4 mm —
   so fitting it to a measured rectangle would move and resize the user's own arrangement. Consequence,
   measured: in a 3x3 bathroom whose +Z wall is 0.100 inside its bound, **B's `BathTub06` ends 0.098 m inside
   the +Z plaster** while its other three props, on flush walls, are fine. Packing measures because it places
   loose fixtures against clearances; a layout would have to be re-authored or shifted.
5. **Window avoidance has never been exercised.** The harness reports `windows=0` on the 5x5, and §8 of the
   previous handoff noted the `stamp building door/window wiring` job reported `windows=0` across all 23
   buildings. `TryPack_WallClutterAvoidsAWindow` passes, so the placer's rule works — but with no window in
   any building it has never run against real data. **Worth a look before this is called done**, since
   window avoidance is a stated requirement.
6. **No wall/floor-gap decision has been made for `WallBackGap = 0.020`.** The hand-authored layout seats
   backs **flush** with the volume's wall line (0.000 ± 0.004), while the placer keeps 0.020. Now that the
   measured wall face is known to be 0.000–0.100 inside that line, 0.020 off the *measured face* is the
   defensible reading and is what the harness verifies; the question is only whether the user wants the props
   visually flush instead.
7. **The studio currently holds three buildings at the origin.** `correct`, `correct 2` and
   `Residential_1_Bedroom_5x5_Stage` are all at `(0, 0, 0)` with identical bounds, so any Scene-View capture
   of the bathroom is a composite of all three and the fixtures cannot be attributed by eye. Measurements are
   unaffected — each building's props are read from its own room folder — but a *visual* comparison needs one
   of them moved clear.
8. **Committing.** See §7.

---

## 5. What the harness reports, and why it changed

The previous harness reported **only the wall whose gap was smallest in absolute value**, and that hid a
real breach: a tub 0.390 m through the +X wall was printed as `-Z, wallClr 0.050`, because 0.050 < 0.390 —
and 0.050 is `endInset`, so it read as an exact pass and the tub was recorded as a regression baseline.
The same table's `BathroomVanity01 -0.161` and `TowelHanger03 -0.401` were real, but were being read
against the wrong wall.

It now reports:

- **all four wall clearances**, plus `wall(yaw)` (the wall the placer aimed at) and `contact` (the wall the
  geometry is actually against, taken as the smallest **signed** clearance). When those two disagree, the
  yaw and the placement disagree — which is exactly how defect 5 was caught.
- yaws and pivots in the **placer's own room-local frame**. The room folder is CENTRED, so its
  `localPosition` is offset by half the room and comparing one against the request's `0..width` rect reads
  as correct while being a room out.
- an **axis-assignment table**: the module's run and depth spans against the measured world X and Z spans
  of the placed geometry, judged against the CONTACT wall. `SIDEWAYS` means the run is across the wall.
- a **floor probe**, which is what settled the floor question (§2, defect 7).
- a **seed sweep** — one room under 8 seeds. Repeated rows mean the seed is not arriving.
- an **INTERIOR / WALLS block** — the volume's rectangle against the measured one and the per-wall insets, so
  a buried prop is explained by a number rather than by the absence of one (§2, defect 11).
- **It ADOPTS the staged building instead of re-staging it.** It used to call `Stage(clearPrevious: true)`,
  which deletes **every** `*_Stage` root in the scene — so running the harness destroyed a building the user
  had already dressed. It now refuses unless Prop Studio is open and the 5x5 is the building staged there, and
  says which of adopt/refuse it did. It also corrects `wall(yaw)` for `FrontIsNegativeZ`, without which a
  correctly seated vanity was reported as `CHECK aim +Z vs contact -Z` — a verdict that reads as a facing bug
  and is not one, which is worse than no verdict.

Companion diagnostics, all read-only and all in `AgentScripts/`:

| Script | Answers |
|---|---|
| `SurveyWallInsets.cs` | every room of all 27 buildings: measured inset per wall, and any outlier (§2.3) |
| `VerifyGeneratedBathroom.cs` | generates footprints, then measures each bathroom mesh against the measured walls; says which path dressed the room |
| `ProbeLayoutAnchors.cs` | where each authored layout's furniture sits in its OWN frame — the pivot question (§4.1) |
| `ProbeLayoutStamping.cs` | the transform chain from a building root to one fixture — what found defect 12 |
| `ProbeStudioRoots.cs` | what is in Prop Studio and where; finds stacked copies (§4.6) |
| `FrameStagedBathroom.cs` | aims the Scene View at the staged building's bathroom for a capture |
| `BathroomTestScene.cs` | clears scene dirtiness around a test run (§6) |

`SurveyWallInsets`, `VerifyGeneratedBathroom` and `ProbeLayoutStamping` build their geometry in a **preview
scene**, so they never dirty or clutter the open scene — verified, a test run after them reported
`cleared 0 dirty scene(s)`.

---

## 6. Traps that have cost time here

- **`unity recompile` is mandatory after editing `Assets/*.cs`.** Without it the CLI answers from the stale
  assembly. Measured: a correct `InwardYaw` fix produced byte-identical harness output because the `eval`
  idle-check passed against the old build. Verify a code change by calling it directly
  (`unity command eval "return Zombera.Editor.RoomPropPlacer.InwardYaw(new UnityEngine.Vector2(0f, 1f));"`)
  before trusting a harness run.
- **A comment recording a verification is not the verification.** Two comments in `RoomPropPlacer.cs`
  asserted the yaw and the wall-backed seating had been "VERIFIED AGAINST THE HARNESS" while the code
  contradicted both, and the previously-recorded "three hand-corrected props at 0, 90 and 180" does not
  reproduce from the formula it describes. Measure, then write the comment from the measurement.
- **The test runner refuses to start if any open scene is dirty** — clear the flag in memory, both before
  and after; see §2. A dirty **Prop Studio** wedges `RetrieveTestList` and needs
  `powershell -File scripts\Restart-Unity.ps1`.
- A `.cs` write under `Assets/` triggers a real domain reload, which drops the CLI connection for a few
  seconds. Retry loop, not a restart.
- **CLI `run_script` cannot bind overloads with optional parameters before an `out`** — this is why `Stage`
  is split in two. The new `seed` parameters are therefore placed **after** `out reason`, which also keeps
  the ~9 existing diagnostics and the panel compiling unchanged.
- **`AddComponent<RoomPropLayoutAuthoring>()` returns `null`** from the in-memory script host, while
  `AddComponent<BoxCollider>()` works. Tagging is best-effort; the save warns rather than failing.
- **`AssetDatabase.FindAssets` needs the trailing ` t:Prefab` filter** when the name contains a space.
- **Screenshots via CLI resolve a relative `--save_path` under `Assets/`.** An **absolute** `--save_path` is
  also rewritten to `Assets/…`, so the file always lands inside the project, Unity imports it, and a stray
  `Assets/artifacts` + `.meta` appears. Move the file to `artifacts/` and delete the stray folder — deleting
  it while Unity holds it open needs `unity recompile` afterwards to drop the `.meta`.
- **`unity command eval` splits its `--code` argument on spaces**, so a multi-statement or `|`-containing
  snippet dies with *"eval takes 1 positional values but got N"* or *"--timeout expects Int32"*. One-liners
  only; anything else goes in a file for `run_script`.
- **`SceneManager.MoveGameObjectToScene` rejects a child** — *"Gameobject is not a root in a scene"*. To build
  a hierarchy in a preview scene from Unity primitives, move each object into the scene **before** parenting
  it (`GameObject.CreatePrimitive` always appears in the active scene).
- **Panel prefs** are `EditorPrefs` keys `Zombera.PropPlacement.{Prefab,Palette,PaletteRoom,Options}`.
  A stale `RoomPropPalette_Bathroom.asset` path was observed; the `RoomKey` fallback recovers from it.

---

## 7. Working-tree warnings — read before you `git add -A`

The working tree is **105+ entries** and is **not** all prop-placement work.

- **Deleted tracked assets** (in HEAD, absent on disk): `Residential/3x3`, `3x6`, `6x3`, `6x4` (folder +
  prefab + meta each), plus the three inert `Bathroom_Layout_1/2/3.prefab`. A new untracked
  `Residential/3x5` exists. This looks like a building-size-matrix reorganisation, **not** prop-placement work.
- **[VerifyPropPlacementAllBuildings.cs](AgentScripts/VerifyPropPlacementAllBuildings.cs) will fail** — it
  exercises the deleted 3x6 and 6x4 prefabs.
- **21 building `.prefab` files are modified** by the earlier `stamp building door/window wiring` job, which
  reported **`windows=0` across all 23 buildings** (§4.1).
- `AgentScripts/` is outside `Assets/`, so those files cost no domain reload and are safe to keep.

The prop-placement changes are these, and they are one coherent change:

| File | Change |
|---|---|
| `Assets/Editor/Props/Placement/RoomPropTypes.cs` | `RunMin`/`RunMax` identity; `FrontIsNegativeZ` |
| `Assets/Editor/Props/Placement/RoomPropPlacer.cs` | `InwardYaw`; one trailing-edge seating rule |
| `Assets/Editor/Props/Placement/RoomPropPlacer.Spread.cs` | **new** — wall per required role |
| `Assets/Editor/Props/Placement/RoomFloorProbe.cs` | **new** — measured floor surface |
| `Assets/Editor/Props/Placement/RoomWallProbe.cs` | **new** — measured wall faces (§2, defect 11) |
| `Assets/Editor/Props/Placement/RoomScan.cs` | use the probed floor and the measured walls |
| `Assets/Editor/Props/Placement/RoomPropPlacementTool.cs`, `.Save.cs` | thread the seed; `Adopt` |
| `Assets/Editor/Props/BathroomPacker.cs` | thread the seed |
| `Assets/Editor/Props/ModularSingleLevelHouseGeneratorTool.Layouts.cs` | per-room seed; probed floor. **UNCHANGED by this work** — the frame and wall-probe edits were reverted (§4.1) |
| `Assets/Editor/Props/BathroomModuleCatalog.cs`, `.../Bathroom_RoomPropPalette.asset` | front datum and mount heights on the accessories |
| `Assets/Editor/Props/Placement/RoomPropPalette.cs` | `frontIsNegativeZ` on an entry |
| `Assets/Tests/Editor/BathroomLayout/BathroomPackerTests.cs` | geometry seating; no shared floor |
| `Assets/Tests/Editor/BathroomLayout/RoomWallProbeTests.cs` | **new** — the wall reading, in a preview scene |
| `Assets/Tests/Editor/BathroomLayout/BathroomPropDataTests.cs` | **new** — pins the front datum in both shipped lists |
| `AgentScripts/PlacementHarness.cs`, `AgentScripts/BathroomTestScene.cs` | diagnostics |
| `AgentScripts/MeasureToiletFacing.cs` | **new** — re-derives every toilet's front from the tall half |

**REVIEWED AS ONE SUBSYSTEM, NOT ONE CHANGE.** The generator file is deliberately absent from it: the prop work
authors per-room placements through `RoomPropPlacementTool`/`RoomPropPlacer`/`RoomScan`, and the generator will
later just place what that produces. Anything found in the generator along the way is recorded in §4 for when
that work starts.

---

## 8. The test gap that let all of this through

`TryPack_FixturesNeverLeaveTheRoom` asserted only `p.Pivot`, and **a pivot stays inside the room while the
prop's geometry is through the wall** — a prop's pivot is not its centre (`Toilet02` reaches 0.324 m behind
its own). So the suite passed 17/17 on a layout where a 1.356 m bath sat 0.390 m through the +X wall.

`TryPack_FixtureGeometrySeatsOnAWallAndNeverEntersIt` now checks all four corners of the module's measured
run × depth rectangle, rotated by the yaw, and requires the nearest approach to a wall to be within
`[-0.001, 0.06]` — not through a wall, and touching one rather than floating. It is a real test: the
pre-fix −0.390 m cannot satisfy that band.

**When adding a placement test, assert on the GEOMETRY, not the pivot.**
