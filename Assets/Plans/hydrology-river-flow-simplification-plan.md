# Hydrology River Flow Simplification Plan

**Status:** Proposed  
**Primary goal:** Every admitted river becomes one deterministic river object containing all of its valid spline runs.  
**Immediate defect:** The current cap is not binding. Missing and tiny rivers come from a plan/footprint/render identity mismatch and post-carve width collapse.

## 1. Decision

Adopt one user-facing `maximumRivers` setting, with this exact meaning:

- it caps logical rivers in `HydrologyPlan.Rivers` (main stems plus tributaries);
- each admitted logical river owns one generated `River_<sourceRiverId>` root;
- that root contains one child spline for every valid footprint run produced by pad splitting;
- footprint runs are never independently truncated after carving.

This is the useful version of “max rivers = number of river objects.” It does **not** mean “maximum spline runs.” A run count changes when city pads split a river, so capping runs would make the same river appear or disappear when the pad layout changes.

`maxMainStems` should not be changed first. It currently caps systems/outlets, while `maxVisibleRivers` already caps logical stems plus tributaries. On the measured world the plan has 4 stems and 8 tributaries against caps of 24 and 30, so neither cap explains the defect.

## 2. Confirmed failure

The current flow is:

```text
SolveHydrology
  -> RiverPolyline (one stable ID per logical river)
  -> CarveWaterFeatures
     -> split the river into pad-safe footprint runs
     -> give every run the source river ID
     -> silently XOR duplicate IDs using feature-list position
  -> BuildWaterSurfaces
     -> iterate logical rivers
     -> look up one footprint feature by the source ID
     -> render at most one run, or silently skip the river
```

Measured result from the bounded probe:

- 12 logical rivers (4 stems and 8 tributaries);
- 20 footprint river runs;
- 2 logical rivers resolve to no render feature;
- 1,748 m rendered from 18,088 m of planned centerline (9.7%).

The separate width defect is also confirmed: an initial uniform 40 m river can leave carve/repair with controls only 4–20 m wide. Identity/render coverage must be fixed before width tuning so the visual result is diagnosable.

## 3. Target ownership

| Concern | Single owner | Rule |
|---|---|---|
| Logical river topology | `HydrologyPlan` / `RiverPolyline` | One immutable source ID per stem or tributary. |
| River-count budget | `HydrologyProfile.maximumRivers` | Counts logical rivers and generated river roots. |
| Physical run geometry | `InlandWaterFootprintPlan` | One or more deterministic runs per source river. Shared by carve, roads, queries, and rendering. |
| Carve/fit/repair settings | Required `RiverCarveTuningProfile` | No optional override plus duplicated fallback fields. |
| River width/depth authoring | `HydrologyProfile` | Renderer consumes resolved footprint values; it does not author another width. |
| Water presentation | `WorldWaterProfile` | Crest materials, spectra, waves, flow velocity, and tessellation only. |
| Stage order | `WorldBuildStageRegistry` | Preserve the existing DAG. |

The stage flow remains:

```text
ReserveCityPads -> ErodeLandforms -> SolveHydrology -> CarveWaterFeatures
                                                     -> BuildOceanSurfaces
                                                     -> BuildWaterSurfaces
```

`SolveHydrology` publishes logical rivers. `CarveWaterFeatures` creates and settles the authoritative footprint runs. `BuildWaterSurfaces` only renders that settled footprint; it must not rebuild physical geometry.

## 4. Data model

### Logical river

Keep `RiverPolyline.StableId` as the source/logical river identity. It continues to own topology such as `RiverSystemStableId`, `ParentRiverStableId`, and lake links.

### Footprint run

Add explicit run identity to river footprint features:

```text
SourceRiverStableId  // owning RiverPolyline
RunStableId          // identity of this physical run
RunIndex             // deterministic order within the source river
SourceStartIndex     // source span, when available
SourceEndIndex
```

Derive `RunStableId` from a domain tag plus source ID and source span/run index. It must never depend on `_features.Count` or unrelated feature ordering.

Maintain both indexes:

- run ID -> one feature;
- source river ID -> ordered list of runs.

Duplicate run IDs are an invariant violation. Remove the silent positional XOR fallback and produce an explicit diagnostic/failure in editor and test builds.

### Generated hierarchy

```text
RiverSystem
  River_<SourceRiverStableId>
    Run_00_<RunStableId>  [Crest spline]
    Run_01_<RunStableId>  [Crest spline]
    ...
```

Do not create an empty logical root. A source with no valid run must be pruned before publication or omitted with a specific diagnostic that names the source ID and reason.

Only the run containing `PointRole.Mouth` receives ocean-mouth clamping. Rendering every run must not sea-clamp the end of each fragment.

## 5. Profile simplification

### Primary network controls

Expose a compact default section:

- `maximumRivers`: total logical stems plus tributaries; also the maximum logical root count;
- `secondarySystemFlowRatio`: controls how many separate systems naturally qualify;
- `tributaryMinimumLengthMeters`;
- `tributaryMinimumFlowFraction`.

Keep `maxTributariesPerSystem`, outlet separation, and minimum primary length in an advanced section because they shape the network rather than set the global count.

After identity/render tests pass:

1. Rename `maxVisibleRivers` to `maximumRivers` with `FormerlySerializedAs`.
2. Use `maximumRivers` as the safety bound while selecting systems and as the stems-first total budget.
3. Remove the public `maxMainStems` field after migration. `secondarySystemFlowRatio` determines the natural system count; `maximumRivers` provides the hard ceiling.
4. Preserve the stems-first policy so tributaries are removed before an admitted main river.

There should be no `maximumRenderedRuns` tuning knob. If a safety limit is required, validation must reject/report whole source rivers before carving rather than truncate arbitrary runs afterward.

### Physical settings

Make `RiverCarveTuningProfile` required and move footprint spacing, fit, validation, repair, bed-clearance, shoulder, burial, freeboard, seal, and strength settings into that physical configuration. Delete duplicate fallback fields from `HydrologyProfile` only after the shipped asset is migrated.

Make `WorldWaterProfile` presentation-only:

- remove physical footprint/repair authority;
- remove duplicate sea-level authority;
- remove uniform river-width authority;
- calculate Crest radius multipliers from each footprint control's resolved half-width.

Resolve and validate these inputs once at solve time into an immutable settings snapshot. Store its fingerprint on `HydrologyPlan`; key the cached footprint by that fingerprint so live replay cannot silently reuse geometry built with old settings.

## 6. Width invariant

Separate authored and resolved values:

- `RiverPolyline.WidthMeters` is the authored solve output and is not rewritten by carve repair;
- each footprint point stores the resolved wet half-width consumed by both the carver and Crest;
- post-carve consumers query the footprint when they need physical width.

Repair may fit geometry, but it may not silently collapse an ordinary control below the configured minimum river width. If a protected obstruction makes a run impossible at the minimum width, omit that run with a diagnostic or apply a documented terminal-control exception. Do not feed a narrowed measured waterline back into the source polyline.

For the production 40/40 m profile, ordinary non-terminal controls should remain 40 m full width after repair, and Crest should reproduce the resolved footprint width within 0.1 m.

## 7. Implementation phases

### Phase 0 — Lock the regression into tests

Add a fixture with one river split by two protected regions. Record source ID, source span, run count, run lengths, and widths.

Exit criteria:

- the test demonstrates that current rendering drops later runs;
- the current production probe metrics are saved as the before baseline.

### Phase 1 — Deterministic source/run identity

Primary files:

- `Hydrology/InlandWaterFootprintPlan.Types.cs`
- `Hydrology/InlandWaterFootprintPlan.Core.cs`
- `Hydrology/InlandWaterFootprintPlan.Adopt.cs`

Work:

- add source/run fields and the source-to-runs index;
- deterministically derive run IDs;
- replace every source lookup that currently compares `river.StableId` to `feature.StableId`;
- make point-width/clearance queries resolve the correct run by source index;
- remove positional XOR collision handling.

Exit criteria:

- all split runs have unique, repeatable IDs;
- inserting an unrelated lake/river earlier does not change those IDs;
- topology still refers only to source river IDs.

### Phase 2 — One logical root, all child splines

Primary file: `Integration/Crest/CrestRiverSplineBuilder.cs`.

Work:

- group ordered footprint river runs by `SourceRiverStableId`;
- create one root per represented logical river;
- create a child Crest spline for every valid ordered run;
- log every omitted source/run with a reason;
- preserve idempotent cleanup and deterministic naming;
- mouth-clamp only the actual mouth run.

Exit criteria:

- 100% of valid footprint runs create splines;
- every root has at least one spline;
- rendered centerline length is at least 99.5% of valid footprint run length;
- repeated build, clear/rebuild, and teardown/rebuild create no duplicates.

### Phase 3 — Replace the two global caps with `maximumRivers`

Primary files:

- `Profiles/HydrologyProfile.cs`
- `Hydrology/RiverNetworkBuilder.cs`
- `Hydrology/RiverNetworkBuilder.Outlets.cs`
- shipped `HydrologyProfile.asset`

Work:

- migrate `maxVisibleRivers` to `maximumRivers`;
- use it for bounded system selection and the stems-first logical river budget;
- remove `maxMainStems` after its serialized migration is verified;
- update diagnostics to report qualified systems, admitted stems, admitted tributaries, and the binding gate.

Exit criteria:

- generated logical root count never exceeds `maximumRivers`;
- all runs of an admitted river render even when pad splitting increases spline count;
- lowering the cap removes tributaries before main stems;
- raising a non-binding cap has no visual effect and the diagnostic says so.

### Phase 4 — Fix width ownership and collapse

Primary files:

- `Hydrology/InlandWaterFootprintPlan.Fit.cs`
- `Hydrology/InlandWaterFootprintPlan.RibbonDrift.cs`
- `Hydrology/InlandWaterFootprintPlan.Adopt.cs`
- `Integration/Crest/CrestRiverSplineBuilder.cs`

Work:

- stop reverse-mutation of source widths;
- identify and remove the repair path that reduces ordinary 20 m half-width controls to 2–10 m;
- have carving and rendering consume the same resolved footprint width;
- explicitly report any protected-area exception.

Exit criteria:

- no unexplained 4–20 m slivers with a 40 m uniform profile;
- min/median/p95 width-retention metrics are reported;
- source widths remain unchanged across carve/repair.

### Phase 5 — Consolidate settings and fingerprints

Primary files:

- `Profiles/HydrologyProfile.cs`
- `Profiles/RiverCarveTuningProfile.cs`
- `Hydrology/InlandWaterFootprintOptions.cs`
- `Profiles/WorldWaterProfile.cs`
- `Core/WorldProfileFingerprints.cs`
- `Hydrology/HydrologyPlan.cs`

Work:

- enforce the ownership table in section 3;
- remove override/fallback ambiguity and duplicate width/sea-level controls;
- hash all resolved physical values, nested tuning, curves, pad clearance, and lake width settings;
- key/invalidate the footprint cache using that resolved fingerprint;
- resave the shipped assets to remove stale serialized field names.

Exit criteria:

- every serialized physical setting changes the hydrology fingerprint;
- changing a physical setting cannot reuse an old footprint;
- the water profile contains presentation settings only.

## 8. Required regression coverage

Add or update tests for:

1. split runs have deterministic IDs and source ownership;
2. every valid run renders under the correct logical root;
3. a fully protected source creates no empty root and produces a diagnostic;
4. rendered run length matches footprint run length;
5. uniform 40 m widths survive carve/repair and match Crest output;
6. `maximumRivers` counts logical roots, not child splines;
7. stems are admitted before tributaries;
8. rebuild/clear lifecycle is idempotent;
9. every physical serialized setting affects the fingerprint.

Reuse the existing `InlandWaterFootprintTests`, `InlandWaterFootprintAdaptiveTests`, `InlandWaterFootprintCarveTests`, `InlandWaterFootprintPruneTests`, `CrestInlandWaterStageTests`, `SparseHydrologyTests`, and `InlandWaterRoadProtectionTests` suites. Rewrite the test that currently assumes one direct spline root per source ID.

## 9. Production verification gate

Run editor tests first. Then queue one bounded WorldBuilder job through the existing editor job machinery to `BuildWaterSurfaces`; do not perform a long synchronous MCP build. Read the resulting artifact files and capture:

- logical river/root count;
- footprint run/spline count;
- total valid and rendered centerline length;
- min/median/p95 resolved width;
- omitted source/run IDs and reasons;
- duplicate names/components;
- deterministic IDs and bounds across two consecutive builds.

Ship the structural change only when two consecutive production-seed builds satisfy:

- valid runs rendered: 100%;
- valid centerline coverage: at least 99.5%;
- empty roots: 0;
- silent omissions: 0;
- unexplained sub-minimum widths: 0;
- duplicate river roots or spline children: 0.

## 10. Non-goals

- Do not reorder WorldBuilder stages.
- Do not add a new water backend.
- Do not tune river count or widths to hide identity failures.
- Do not cap spline runs after footprint creation.
- Do not change lake behavior except where shared identity/settings code requires coverage.

