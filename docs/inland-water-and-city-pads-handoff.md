# Inland Water & City Pads — Handoff

Updated: 2026-09-15
Scope: the lake/waterline work, the city-pad water clearance change, the **city-pad placement fix**, and the
**inland-water carve ordering fix** that was blocking every quota ≤ 13 (§8a),
written for whoever picks up **Plan Inter City Highways / Apply City Pads / Refine Roads** next.

Read first (source of truth, do not re-derive):
- `docs/world-builder-pipeline.md` — pipeline SoT.
- `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuildStageRegistry.cs` — the ONLY place stage order/prereqs live.

---

## 1. TL;DR for the roads/pads work

1. **Lakes render a level water plane clipped to a spline ribbon.** The terrain is shaped to meet it — the
   water is never lowered. Half-width is one world-wide value, `LakeIdealHalfWidthMeters = 246`.
2. **Every lake end cut is now sealed**: ground in front of each cut is lifted to `water + 1 m` across the
   ribbon's full width, so the water's end face always lands on higher ground.
3. **City pads beside water are now genuinely raised** to `water + 5 m` (`CityPadWaterClearanceMeters`).
   Before this change the raise was silently discarded by the pad stamp — see §3.
4. **Every city now owns exactly one pad, by identity** — see §7. Pads carry
   `SiteIndex` / `SiteStableId`, `ApplyCityPads` reconciles them against the current site centres, and no
   code pairs the two lists by array position any more.
5. **`site.PadHeightWorldY` is stale between `CarveWaterFeatures` and `ApplyCityPads`.** In that window read
   `Artifacts.CityPads[i].TargetHeightWorldY` or sample `IWorldTerrainQuery` instead. Details in §5.
6. `RaiseFloodedPads`, the pad-core carve exclusion and the pad protection mask are all **load-bearing now**
   (the pads you are about to place depend on them). Do not retire them.
7. **The `CarveWaterFeatures` blocker at any quota ≤ 13 is fixed** — it was a cross-feature ordering defect
   (an earlier feature's bank raise filled in bed a later feature's dig had cut), not a quota or pad problem.
   Raises are now deferred until every dig in the pass has run. `CarveWaterFeatures` converges clean and
   `Verify City Pad Placement (Large / seed 1)` reports **PASS, 29 checks, 0 failures** — see §8a. One
   *different* failure shape is still open and documented there; do not confuse the two.

---

## 2. What was wrong with the lakes (fixed)

Three defects stacked up; all were found from measurements on the built world, not by inspection.

| # | Defect | Where | Fix |
|---|---|---|---|
| 1 | End fit stopped where the **axis** met the water, not where the ground was higher **across the full ribbon width** | `InlandWaterFootprintPlan.Lake.cs` → `TryResolveBasinEnd` / `IsEndSealed` | End walk now tests two bands *in front of* the cut, 5 lateral samples each, and extends the spline until they are at/above the lake level |
| 2 | The **degenerate control disc** (`ApplySegment(p, p)`) excavated a full disc around *every* control, including the two end controls, where the outward half is outside the ribbon | `HydrologyInlandCarver.cs` → `ApplyFeatureGeometry` / `ApplySegment` | End discs are clipped to the feature's own span (`clipStart`/`clipEnd`); the dig keeps one cell of margin so the end control's bilinear bed-clearance kernel stays dug, and those margin-only cells are kept out of the interior-bed mask |
| 3 | The raise closure covered only a 64 m disc around the **end point**, and the wet-bed veto blocked the rest | `HydrologyInlandCarver.cs` → `ResolveOutsideWaterMeters`, `ApplyCell` | Closure distance is measured from the water's **edge** (`outside ≤ 64 m`), so it closes across the whole end face; the bed veto now only applies inside the footprint |

Plus a last-word pass, `InlandWaterFootprintPlan.SealLakeEnds` (new file
`InlandWaterFootprintPlan.EndSeal.cs`), called at the end of `CarveWaterFeatures` and **again after**
`StampCoresWithBlend` (a pad ~330 m from a lake end was re-shaping ground the seal had just lifted).
It only lifts, only touches cells outside the ribbon, and reaches one field cell behind the cut so the
baked bilinear surface meets the water at the cut itself.

### Measured (seed 1, `TryRunHydrologyWaterVerifySync(1, 1589847769, …)`, `ok=True`)

| lake | half-width | length | end-perimeter min (ground − water), 17 samples × 5 distances |
|---|---|---|---|
| `Lake_16866478259999836511` | 246.0 | 1580.0 | **+1.02 m** |
| `Lake_13308609463662049896` | 246.0 | 1894.4 | **+1.01 m** |
| `Lake_12095447794966502208` | 246.0 | 2445.8 | **+0.98 m** |

Before: −4.0 to −6.7 m (water standing proud of a flat 4 m shelf = `surface − MinLakeBedDepthBelowSea`).

---

## 3. The city-pad raise (this is the part that matters for you)

`RaiseFloodedPads` (in `CarveWaterFeaturesStage`) always *looked* like it worked, but the plateau never
moved, because the core stamp re-derives the pad height from the terrain it is standing on:

```
CityPadCoreUtility.ResolveCoreHeight:  pad.TargetHeightWorldY = Mathf.Max(samples[median], minPadY);
CityPadCoreUtility.WritePlateau:       field.WorldHeights[...]  = pad.TargetHeightWorldY;
```

So any raise was written straight back to the old level. Measured on the built world, all five
water-adjacent pads still read their pre-raise heights; the worst sat **36 m under the lake beside it**.

Fix: the stamp now floors each pad at **the water surface within its prune bounds + clearance**:

- `HydrologyProfile.CityPadWaterClearanceMeters` — new serialized field, **5 m** (asset value set explicitly).
  Deliberately larger than the 1 m `InlandWaterBankFreeboardMeters`: a whole district, its blend and its
  approaches sit on this, and the water's own mesh extends past the waterline.
- `CityPadCoreUtility.MaxWaterSurfaceWorldY(field, plan, pad)` — new public helper (shared with the stage,
  so the raise and the floor cannot disagree about where the water is).
- `StampCores(..., float padWaterClearanceMeters = 0f)` / `StampCoresWithBlend(..., same)` — optional param,
  so the other three call sites keep their exact previous behaviour.

### Measured after the fix

| pad | before | after | water | clearance |
|---|---|---|---|---|
| (5214, 8114) | 53.78 | **94.99** | 90.01 (lake) | **+4.98** |
| (3787, 8506) | 90.01 | **94.99** | 90.01 | **+4.98** |
| (3139, 4738) | 88.93 | **93.96** | 88.93 | **+5.03** |
| (1144, 9103) | 48.50 | **53.48** | 48.50 | **+4.98** |
| (7919, 10103) | 3.87 | **4.99** | 0.00 (sea) | **+4.99** |

Worst clearance **+4.98 m** — the water passes under every one of them.

---

## 4. Invariants to preserve

- **A lake is a level plane.** `Feature.SurfaceWorldY` is the spill level; the terrain is shaped to meet it.
  Never "fix" a lake by lowering its surface — `EnforceDownhillHeights`, `MeasureUphillOvershoots` and
  `RepairUphillOvershoots` are deliberately lakes-exempt for this reason.
- **One uniform lake half-width** (`LakeIdealHalfWidthMeters`). Per-control lake width fitting is off:
  `ApplyMeasuredSpan` (Fit.cs), `AdoptEdgeMismatchWidths` (Adopt.cs), `RepairDriftedWidths` (RibbonDrift.cs)
  and `ExtendForRecarve` (Fit.cs) are all rivers-only. Re-enabling any of them re-creates the
  "361 m → 3.3 m collapse" or the "246 → 310 width outlier".
- **`ValidateRibbonSampleEdges` early-returns for lakes.** It used to re-fit the width against a measured
  waterline that the concealed end has not got, collapsing the ribbon.
- **The pad plateau is never below the water beside it.** Any new path that writes pad heights must respect
  the floor in `StampCores` (see §6 item 1).
- Gates must not measure things the carve was forbidden to touch (pad-excluded cells, above
  `CarveCeilingWorldY`) — see the bilinear-kernel check in `InlandWaterFootprintPlan.Validate.cs`.
- **A raise never fills in dug bed, and all digs precede all raises in a carve pass.** `HydrologyInlandCarver`
  runs a feature's dig sweep and then its raise sweep against the pass-wide `InteriorBedMask`, and the raise
  vetoes unconditionally on that mask. Do not reintroduce per-feature "dig then raise" pairing (§8a), and do
  not re-scope that veto to `outsideWaterMeters <= 0` — that scope is exactly what let a river's bank lift a
  lake's own bed a metre above the lake's surface. Digging is monotone and raising is monotone, which is what
  makes the deferred order well-defined; a raise that also dug would not be.

---

## 5. Stage order facts you will need

Registry order (abridged, from `WorldBuildStageRegistry`):

```
GenerateBaseLandforms → ReserveCityPads → ErodeLandforms → SolveHydrology → CarveWaterFeatures
  → ClassifyBiomesAndBuildability → BuildOceanSurfaces → BuildWaterSurfaces
  → SelectCitySitesAndLandmarks → PlanInterCityHighways → ApplyCityPads
  → GenerateNamedAreas → GenerateCityFootpaths → GenerateDistrictLots → PaintNaturalSurfaces
  → PlanRoadsAndHighways → RefineRoadsAgainstTerrain → ResolveWaterCrossings → ResolveMountainTunnels
  → StampInfrastructureTerrain → BuildEasyRoadsMeshes → SyncInfrastructureSurfaces → …
```

- `ReserveCityPads` sets `site.PadHeightWorldY = pad.TargetHeightWorldY` — **before** the water carve.
- `CarveWaterFeatures` then raises `pad.TargetHeightWorldY` (to water + 5 m) and stamps the cores.
- Therefore **`site.PadHeightWorldY` is stale for the whole `PlanInterCityHighways` window.**
  `PlanInterCityHighways` is safe today because `InterCityHighwayPlanner.AssignHighwayEntry` samples the
  terrain query (`SampleLandformHeight`), and `HighwayCorridorTerrainBake.CollectCorridorBakeBounds` only
  reads bounds. Anything *new* that reads `site.PadHeightWorldY` there will be up to ~5 m low
  (41 m for the flooded pad) — use `Artifacts.CityPads[i].TargetHeightWorldY` or the terrain query.
- `ApplyCityPads` refreshes `site.PadHeightWorldY` and `site.HighwayEntryHeightWorldY`, and re-stamps cores;
  everything downstream (`PaintNaturalSurfaces`, `ResolveMountainTunnels` → `HighwayCorridorTerrainBake.CarveAndBake`,
  `MountainTunnelScanner.MouthRefine`) reads the fresh value afterwards.

---

## 6. Recommended next steps / known gaps

1. ~~**Pass the clearance at the other stamp site.**~~ **Done.** `ApplyCityPadsStage` now passes
   `context.Profile.Hydrology.CityPadWaterClearanceMeters` to `StampCoresWithBlend`, so the invariant is
   enforced rather than accidental. Measured on the Large/seed-1 verification build: all five
   water-adjacent pads clear their water by exactly **5.00 m**.
2. **Check the raised pads visually and their approaches.** Five pads moved up (one by 41 m). Approaches,
   footpaths and lots graded to the old height are expected to span the difference — that is by design in
   `RaiseFloodedPads`' doc comment, but it is exactly the seam you are about to work in.
3. **One lake end still shows −36 m on the SIDE perimeter** at lake `Lake_12095447794966502208` end A.
   That is where `River_9624064397226516888` leaves the lake — a river channel is legitimately below the
   level, so this may be correct. End cuts are sealed; sides come from the concealed band. Worth a look
   before treating it as a bug.
4. **Dead lake machinery still on disk** (inert, safe, but confusing): `DipLakesUnderHighGround` and its
   helpers in `InlandWaterFootprintPlan.WaterlineFit.cs`, `WidenLakesToWaterline` (no longer called from
   `HydrologyCarver`), `HydrologyCarver.LakeDipBelowGroundMeters`, and the now-moot lake exemptions in
   `RibbonRepair.cs`. Delete when convenient; do not reintroduce them.
5. **`LakeSpanOvershootMeters = 1f`** (`CarveWaterFeaturesStage`) is the +1 m past the terrain waterline.
   Changing it moves every lake end; re-run the perimeter probe if you do.
6. **`RaiseClosureReachMeters = 64f`** (`HydrologyInlandCarver`) and
   `LakeEndSealReachMeters = 64f` (`InlandWaterFootprintPlan.EndSeal.cs`) are the lip widths that contain
   the water at the ends. Keep them equal unless you re-measure.
7. `Temp_UnityMcpCall.ps1` (a temporary HTTP fallback for the MCP bridge) has been deleted — the
   `mcp__unity__*` tools are registered again.

---

## 7. City pads no longer land under the wrong city (fixed)

### The defect

Measured on the built world (Large, seed 1, region seed 1589847769, 22 cities), every site was paired with
its pad **by array position** — `sites[i] ↔ pads[i]` — in three places. That is only valid while the pad
list stays exactly parallel to the site list, and it does not:

1. **`BuildCityCorePads` skips sites while still appending pads.** A site is dropped when the arterial
   bounds cannot be resolved, or when its plateau overlaps the hydrology setback *after* the water carve.
   Re-deriving the pad list against the built artifacts produced **19 pads for 22 sites** (three sites had
   water inside `plateau + CityWaterSetbackMeters (64 m)`). One drop shifts every later pair.
2. **A city was relocated after its pad was carved.** Traced step by step on the built world:
   ```
   before ImproveHighwayConnectivity:        worstDrift=43.6m (site 11)
   after  ImproveHighwayConnectivity:        worstDrift=599.5m (site 3)   ← the move
   after  ApplyCitySitePlan:                 worstDrift=599.5m
   after  FinalizeRegionSitesForWorldBuild:  worstDrift=599.5m
   ```
   `WorldSitePlanner.ImproveHighwayConnectivity` rerolls a city when an MST highway edge will not path,
   and it runs **after** `ReserveCityPads` — so it moved a site 600 m off the flat that erosion had frozen
   and hydrology had solved around. The city content then generated at the new position, which is the
   visible symptom: the pad is right and the city is beside it. (`ApplyCitySitePlan` /
   `FinalizeRegionSitesForWorldBuild` were innocent — neither moves a site.)
3. **Positional site↔pad pairing.** `sites[i] ↔ pads[i]` in three places, and `BuildCityCorePads` skips
   sites while still appending pads (19 pads for 22 sites when re-derived), so one drop shifts every pair
   after it.

### The fix

The rule: **a pad is carved terrain, so the city goes where the carve is — nothing moves the city off it.**

1. **The relocation is gone, not compensated for.** `ImproveHighwayConnectivity` now takes
   `ReservedPads` and **refuses to reroll a city that owns a carved pad**; the unroutable edge stays
   unroutable and is reported as a diagnostic (`highway_edge_locked`). The road network adapts to the
   terrain, never the other way round. A city with no pad yet (pre-reservation callers) still rerolls
   freely.
   <br>There is deliberately **no site re-pinning anywhere**. An earlier attempt pinned each site onto its
   carved pad centre in `ApplyCityPads`; that was double work that hid the real move instead of preventing
   it, and it is removed. `CarryReservedPadForward` carries the carved plateau and height forward and stops
   there.
2. **`ApplyCityPads` gates the invariant.** `CityPadCoreUtility.MeasureReservedPadDrift` +
   `MaxSitePadDriftMeters (64 m)` fail the stage if any city is more than the reservation-time arterial
   residual off its own pad, so if a future stage starts relocating cities again the build fails loudly
   instead of hiding it.
3. **The city content is built from the live region HUB, not from the plan.** `ApplyCitySitePlan` builds the
   session region through `WorldSitePlanCityRegionAdapter.BuildHubSite`, which **copies** each site — so any
   stage that does move a site would leave the hub behind and generate the city in the old place.
   `CityPrefabRoadNetworkBuilder.SyncRegionSiteCentresFromPlan(plan)` re-points the hubs; it is a no-op
   today (kept as the guard for the next stage that repositions a site). This cost a full debugging cycle:
   the pad was correct, the plan was correct, and the **hub** was stale.

- `CityFlattenPad` carries **`SiteIndex` + `SiteStableId`**; every pad-creation site binds them
  (`CityPadCoreUtility.BuildCityCorePads`, `HighwayCorridorTerrainBake.BuildPadAnchorsFromSites`,
  `ResolveMountainTunnelsStage.BuildPadScratch`, `PaintNaturalSurfacesStage.StampCoastalQuaySurfaces`).
- **`CityPadLookup`** (new) is the only way to pair a site with a pad: stable id, then the pad's own
  `SiteIndex`, then a nearest-centre fallback. `CityPadLookup.NoSiteIndex == -1` marks a synthetic pad.
- **`CityPadSiteSync`** (new) replaces both positional `SyncSitePadHeights` loops and returns
  `paired / missing / orphan` counts.
- **`ApplyCityPads` reconciling keeps the carve** (`ReconcilePadsWithSites`): a reserved pad's plateau and
  centre are carried forward **verbatim**. Nothing is re-derived from the site centre when a carved pad
  exists — re-deriving let the pad slide off its own flat. A site with no carved core (a partial run, or a
  core the reserve stage rejected) still goes through the normal arterial derivation *and* the post-carve
  hydrology setback.
- The stage **fails loudly** if any city is left without a pad, instead of silently shifting the rest.
- `ApplyCityPads:diag` prints `siteOffset=`, `plateauOffset=` (both bounded by the arterial residual) and
  `cityOverhang=` per pad; `[SelectCitySites:drift]` traces the residual across `ImproveHighwayConnectivity`,
  `ApplyCitySitePlan` and `FinalizeRegionSitesForWorldBuild` so a re-introduced relocation is obvious.

### Verified (Large / seed 1 / FullFidelity, Reset → Apply City Pads)

`Tools → World → Verify City Pad Placement (Large / seed 1)` (`CityPadFixVerifyRunner`). Every row below is a
hard assertion — a non-zero failure count fails the run:

| check | result |
|---|---|
| cities ↔ pads paired by identity | **22/22**, `unpaired=0`, `orphaned=0` |
| city site vs its pad centre | worst **43.6 m**, and **identical before/after every stage** — nothing moves |
| pad centre vs its own plateau centre | **worst 0.00 m** — the pad never leaves its carve |
| live region hub vs its pad centre | worst **43.6 m**, `offPad=0` — the content builds on the flat |
| **ground flatness across each city footprint** | **worst spread 0.01 m**, `tilted=0` — all 22 cities stand on carved flat |
| ground under every city vs the water it stands in | **worst margin 5.00 m**, `belowClearance=0`, `submerged=0` — every city on dry land |
| water-adjacent pads clearing their water | **5/5 at exactly 5.00 m** |
| pad height vs baked landform field | **0 mismatches**, worst delta **0.00 m** |
| core repair idempotence (re-run moves nothing) | **0 cells**, `worstDelta=0.0000 m` |

The 43.6 m residual is the arterial-ring asymmetry from reservation time, not drift: the plateau is the
arterial ring's rect, whose centre is offset from the city centre because the ring clamps asymmetrically
(0–44 m against pads 262–1485 m across, ~3 % of a pad). It is a **constant**, which is exactly what the
before/after trace proves.

### `ApplyCityPads` is not redundant — but half of it was

Confirmed by measurement, because the question is fair: `ReserveCityPads` already defines the pads, so what
is `ApplyCityPads` for? Four stages run in between and all four reshape the terrain — `ErodeLandforms` →
`SolveHydrology` → `CarveWaterFeatures` → `PlanInterCityHighways` — so what the reserve stamp wrote does not
survive. Re-running the *full* stamp against the live field moved **162 587 of 564 001 cells (29 %) by up to
42 m** — the reservation state is gone. So re-flattening is real work, and the stage is the hard prerequisite
of the whole Layout → Surfaces → Roads chain.

What *was* redundant is that both call sites used `StampCoresWithBlend`, which is **not idempotent**:
`WriteNoisyPlateauSlopes` re-seeds its escarpment noise every call and `RelaxPadEdges` re-runs thermal
relaxation, so a second call on an unchanged field moved **151 341 cells by up to 32.1 m**. The apron was
being re-noised and re-relaxed twice for pads whose shape was already decided.

Fixed by splitting the two responsibilities:

| entry point | use | behaviour |
|---|---|---|
| `CityPadCoreUtility.StampCoresWithBlend` | `ReserveCityPads` — **defines** a pad | plateau + noisy escarpment + talus + edge relax. Not idempotent by design. |
| `CityPadCoreUtility.StampCoresWithBlendRepaired` | `ApplyCityPads` — **repairs** an existing pad | plateau at its current target height incl. the water floor. No re-noise, no re-relax. |

Measured effect on the verification build:

```
coreReassert  1484ms  →  7ms          (no longer rewriting the apron)
coreRepairIdempotence: cellsChanged=0 worstDelta=0.0000m   ← asserted by the verifier
padFlatness:  worstSpread 0.01–0.29m, tilted=0
```

The verifier now **asserts** idempotence (`VerifyCoreRepairIsIdempotent`), so a future change that routes the
full blend back into `ApplyCityPads` fails the run instead of silently re-noising the world.

### Pads are now sized to the city, not to the arterial ring (fixed)

The plateau used to be the **arterial ring** (`TryResolveArterialPadBounds` → inner ring bounds) while
`WorldCitySite.HalfWidthMeters/HalfDepthMeters` described the **city area**
(`GetTerrainFlattenBounds` → outer rect). The ring is a street-layout feature — the loop road inside the city
— and is deliberately smaller, so the outer city stood on unflattened ground: **239 m** short for a
metropolis, **26 m** for a small town (a consistent ~1.32× ratio at every size).

Fixed: `CityPadCoreUtility.TryResolveCityPadPlateau` (used by `BuildCityCorePads`) resolves the pad from the
city's full footprint plus the flat margin, via the new
`CityRegionSiteLayoutUtility.TryResolveCityFootprintBounds`.

**Highway anchors deliberately still use the ring** — `TryResolveCorePlateau` /
`TryResolveArterialCorePlateau` keep their exact previous behaviour, so a highway still terminates at the
ring edge rather than out on the footprint. Two existing tests pin that contract
(`CityPadCoreFreezeTests.TryResolveCorePlateau_UsesArterialFractionPlusMargin`,
`InterCityHighwayPlannerTests.ResolveSiteAnchor_UsesPlateauNotFullHalfWidth` — the latter asserts the anchor
is *inside* `HalfWidthMeters`); they caught a first attempt that leaked the footprint into the shared helper.

Measured effect:

```
worstOverhang      239m  →  0m     (pad now equals the city footprint)
worstOffset/site   43.6m →  0m     (pad centre is the site centre, so nothing is offset)
worstHubToPad      43.6m →  0.0m
waterAdjacentPads     5  →  6      (the larger pads now reach water in one more place)
```

**Blast radius to expect:** the pad is also the erosion-freeze mask and the hydrology exclusion, so the
world's rivers/lakes shift when this changes. That is intended — the city now reserves the ground it
actually occupies — but it means this change alters world topology, not just pads. Re-measure the lake
perimeter (§8) if you care about the waterline, and note the 5 waterfront pads became 6.


---

## 8. How to re-run and verify (this is the whole loop)

**Build:** Unity 6.3 (`6000.3.10f1`), scene `Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity`,
map tier **Large**, world seed **1**, fixed region seed **1589847769**.

**Large tier quota is now 1 metropolis / 2 cities / 10 settlements (13 sites total)**, down from
2 / 5 / 13-18 (22 sites). Value lives in the profile, not code:
`Assets/02_Shared/ScriptableObjects/World/Profiles/WorldMapSizeSettings.asset`
(`largeMetropolisCount`, `largeCityCount`, `largeSettlementMin/MaxCount`) — the C# fields in
`WorldMapSizeSettings.cs` are only defaults for a *new* profile instance, so changing only the code will not
change an existing world.

> **BLOCKER — RESOLVED (was: lake bed left standing proud of the water at any quota ≤ 13, seed 1/Large).**
> The pipeline used to fail at `CarveWaterFeatures`:
> ```
> Inland water footprint failed after 4 bounded repair pass(es): 1 footprint issue(s);
> lake 11237859066800968921 point 0 BedClearance measured 1.32m limit 4.00m
>   at (855.1, 8312.4) role=Source, LakeConnection
> ```
> It was **not specific to the quota** (identical at 8 and at 13 sites) and **not a pad conflict** (every pad
> 1.5 km+ away). It was a **cross-feature ordering defect in the carve**, and the fix is in §8a below.
>
> The measured kernel was, and the per-cell decision dump now printed by the gate made it explicit:
> ```
> sample=(855.1,8312.4) surface=40.82 bedPlane=36.82  bedHW=150.0
> kernel=K(115,581) y=41.82 UNDUG · K(116,581) 36.82 · K(115,582) 36.82 · K(116,582) 36.82
> ```
> Both `K(115,581)` and its western neighbour sat on a repeated **41.82 = surface 40.82 + freeboard 1.00**
> plateau — a raise-closure value, not a natural height. The gate's skips were right not to fire: the cell is
> neither carve-excluded nor above the ceiling.
>
> Two earlier fixes were attempted and both missed, and it is worth knowing why they missed:
> 1. Routing lake segments through the control-span clip instead of the per-segment clamp — **reverted**, no effect.
> 2. Restoring the bilinear-kernel gate check (`IsBilinearKernelUncarvable` / `IsCellUncarvable`). **Kept** — it
>    genuinely belongs there (§4) and is not the cause of this failure.
>
> ### §8a. The actual cause, and the fix
>
> `HydrologyInlandCarver.ApplyFeature` ran **dig then raise per feature**, inside the loop over features. So an
> **earlier** feature's bank raise ran before a **later** feature's dig. On the built world
> `river 12477357174641768620` (feature 0) ran before `lake 11237859066800968921` (feature 1), and the two
> share ground at the failing sample:
>
> ```
> river: dig   → cell to min(41.82, 44.79) = 41.82   (its own bed floor IS 44.79)
> river: raise → cell to 44.79
> lake : dig   → cell to 36.82
> ```
> …but a neighbouring cell the lake also needed was left at the river's raise level, a metre **above the lake's
> own 40.82 surface**. Two separate mechanisms were blocking the repair:
>
> 1. **The raise re-filled a bed the dig had already cut.** The only bed veto was `context.BedMask` — the
>    *feature's own* record — and it was scoped to `outsideWaterMeters <= 0`. A raise applying to a cell
>    *outside* its own ribbon edge could therefore lift a bed some other feature had put below the surface,
>    and because a raise is applied with `Mathf.Max` it wins outright over the dig.
> 2. **The two halves were order-dependent.** There was no cross-feature record for a raise to consult at all.
>
> The fix, in `HydrologyInlandCarver.cs`:
> - **`CarveContext.InteriorBedMask` is now the raise's bed authority, unconditionally.** A cell the dig took to
>   the interior bed's hard floor is bed *whoever dug it*, so nothing may raise it back above the surface —
>   inside the ribbon or out. The `outsideWaterMeters <= 0` scope is gone; that scope is what let the fill-in
>   happen. The end-disc cells that must stay raisable are already kept out of this mask by the dig
>   (`endKernelOnly` in `ApplyCell`), so the end seal is unaffected.
> - **Raises are deferred until every dig in the pass has run.** `ApplyFeature` now dig-sweeps and
>   raise-sweeps a feature against one pass-wide bed mask, so the result no longer depends on feature order.
>   (`ApplyWithProbe` allocates the mask too, so a probe reproduces production behaviour.)
>
> Verified: `CarveWaterFeatures` converges clean in isolation, and the full
> `Tools → World → Verify City Pad Placement (Large / seed 1)` run reaches the end and reports
> **PASS, 29 checks, 0 failures** (two consecutive settled runs).
>
> **A third failure class is still open, and it is *not* this defect.** One interleaved run reached the same
> stage with **11 issues**, all of the same shape — an entire 4×4 lake-bed window at exactly
> `surface + freeboard` (`92.11` against `surface 91.11`, `targetY 87.11`, `bedR 150.0`) rather than at the bed
> floor, e.g. `lake 7147181901520284611 point 1` at (3860.0, 4646.0). That is "a whole block of bed raised",
> not "one cell skipped", and it did **not** reproduce in the following two runs. Treat it as a separate,
> probably latch-related lead: the interesting next measurement is whether those cells were dug at all in the
> final pass, using the per-cell dump in §8b.

### §8b. Diagnosing a residual bed-clearance failure (one run, no guessing)

Three permanent tools now exist, because this defect class cost a session to a reconstructed guess:

| tool | what it answers |
|---|---|
| `InlandWaterFootprintPlan.DiagLog = true` | the **gate's** view: for each failing sample, the bilinear kernel plus a ring of cells, each marked `ok` / `UNDUG` / `NODIG` / `FORBIDDEN`, with `d=`, `bedR=`, `shoreR=`, `y=`, `targetY=` |
| `CarveWaterFeaturesStage.ProbeUndugKernelCells` (automatic) | the **carver's** view: re-runs the real geometry record-only against the settled field and logs, per primitive, `distance`, `outside`, `digs`, `hard`, `raises`, `claims`, `WROTE`/`no-write`, `bedMask`, `intMask` and the **first guard that returned** (`veto=`) |
| `Zombera.Editor.WaterStageProbeRunner` | drives the pipeline to any stage at any tier/seed, so a hydrology question costs one stage run instead of a full Reset → Apply City Pads |

`ProbeUndugKernelCells` runs automatically when the carve fails and writes nothing, so it needs no arming; the
gate-side dump does (`DiagLog`). Both are off/allocation-free on a passing build.

Armed from an MCP `script-execute` body (reflection, because the runner is `internal`):

```csharp
System.Type t = null;
foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
{
    t = asm.GetType("Zombera.Editor.WaterStageProbeRunner", false);
    if (t != null) break;
}
var m = t.GetMethod("Run", System.Reflection.BindingFlags.Static |
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
System.Action<Zombera.World.CityPipeline.WorldBuilder.WorldBuilderService, string> inspect =
    (svc, err) => Debug.Log("[PROBE] " + (err ?? "CARVE PASSED"));
m.Invoke(null, new object[] {
    Zombera.World.CityPipeline.WorldBuilder.WorldBuildStageId.CarveWaterFeatures,
    Zombera.Core.WorldMapSizeTier.Large, 1, "label", inspect });
```

For the gate dump as well, use `WaterStageProbeRunner.ScheduleDiagRun(...)` (sets `DiagLog` and starts the run
on the next editor tick) or `ScheduleCityPadVerification()` for the full §7 suite — a Roslyn body cannot convert
a lambda to `EditorApplication.CallbackFunction`, so the two-step arming lives in the runner.

**Do not probe mid-loop.** The carve mutates the field on every pass, so a probe inside the repair loop
describes a state the final validation never judged — measured, the same cell read `41.82` on one pass and
`36.82` on the next. `ProbeUndugKernelCells` is deliberately called once, after the loop.

Fastest path (MCP tool `script-execute`, body-only mode):

```csharp
string err = null;
var ok = Zombera.Editor.WorldBuilderHubPipelineRunner
    .TryRunHydrologyWaterVerifySync(1, 1589847769, out err, 1800f);   // Reset → BuildWaterSurfaces
Debug.Log("[RUN] ok=" + ok + " err=" + err);
```

**Guard long runs** (the plugin times the tool out at 10 s and retries up to 10×, re-running the tool
serially on the main thread — an unguarded 3 minute pipeline run becomes 10 runs). Put this at the TOP of
the body, and check *set*, not a magic value:

```csharp
const string Key = "MyProbe_v1";
if (UnityEditor.SessionState.GetString(Key, "") != "") { Debug.Log("[X] suppressed"); return; }
UnityEditor.SessionState.SetString(Key, "claimed");
```

**Read results from `%LOCALAPPDATA%\Unity\Editor\Editor.log`**, not `console-get-logs`: open with
`FileShare.ReadWrite`, and filter on your message prefixes only — every log line carries a stack trace, so
a plain `-match 'MyProbe'` returns hundreds of frames. `Terrain.SampleHeight` gives the *baked* world
height; read the plan through the scene's `WorldBuilderService`:
`service.Artifacts.Hydrology.WaterClass / SurfaceWorldY / Index(x,z)`, and pads through
`Artifacts.CityPads`.

**Probes used here** (re-create as needed):
- *Pad placement*: `Tools → World → Verify City Pad Placement (Large / seed 1)` runs Reset → Apply City
  Pads at Large/seed 1 **FullFidelity** and asserts pairing / concentricity / water clearance / height
  agreement, then saves the scene. The hub's `ApplyVerticalSliceTestConfiguration` forces Medium/seed 16,
  which is *not* the world these defects were measured on — the runner overrides the tier to Large/seed 1
  via `CityPipelineRunnerWindow.SetVerificationWorldConfig`. Note a FullFidelity run currently died once at
  `CarveWaterFeatures` on some seeds ("Inland water footprint failed after 4 bounded repair passes"); if
  that happens, re-run and it usually converges, or use the fast-iteration path for a topology-only check.
- *Lake perimeter*: for each Crest water spline, step 4–36 m past each end cut and ±half-width laterally;
  report `ground − surface`. Target: ≥ 0 everywhere (now ≈ +1 m).
- *Pad clearance*: for each pad, max `SurfaceWorldY` where `WaterClass != None` inside the prune bounds,
  vs `SampleHeight` at the pad centre. Target: ≥ `CityPadWaterClearanceMeters`.
- *Classification*: read `WaterClass` at the same points — 6 m past a cut must **not** be `Lake`.

Crest's water mesh does **not** render in an edit-mode screenshot, so visual confirmation needs play mode
(or the game view); the numbers above are ground-vs-level measurements, which is what the defect was.

---

## 9. Baseline state (so you can tell your regressions from mine)

- EditMode tests: **309 total / 293 passed / 16 failed** — unchanged by the §8a carve fix, and the same 16 as
  before it. The **16 failures are the same set** as the pre-change baseline of 300/284/16 — the 8 added tests
  (`CityPadSiteIdentityTests`) all pass. One of the
  16, `CityPadLandformFlattenerTests.Prune_UsesPlateauNotFullApron`, was *not* named in the previous
  baseline but is provably pre-existing: it fails identically in test logs from 18:57, i.e. before any of
  this work (verified by scanning `Editor.log` run history for the test name). The 16:
  `ControlModeArbitrationAndSuppressionTests`, `MovementTriggerPolicyTests`,
  `BiomeClassifierTests` (3), `CityPadContinuityCoastalTests` (2), `CityPadCoreFreezeTests`,
  `CityPadLandformFlattenerTests`, `CoastalSurfaceBlendUtilityTests`, `CrestInlandWaterStageTests`,
  `CrestRibbonRepairTests`, `CrestRibbonSamplerTests`, `InterCityHighwayPlannerTests`,
  `LakeCrestPlacementUtilityTests`, `OceanWaterBodyPlacementUtilityTests`.
  Note two of those are in your area (`CityPadCoreFreezeTests.StampCoresWithBlend_BuildsNoisyEscarpmentNotCliff`,
  `InterCityHighwayPlannerTests.Topology_MinLinkDistance_SkipsTooClosePairs`) — if you fix them, say so,
  because this baseline is how the next person detects a regression.
- **The world build is not fully deterministic run-to-run.** Measured at the same Large/seed 1 with the same
  code: `CarveWaterFeatures` alone converged clean, one full `Reset → Apply City Pads` run failed at the same
  stage with **11 footprint issues**, and two further runs reported **PASS, 29 checks, 0 failures**. So do not
  read a single failing run as a regression, and do not read a single passing run as proof either — check the
  failure *shape* (see §8a's third class) and re-run before concluding. Two verification runs must not overlap:
  `CityPadFixVerifyRunner` guards itself, so the second `MenuVerify` is a silent no-op and you will read the
  *first* run's result as if it were the second's. Wait for "PASS/FAIL" to settle before arming another.
- `World_Gen` is saved with the world built through **Apply City Pads** (Large, seed 1) from the
  verification run described in §7. It has *not* been run through the Layout/Surfaces/Roads/City stages, so
  those sections must be re-run before the scene is a complete world again.
- **Artifacts do not survive a domain reload.** `Artifacts.CityPads` / `Artifacts.Sites` are in-memory only,
  so any script edit (`assets-refresh` → recompile) clears them and an ad-hoc probe that reads them will
  see `Sites=null CityPads=null`. Re-run the pipeline (or the §7 verification) before probing.

## 10. Files touched

| file | change |
|---|---|
| `.../Hydrology/InlandWaterFootprintPlan.Lake.cs` | forward full-width end-seal fit; uniform width; per-end walk |
| `.../Hydrology/InlandWaterFootprintPlan.EndSeal.cs` | **new** — `SealLakeEnds` last-word end-cut seal |
| `.../Hydrology/InlandWaterFootprintPlan.Fit.cs` | `ExtendForRecarve` is rivers-only now |
| `.../Hydrology/HydrologyInlandCarver.cs` | **§8a fix** — raises deferred until every dig in the pass has run (`ApplyFeature` dig-sweeps then raise-sweeps against one pass-wide bed mask), and the raise vetoes on `InteriorBedMask` unconditionally so a bank can never fill in bed the dig put below the surface; also end-disc clipping, edge-relative raise closure, claim/interior-bed scoping |
| `.../Hydrology/InlandWaterCarveProbe.cs` | **new** — record-only per-cell listener: every primitive's `distance` / `outside` / `digs` / `hard` / `raises` / `claims` / `WROTE` / `bedMask` / `intMask` / `veto` (§8b) |
| `.../Hydrology/InlandWaterFootprintPlan.Validate.cs` | kernel-restore (`IsBilinearKernelUncarvable`); `DiagLog` per-cell dump (`DescribeKernelDigDecisions`, `ResolveKernelOrigin`) and the triage note on the reported issue |
| `.../Hydrology/InlandWaterFootprintReport.cs` | optional `Note` on an issue, rendered by `Describe()` |
| `.../Stages/CarveWaterFeaturesStage.cs` | `ProbeUndugKernelCells` — runs the carver probe once, after the repair loop has settled; seal calls, pad raise target uses the clearance |
| `Assets/Editor/CityPipeline/WaterStageProbeRunner.cs` | **new** — drives the pipeline to any stage/tier/seed and runs an inspector delegate when it settles (§8b); `ScheduleDiagRun` / `ScheduleCityPadVerification` |
| `.../Terrain/CityPadCoreUtility.cs` | `MaxWaterSurfaceWorldY`, per-pad water floor; pad identity binding; `reservedPads` overload; `ResolveReservedOffset` / `MeasureReservedPadDrift`; **`TryResolveCityPadPlateau` = city footprint** (pad) vs `TryResolveArterialCorePlateau` (highway anchor); **`StampCoresWithBlendRepaired`** (idempotent core repair) |
| `.../Roads/Scripts/CityRegionSiteLayoutUtility.cs` | **`TryResolveCityFootprintBounds`** — the city's full terrain footprint, what a pad is sized to |
| `.../Terrain/CityFlattenPad.cs` | **`SiteIndex` / `SiteStableId` identity + `HasSite`** |
| `.../Terrain/CityPadLookup.cs` | **new** — the only sanctioned site↔pad pairing |
| `.../Terrain/CityPadSiteSync.cs` | **new** — identity-based site↔pad height/entry/coastal sync |
| `.../Stages/ApplyCityPadsStage.cs` | `ReconcilePadsWithSites` (carry the carved plateau, never move the site), the drift **gate**, clearance at the stamp, identity sync, hard failure on an unpadded city, richer diag |
| `.../Roads/Scripts/CityPrefabRoadNetworkBuilder.TileSnap.cs` | **`SyncRegionSiteCentresFromPlan`** — the city content is built from the region hub, so the hub must follow any site that moves |
| `.../Sites/WorldSitePlanner.cs` + `.Args.cs` | **`ImproveHighwayConnectivity` refuses to reroll a city that owns a carved pad** (`ReservedPads` / `highway_edge_locked`) |
| `.../Stages/SelectCitySitesAndLandmarksStage.cs` | `[SelectCitySites:drift]` trace around the connectivity / plan / finalize steps |
| `.../Stages/ReserveCityPadsStage.cs` | positional sync removed → `CityPadSiteSync` + warning when pairing is unclean |
| `.../Terrain/HighwayCorridorTerrainBake.cs`, `.../Stages/ResolveMountainTunnelsStage.cs`, `.../Stages/PaintNaturalSurfacesStage.cs` | synthetic pad anchors now carry site identity |
| `Assets/Tests/Editor/WorldBuilder/CityPadSiteIdentityTests.cs` | **new** — 8 tests locking the identity/concentricity contract |
| `Assets/Editor/CityPipeline/CityPadFixVerifyRunner.cs` | **new** — `Tools → World → Verify City Pad Placement (Large / seed 1)` |
| `Assets/Editor/CityPipeline/CityPipelineRunnerWindow.HubSupport.cs` | `SetVerificationWorldConfig` (Large/seed 1 override) |
| `.../Profiles/WorldMapSizeSettings.cs` + `Assets/02_Shared/.../WorldMapSizeSettings.asset` | **Large quota 1 metropolis / 2 cities / 5 settlements** (was 2 / 5 / 13-18) — the asset is what a build reads |
| `.../Profiles/HydrologyProfile.cs` + `Assets/02_Shared/.../HydrologyProfile.asset` | `cityPadWaterClearanceMeters = 5` |
