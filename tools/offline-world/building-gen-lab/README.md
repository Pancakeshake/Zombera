# Building generator lab (offline)

An offline, generator-free checker for the modular building planner. It plans the real generator's
buildings without Unity, then judges the resulting `PlanView` against geometry truth written down from the
cell/seam conventions — never by asking the generator whether it is right.

**Offline results are unconfirmed in Unity until compared.** Nothing here instantiates prefabs, bakes a
prefab, or reads a `Building.cs` output; a green/red rule is a statement about the plan, not the shipped
building.

## Why this is not a second copy

The planner is *linked read-only* from production and *sliced* where the production file would drag in
Unity editor/window code. There is no re-implementation of a planner decision.

Linked (compiled from `Assets/` exactly as shipped):
`ModularSingleLevelHouseGeneratorTool.{Models,Planning,Generation,WallChecks,Validation,Ledger,Diagnostics,Joints,Arches}.cs`,
`BuildingArchetypeModels.cs`, `ModularBuildingCategoryResolver.cs`, `ResidentialHouseTemplate.cs`,
`RoofTypeConfig.cs`, `RoomSettings.cs`, `BuildingArchetypeLibrary.cs`, `CityDistrictType.cs`,
`CityBuildingPrefabNaming.cs`, and the sandbox `Render/PngWriter.cs` (`Raster`).

Sliced by `Slice-Source.ps1` (runs `BeforeTargets="CoreCompile"`):
- `ModularSingleLevelHouseGeneratorTool.cs` up to (not including) `ModularSingleLevelHouseGeneratorToolWindow`.
- `ModularSingleLevelHouseGeneratorTool.Building.cs`: only `InteriorWallInset`, `ThicknessPull`,
  `TowardCentre`.

The slice **fails loudly**: the script throws on a missing window marker, a missing
`private const float InteriorWallInset`, a missing method marker, or unbalanced braces, and the build target
re-runs it every compile. If production moves the code, the build stops instead of silently checking stale
source. `LabWallInset` reads the real private `WallInset` constant rather than copying its value.

Harness access lives in `Generator/GeneratorLabAccess.cs`, a partial of the real tool: it calls
`TryComputeGenerationPlan`, the REAL private `TryWallCellPair(width, depth, wall, …)` and the REAL private
`CoveredCellEdges(floor.ArchSpans)` and records their answers in `Gen*` / `GenArchCovered`.

## Build and run

```powershell
dotnet build tools/offline-world/building-gen-lab/BuildingGenLab.csproj -c Release -o tools/offline-world/building-gen-lab/.build/current
tools/offline-world/building-gen-lab/.build/current/BuildingGenLab.exe --seeds 8 --out artifacts/building-gen-lab/run
```

Private outputs `/obj` and `.build/current` are the build's own; do not publish them.

Flags: `--seeds N` (default 40), `--seed-start S` (default 1), `--config <substring>`,
`--out <dir>`, `--assets <dir>`, `--no-frames`, `--failures-only`, `--controls-only`, `--stress`,
`--dump`.
Default `--out` is `artifacts/offline-world/building-gen-lab/out/<utcStamp>Z-p<pid>` under the repo root.

By default the sweep is the **production matrix**: it skips every config production does not build —
the forced 2-floor variant of a 1-floor template and the whole Legacy group. `--stress` runs the full
matrix, including those synthetic configs. `report.json` and the `SUITE` line record the mode and the
number of configs swept.

`--dump` writes one text file per building under `<out>/plans-txt/`. Each file holds the plan's
`Signature()`, one line per violation in the same form as `violations.txt`, then a `GRID` block per
level with rows from highest `iz` to lowest (room index per cell, `.` for unowned) and a `legend`
mapping index → room type. With `--failures-only`, only buildings with a violation are dumped.

## Rules and the rule table

`Rules/RuleRegistry.cs` is the rule table: it fixes the stable registry order the CLI prints in. A rule is
an `IPlanRule` (`Name`, `Why`, `Check`), grouped in `Rules/*.cs`: plan-wide, grid, interior walls, arches,
reachability, doors/windows, perimeter, stairs. `Rules/PlanGeometry.cs` holds the truth (3 m cells, seams,
arch tiles, perimeter ring, stair facing). A rule reports what the plan says; it never repairs it.

## Controls

`Rules/Controls.cs` is the control table: one entry per rule name. Each entry builds a hand-made healthy
plan (`Rules/ControlPlans.cs`) and breaks exactly one thing. A control passes only when the rule reports
zero violations on the healthy plan and at least one with its own name on the broken one. Two-floor,
commercial and arch variants exist because the healthy base lacks those features. The `generator_*`
controls mutate `Gen*` / `GenArchCovered` directly. A rule with no control, or a broken control, is a
suite failure; `plan_deterministic` is fed two runs instead of a mutated plan.

## Not reachable offline

- Prop placement: needs prefab bounds and built `RoomVolumes` (reported on one `SKIP` line, never pass/fail).
- Prefab geometry, part dimensions and placement offsets.
- Roofs, ceilings, guttering, facades.
- `Building.cs` output: the actual hierarchy, materials and `RoomVolume` labels.
- Unity physics/NavMesh and any post-generation freshness pass.

## Protocol and exit codes

Stdout order: `CONFIGS=<n> BUILDINGS=<n>`; one `CONTROL <rule> ok|BROKEN …` per rule; one `PASS|FAIL`
line per rule in registry order; `SKIP …`; `SUITE mode=… configs=… pass=… fail=… expectedFail=… skip=… controlsBroken=…`;
`SHEET=<path>` for the first failure sheet; `OUT=<absolute out dir>` last.

`known-issues.json` (beside the exe or in the lab folder, empty `{}` by default) maps rule → reason.
A listed rule prints `verdict=expected-fail (expectFail honoured)`; if it passes it prints
`verdict=unexpected-pass`.

Exit codes: `0` every verdict as expected; `9` an unexpected verdict (a real failure, a broken control, or
an unexpected pass); `2` bad input (bad args or missing assets). Runner exceptions print `ERROR …` and
exit 9; a generator exception is that building's `plan_computes` violation and the sweep continues.

Outputs: `report.json` (fixed order, invariant culture, no timestamps; includes `mode` and
`configCount`), `violations.txt` (sorted), `configs.txt`, `plans/<safeLabel>.png`, `plans-txt/*.txt`
with `--dump`, `sheets/00-failures*.png` and `sheets/rule-<name>.png`. The failure sheet lists
non-`generator_*` failures first, rarest rule first, and buildings failing only `generator_*` rules
last; `generator_*` markers are never drawn on the plans (they stay in the report and rule counts).
The sweep is single-threaded and runs from `<out>/ledger-cwd` so the ledger's relative writes stay in
the run directory.

## Checking against real generated prefabs

`python -I check_real_prefabs.py` reads the committed prefabs under `Buildings_Modular_Complete` and the same-name
`artifacts/house-plan-*.txt` ledgers, read-only, with no Unity. For each single-floor building it reports boundaries with no
piece, walls inside one room, a wall plus an opening on one edge, and rooms with no route from the front door.

It skips multi-floor buildings on purpose. In a multi-floor ledger the `roomGrid` and `wallSegment` notes are not printed under
the floor they belong to: a 6x4 skyscraper's `L0` prints a 3x3 grid, and a two-floor house's `L0` says `rooms=11` above a
12-room legend. The `pair=` boundary table does belong to its floor.

Arch pieces pivot at the low end of their tile, and the seam axis carries the 0.05 thickness pull. `ArchHeader_*` tiles count as
arches.

## Offline generator patches

`patches/` holds trial generator fixes, one file per fix, in the order they apply: `fix1` to `fix9`. They are not applied to the generator on this branch. Apply them to a worktree copy of `Assets/Editor/`, never to the live project, then rebuild the lab and sweep. `fix8` changes `ModularSingleLevelHouseGeneratorTool.Generation.cs`; the others change `ModularSingleLevelHouseGeneratorTool.Planning.cs`. They use LF line endings, so apply with `git apply --ignore-whitespace` if the target is CRLF.

The roof patches are made against live HEAD (1f6bbb572), not against the fix series, and are not applied on this branch either:

| Patch | Contents |
|---|---|
| `roof-combined-live.patch` | Everything: `roof1` and `roof2` together. |
| `roof1-extract-pitch-math.patch` | Moves the roof height math into a linkable `RoofPitch.cs`. No behaviour change. |
| `roof2-pitch-from-angle-and-fit.patch` | Pitch from an angle, and a footprint-aware residential roof pick that uses the same single roll. |
| `lab-roof-rule.patch` | The lab side: roof fields on `PlanView` and the `roof_pitch_visible` rule. It needs `RoofPitch.cs` in the linked Assets. |
| `skip-roof-default-off.patch` | The roof assembly default, which is now in live. |

`BuildingGenLab.csproj` is force-added because the repo root ignores `*.csproj`.
