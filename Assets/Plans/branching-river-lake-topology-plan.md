# Branching River and Connected Lake Plan

**Status:** Proposed  
**Scope:** WorldBuilder hydrology topology, carve/footprint continuity, and Crest presentation  
**Pipeline owner:** `SolveHydrology` and its Hydrology collaborators  
**Supersedes:** `crest-reference-river-setup-plan.md` for branching/lake execution order; that plan remains a presentation reference  
**Depends on / incorporates:** `hydrology-river-flow-simplification-plan.md` identity, footprint, width, settings, and verification invariants

## 1. Outcome

Generate deterministic dendritic river systems instead of a main stem with a single layer of disconnected tributaries. A finished system should be able to contain:

- an ocean-bound main stem;
- tributaries that join the stem;
- tributaries that join other tributaries;
- multiple river inlets that terminate at a lake;
- zero or one deterministic outlet leaving a lake and continuing downstream;
- occasional terminal connected lakes when the terrain and profile allow them;
- coherent widths, carving, and Crest splines across every confluence and lake boundary.

In this plan, **branching** means upstream tributaries converging into a downstream river tree. Deltas or distributaries that split into multiple downstream channels are a separate feature because the current D8 drainage model provides one downstream receiver per cell.

No new WorldBuilder stage is required. Preserve this registry-owned hard-prerequisite chain (other independent registry stages may execute between these stages):

`ReserveCityPads -> ErodeLandforms -> SolveHydrology -> CarveWaterFeatures -> BuildOceanSurfaces -> BuildWaterSurfaces`

`ResolveWaterCrossings` continues to consume the settled `HydrologyPlan` later in the pipeline.

## 2. Evidence from the current build

The live `World_Gen` scene and shipped profiles establish the baseline:

- 12 logical rivers: 4 main stems and 8 tributaries.
- About 19 km of planned centerline; the longest river is about 2.14 km on a 12 km map.
- `WaterBodies` contains 15 flat `River_<id>` roots and 1 lake root, with no logical-river grouping.
- Only the first footprint run for a split logical river is rendered. Derived run IDs are not looked up by `CrestRiverSplineBuilder`.
- Rendered wet width collapses from the authored 40-60 m range to roughly 4-20 m, while the excavated trench can be about 168 m wide.
- `RiverNetworkBuilder` only discovers side donors from main stems. Accepted tributaries are not searched for more donors, so branch depth cannot exceed one.
- The final river build can identify a lake as a source, but does not assign `JoinLakeStableId`; river inlets cannot terminate at lake graph nodes correctly.
- All selected lakes use the same 246 m target half-width. Basin shape does not currently determine the visible lake width.
- The shipped `maxRiverLandElevationAboveSeaMeters = 250` terminates traces near 246-249 m even though much of the land is higher.
- About 80.6% of measured centerline crosses pad-protected ground; changing the existing protected-cell penalty alone has not materially rerouted the already-resolved D8 receiver tree.
- The current total visible-river budget is small enough to hide most of a recursive network even after the algorithm is fixed.

These are coupled but distinct defects. The topology must be corrected in the hydrology solve, while footprint/carve and Crest work must ensure the solved graph is actually visible.

## 3. Topology contract

Treat `HydrologyPlan` as the shared graph contract for carving, crossings, footprints, validation, and water rendering.

### 3.1 River reach rules

- A river system is a directed, acyclic reach graph draining to an ocean mouth or a deliberately seeded terminal lake.
- A reach has one immutable stable ID and belongs to one `RiverSystemStableId`.
- Every reach has exactly one downstream target: an immediate receiving reach in `ParentRiverStableId`, a receiving lake in `JoinLakeStableId`, or the terminal ocean mouth. Parent and join-lake targets are mutually exclusive.
- Parent IDs refer to the reach receiving the child at its confluence, not always to the main stem.
- A child endpoint and its parent confluence use the same unsmoothed anchor position.
- Reaches may overlap only at their declared confluence endpoint or lake boundary endpoint.
- Flow, depth, and width are monotonic toward the receiving downstream reach, within a small documented junction tolerance.
- Stable IDs derive from deterministic topology anchors such as system ID, source cell, and confluence cell, never acceptance-list order.
- `RiverKind` and root validation must represent trunks split by lake nodes. Choose and document either a new reach role, relaxed main-stem semantics, or a separately derived main-channel flag; do not require every upstream main-channel segment to own an ocean mouth.

### 3.2 Lake node rules

- A retained lake is a first-class graph node, not merely a mask that stops tracing.
- A river that terminates at a lake sets `JoinLakeStableId`.
- A river beginning at a lake outlet sets `SourceLakeStableId`.
- A lake may receive multiple inlets but has at most one selected outlet in the current single-flow model.
- A lake may be terminal when the profile permits endorheic/terminal water bodies.
- Lake boundary endpoints are pinned after smoothing so carving and Crest do not create gaps.
- After filtering, every lake link is revalidated and orphaned descendants are pruned transitively.

### 3.3 Physical representation rules

- A logical reach may produce several physical footprint runs when protected terrain interrupts carving.
- Soft footprint splitting never deletes or shortens logical topology. A hard whole-reach rejection, such as a forbidden pad-core crossing, must remove that reach and transitively prune its descendants.
- Every valid footprint run is carved and rendered exactly once.
- Footprint-resolved wet width is the single physical width authority shared by carving and Crest.
- Waterline fitting may refine geometry but may not silently shrink an ordinary river control below the resolved profile minimum.

## 4. Implementation phases

### Phase 0 - Capture the failure and make it measurable

**Primary areas:** hydrology diagnostics, `WorldProbeCatalog`, existing hydrology EditMode tests.

1. Extend the bounded river diagnostic artifact to report:
   - systems, logical reaches, footprint runs, and rendered splines;
   - maximum branch depth and stream order;
   - parent/confluence IDs and lake source/join IDs;
   - accepted and rejected candidates by length, flow, depth, and budget;
   - whether global or per-system budgets bound the result;
   - planned, carved, and rendered centerline coverage;
   - minimum/mean/maximum wet width and freeboard failures;
   - connected, terminal, inlet-bearing, and outlet-bearing lake counts;
   - duplicate/stale generated roots.
2. Convert the known one-level network, missing-run, width-collapse, and incomplete lake-link cases into failing focused tests.
3. Record the current production-seed artifact as a comparison baseline. Do not make its exact random layout a golden fixture.

**Exit gate:** tests demonstrate the missing second-order branch, omitted split run, sub-minimum width, and missing inlet-to-lake link before implementation begins.

### Phase 1 - Restore coherent wet width and carve continuity

**Primary areas:** `InlandWaterFootprintPlan.Fit.cs`, footprint width resolution, inland-water carve cross-section code.

1. Stop `ApplyMeasuredSpan` from adopting a wet half-width below the resolved profile minimum for an ordinary river control.
2. Keep an explicit exception path for constrained endpoints, confluences, and lake boundaries; emit a diagnostic instead of silently collapsing width.
3. Make the resolved footprint width feed both the carve cross-section and Crest ribbon.
4. Preserve the raster bed-radius floor, but treat it as raster safety rather than the width authority.
5. Verify the restored wet edge lies inside the bank-raise region and satisfies freeboard.
6. Reconcile duplicate bed-depth authorities only if diagnostics still show disagreement after width is corrected.

**Exit gate:** no ordinary control is below configured minimum width; no exposed spline edge or freeboard failure remains; the visible water no longer appears as a hairline inside an oversized trench.

### Phase 2 - Build a recursive deterministic river tree

**Primary areas:** `RiverNetworkBuilder`, `HydrologyProfile`, topology validator.

1. Keep the existing ocean outlet selection and build all selected trunks before spending budget on branches.
2. Replace one-level tributary attachment with a bounded deterministic frontier:
   - collect unused side donors along every accepted reach;
   - rank candidates by deterministic flow, viable length, and cell-index tie breakers;
   - accept a candidate only after whole-branch validation;
   - assign the receiving reach as its immediate parent;
   - claim its cells, then discover donors along that new reach;
   - continue until the frontier is empty or a hard budget is reached.
3. Retain pad avoidance, minimum flow fraction, minimum length, protected-cell rules, and the all-trunks-before-branches guarantee.
4. Separate logical budgets clearly:
   - maximum river systems/trunks;
   - maximum reaches globally;
   - maximum tributaries per system;
   - optional maximum branch depth.
   Compute stream order as a diagnostic; it is not interchangeable with branch depth.
5. Validate or clamp budgets so every accepted river system reserves one trunk slot before optional branches consume the remaining reach budget.
6. Preserve serialized names where possible. Any renamed field requires an explicit Unity serialization migration.
7. Derive stable reach IDs from topology anchors so changes in candidate acceptance order do not churn identities.
8. Replace per-reach width normalization with a system-wide accumulation mapping, or explicitly reconcile every child endpoint against its receiving parent, so width/depth cannot jump at confluences.

**Exit gate:** synthetic Y and second-order networks produce the expected immediate-parent graph, contain no cycles or unintended overlap, and generate identical IDs/order on repeat runs.

### Phase 3 - Make lakes part of the river graph

**Primary areas:** `HydrologySolver`, `ConnectedLakeSelector`, `LakeExtractor`, `RiverNetworkBuilder`.

1. Make the existing two-pass dependency explicit:
   - preliminary drainage identifies credible lake-connected basins;
   - retained lakes become graph nodes for the final river build.
2. Build deterministic cell-to-lake, lake-boundary, spill, and selected-outlet lookup data.
3. Enumerate non-lake donor cells whose `flowTo` enters each lake or lake-boundary cell. Seed eligible inlet traces from that deterministic donor set; do not rely on an ocean-seeded trace discovering them accidentally.
4. When a reach encounters a retained lake:
   - terminate exactly on the lake boundary;
   - set `JoinLakeStableId`;
   - preserve it as an inlet subject to branch budgets.
5. When a lake has a valid downstream path:
   - create or retain one deterministic outlet reach;
   - set `SourceLakeStableId`;
   - connect it to the downstream system without tracing through the lake interior.
6. Add a deterministic terminal-lake system path when enabled: select eligible lake roots, assign system IDs and budgets, enumerate their inlet donors, and validate them independently of ocean-seeded systems.
7. Support multiple inlets and zero-or-one outlet per lake.
8. After final reach filtering, rebuild lake links and recursively remove descendants of rejected parents.
9. Re-resolve lake system ownership after final recursive construction and filtering. If a preliminary connection disappeared, apply an explicit policy: retain as disconnected/terminal, or reject with a diagnostic.
10. Revisit per-lake and total-area caps so kilometre-scale lakes are possible on a 12 km map. Oversized candidates should be deliberately clipped, down-ranked, or rejected with a reason rather than silently replaced by a much smaller basin.
11. Use terrain/drainage eligibility plus deterministic ranked min/max lake budgets as the default “sometimes connected” policy. Seeded probability is an optional art-direction layer applied before final graph construction, never a hidden severing of valid links.
12. Measure the spill-elevation ceiling and `requireLakeRiverConnection` filter before choosing shipped values.

**Exit gate:** a synthetic lake-on-path has one valid outlet and one or more valid inlets; inlets set join IDs, the outlet sets its source ID, terminal lakes remain valid when allowed, and all links survive repeat builds deterministically.

### Phase 4 - Preserve all runs and present the graph correctly

**Primary areas:** `InlandWaterFootprintPlan`, lake footprint/carving, `LakeOutlineBuilder`, `CrestRiverSplineBuilder`, `CrestLakeSplineBuilder`, lake placement utilities, `CrestOceanWaterBackend`.

1. Build both indexes needed by the renderer:
   - run stable ID to footprint feature;
   - logical source/reach ID to ordered physical runs via `TryGetRiverRuns`.
2. Spawn one scene root per logical reach and one ordered child spline per valid physical run.
3. Render every derived run ID exactly once. Do not look up only the source stable ID.
4. Preserve river-system, immediate-parent, confluence, source-lake, and join-lake metadata on generated objects for inspection.
5. Pin confluence and lake endpoints after smoothing and add small, deterministic presentation overlap only where Crest needs seam coverage.
6. Apply mouth clamping/fade only to the true ocean-mouth run.
7. Fix cleanup ordering so an existing adopted `Oceans/WaterBodies` root is cleared before a rebuild. Teardown and respawn must be idempotent.
8. Keep Crest as presentation only; it must not infer, repair, or invent topology.
9. Replace constant ribbon-like lake sizing with basin-derived footprint geometry. Use measured basin/waterline geometry within profile bounds, and pass that one resolved outline through carving and Crest instead of forcing every lake to `lakeIdealHalfWidthMeters`.

**Exit gate:** logical roots map 1:1 to plan reaches; all footprint runs exist as ordered children; there are no empty, duplicate, missing, or stale roots; rendered valid-centerline coverage is at least 99.5%.

### Phase 5 - Tune the production profile after structure is correct

**Primary areas:** shipped `HydrologyProfile` asset, `HydrologyProfile.cs`, `WorldProfileFingerprints`.

Run one-variable bounded experiments and keep the results in artifacts:

1. **Trace elevation:** raise the shipped asset's land-elevation ceiling from 250 m to about 900 m as a test. Confirm endpoints rise and rivers lengthen before selecting the final value.
2. **Pad interaction:** test the real routing levers separately: pad siting, modifying the pre-accumulation DEM/flow field, accepting a crossing with a split physical footprint, or rejecting the whole reach. Do not treat the post-tree protected-cell penalty as a reliable rerouting control.
3. **Width hierarchy:** give minimum and maximum river width distinct values so the existing accumulation curve produces narrower headwaters and wider downstream reaches.
4. **Branch density:** increase the current reach budget and tune per-system/depth limits until branch depth and coverage meet art targets without exploding object count.
5. **Lake scale:** tune basin-derived size bounds, per-lake/total area caps, spill ceiling, ranked connected-lake budgets, and terminal-lake allowance.
6. Add every new or behavior-changing profile field to the appropriate fingerprint and validation path.

Do not tune the C# initializers and assume the world changed; the shipped profile asset is authoritative at runtime.

**Exit gate:** at least two representative seeds show multi-level branching, visible downstream widening, credible pad avoidance, and the configured occasional connected-lake behavior without exceeding budgets.

### Phase 6 - Regression and production verification

**Automated tests:**

- Y network creates one receiving reach and two valid children.
- A second-order tributary points to another tributary, not directly to the main stem.
- Graph validation rejects cycles, missing parents, cross-system parents, and invalid lake references.
- Branches share exact junction anchors and otherwise do not overlap.
- Smoothing preserves pinned confluence and lake-boundary endpoints.
- Width/depth remain monotonic toward the ocean across reach boundaries.
- Global budget preserves all accepted trunks before optional branches.
- Lake-on-path creates inlet join links and one outlet source link.
- Multiple inlets can share one lake; a lake never gains multiple outlets in the D8 model.
- Removing a parent prunes all descendants transitively.
- Split footprint runs are carved and rendered exactly once.
- Repeat builds produce identical stable IDs, topology, ordering, and bounds.
- Reset/rebuild leaves no stale generated roots.
- Existing pad, road-crossing, coastal stem, and water-stack tests continue to pass.

**Live verification:**

1. Queue a bounded build using `ResolvePrerequisiteClosure(BuildWaterSurfaces)`; do not run a registry range or a world-sized loop inside an MCP request.
2. Read `artifacts/jobs/last-job.txt` and the hydrology probe artifact after `running=false`.
3. Capture plan-view and close-up screenshots of:
   - a second-order confluence;
   - a river entering a lake;
   - a lake outlet continuing downstream;
   - a split footprint run around protected terrain;
   - the ocean mouth.
4. Repeat the same production seed twice and compare topology fingerprints and generated hierarchy counts.
5. Run at least one additional seed to ensure success is not seed-specific.

## 5. Definition of done

- At least one production configuration reliably produces branch depth greater than one when eligible terrain exists.
- Every reach has exactly one valid downstream target (parent reach, join lake, or ocean mouth), and the combined river/lake graph is acyclic.
- Rivers can terminate at lakes, and eligible lakes can emit one downstream outlet.
- Connected lakes occur according to a deterministic profile policy rather than every lake or no lake.
- 100% of valid footprint runs are carved; at least 99.5% of valid centerline is rendered.
- No ordinary river control falls below the configured minimum wet width.
- Confluences and lake boundaries have no visible gaps, exposed water edges, or double-carved pits.
- River width visibly increases with accumulation toward the ocean.
- No empty, duplicate, or stale river/lake roots remain after two consecutive builds.
- Added settings are validated and fingerprinted.
- Two consecutive production-seed builds produce identical topology metrics and stable IDs.

## 6. Risks and controls

- **Branch explosion:** enforce global, per-system, and depth/stream-order budgets inside candidate acceptance.
- **Unstable topology:** use deterministic queues and anchor-derived IDs; never depend on hash or discovery order.
- **Lake/river circular dependency:** retain the preliminary-network then final-network contract and test it directly.
- **Broken junctions after smoothing:** pin exact endpoints and smooth only interior points.
- **Orphaned deep branches:** prune recursively and validate after every filtering pass.
- **Over-carved junctions:** deduplicate shared junction work or use a unioned carve mask.
- **Crest seams:** solve topology and terrain continuity first, then apply presentation overlap/fade at declared connections only.
- **Profile overfitting:** tune against multiple seeds and retain structural synthetic tests.
- **Mis-scoped distributaries:** keep deltas/downstream channel splitting out of this work unless a multi-receiver flow model is separately approved.

## 7. Suggested review checkpoints

1. Approve the topology contract and whether terminal lakes are desired.
2. Review synthetic topology tests before changing production generation.
3. Review a probe artifact after recursive branches and lake nodes are working, before Crest changes.
4. Review plan-view geometry before profile tuning.
5. Approve final shipped profile values from multi-seed evidence.
