# Offline sandbox — safe to run from several chats at once

This tool is shared by every chat working in this checkout. Runs never call `dotnet run`, never build into a
shared `bin\`/`obj\` output, and never write to the same output folder.

## Run it (one dotnet command, no PowerShell)

```powershell
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seed 1 --days 7
```

**Why dotnet and not `Run-Sandbox.ps1`:** `Get-ExecutionPolicy` is `RemoteSigned` (CurrentUser) and the
script URL under `A:` maps to the **Internet** security zone (`MapUrlToZone` = 3; identical content on `C:`
maps to 0), so every unsigned `.ps1` under `A:` is refused even though it has no `Zone.Identifier` stream.
`.build\current\Sandbox.dll` is a compiled launcher, so no execution policy, no `-ExecutionPolicy` flag and
no `Unblock-File` is involved.

The **last line** of a run is always:

```
OUT=A:\Zombera\artifacts\offline-world\sandbox\out\seed-1\20261028T045743Z-p42680-ae5a
```

Parse it as `^OUT=(.+)$`. That folder holds `metrics.ndjson`, `summary.json`, `frames\*.png` and
`timings.json`. `--out <dir>` still works and also prints `OUT=` last.

Options: `--seed`, `--days`, `--city`, `--out <dir>`, `--timing`, `--selftest`, `--check-golden`,
`--write-golden <path>`, `--repo-root <dir>`, and the launcher-only `--source-root <dir>` (see
[Source root](#source-root--ab-your-patched-product-code-from-a-worktree)).

Brief-45A options (all off by default, so the golden is untouched): `--trace` writes `events.ndjson`;
`--rules turning` drives the outbreak with the linked `CollapseBudget`/`CollapsePicker` and the
`TurnScheduler`/`TurnRules` 5–30 s rise delay; `--scenario <file>` and `--all-scenarios [dir]` run the
scenario suite under `scenarios\` and write `scenario-report.json` (exit **9** on an unexpected verdict).
See `artifacts\offline-world\sandbox\PHASE1.md` for the exact format.

`--position-frames` writes `positions.ndjson` for the selected render city at the same hourly ticks as its map images. Each line contains `tick`, `day`, `fraction`, `city`, and `people` as `[personId, worldX, worldZ, state]` rows. State values are alive (0), infected (1), collapsed (2), turned (3), dead (4), fled (5), and sheltering (6). These are the sandbox population model's positions over its recorded layout inputs.

Brief-45B options (also opt-in, so the default frame path is still byte-identical):

```powershell
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seed 1 --days 3 --layers density,front,sheltering
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seeds 1,2,3,7,42 --days 7
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll diff <runA> <runB> [--out <dir>]
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll drift [--out <dir>]
```

`--layers` draws a density heat shade, a cell outline for the outbreak front and a tint for sheltering
houses, plus a legend. `--seeds` writes `sweep.json` (mean / p5 / p95 / min / max per metric plus a
per-seed table) and always measures day 3 and day 7, so `--days` is raised to at least 7; a seed whose
recorded inputs are absent is reported as `NOT-AVAILABLE`. `diff` writes
`diff-summary.json` plus `diff-<tick>.png` to `<runB>\diff\` by default (exit 0 identical, 3 divergent,
2 bad input). `drift` regenerates `artifacts\offline-world\sandbox\live\drift\{drift.json,drift.md}`.

Brief-46 population input controls (all opt-in; a plain run is still byte-identical to the golden):

```powershell
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seed 1 --days 7 --population fallback
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seed 1 --days 7 --storeys data
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seed 1 --days 7 --footprint plan
```

`--population fallback` reproduces the live host as measured on 2026-10-28: `PopulationService` called
`PopulationGenerator.Generate` **without** a `HouseBedroomTable`, so every house used the storeys/footprint
rule. `--storeys data` reads `HouseRecord.Storeys` from `data\archetype-storeys.json` (the live
`HousePlanAsset._plan.storeyCount`) instead of the record default 1. `--footprint plan` measures `Area` from
the plan cells (live's `HouseInstance.WorldBounds`) instead of the recorded placed mesh bounds; only the
fallback bedroom rule reads `Area`. A non-default run also writes `population-inputs.json` beside the
summary. Storeys are a **no-op** on seed 1 (all 30 residential archetypes are 1 storey); the persons gap is
the bedroom-table/fallback path. Evidence: `artifacts\offline-world\sandbox\PHASE1.md` § Storeys.

## Diff and drift

`diff` compares two existing run folders through their `metrics.ndjson` and hourly frames. It reports the
first divergent tick + metric, per-city end-of-run deltas, a per-tick (city-summed) delta series, and pixel
diffs at the first visually changed frame and at the end. Frames are written for one render city only, so
the report says when the first metric divergence is in a different city.

`drift` is the PLAN §4 honesty dashboard: one row per control, with live value, sandbox value, tolerance
and PASS/FAIL/NOT-MEASURED. Row 1 (population) is expected to FAIL on cities/persons; see
`live\FINDINGS.md`. Rows 2–6 stay NOT-MEASURED until a live Unity capture exists.

## Query a traced run

```powershell
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll query <runDir> why-turned <personId> [--city X]
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll query <runDir> first-infection <city>
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll query <runDir> events [--city X] [--kind K] [--day D]
```

A city may be given by settlement id (`site-…`) or display name (`Metropolis_1`); the query resolves the
name from the run's own `summary.json`. Exit 0 when something matched, 1 when nothing did.

### If `.build\current` is missing

It is a fixed folder, created once; it is not rebuilt per run and it is not one of the product build
folders, so a normal rebuild never touches it. If someone deleted all of `.build\`, restore the launcher
with one dotnet command (no PowerShell):

```powershell
dotnet build tools\offline-world\sandbox\Launcher\Launcher.csproj -c Release -o tools\offline-world\sandbox\.build\current
```

`Launcher\` (`Program.cs` + `Build.cs`) is the whole launcher. It has no simulation code and does not need
republishing when the sandbox sources change. Publishing it is a one-time setup step, never part of a run:
concurrent run commands all execute this same prebuilt DLL and never build it, so the launcher cannot race
itself.

## How concurrent callers stay safe

`.build\current\Sandbox.dll` does, in C#, what `Sandbox.Build.ps1` does for the `.ps1` callers:

- **Stale check.** A build happens only when a compiled source is newer than the published DLL. The check
  uses the immutable build's `sources.txt` stamp **plus a live glob** of every `.cs` the project compiles,
  including the product sources linked from `Assets\` (`Population\Model\*.cs`, `OutbreakGate*.cs`,
  `DayNightClockLogic.cs`). A new file in a wildcard folder is therefore noticed even when `Sandbox.csproj`
  did not change. Each build root runs this check against its own source tree, so `.build\v-*` and
  `.build\src-<hash8>\v-*` never substitute for one another.
- **One build.** A named mutex — the *same* `Global\Zombera.OfflineSandbox.Build.<checkout hash>` name the
  `.ps1` build uses — serialises all callers. Concurrent first runs print `BUILD wait`, one prints
  `BUILD start` / `BUILD done`, and the rest print `BUILD acquired` + `BUILD reuse`.
- **No half-written DLL.** A build goes to a fresh `.build\.staging-*\` folder, is moved atomically to an
  immutable `.build\v-<utc>-p<pid>-<hex>\`, and only then is `.build\current.txt` repointed with
  `File.Replace`. A run resolves its folder once and executes that complete folder; a rebuild starts a new
  folder instead of rewriting one in use.
- **Unique output.** With no `--out`, the run uses
  `artifacts\offline-world\sandbox\out\seed-<n>\<utc>Z-p<pid>-<4 hex>\`.

## Source root — A/B your patched product code from a worktree

`--repo-root` chooses where a run reads its **inputs** (the recorded chain/city-layout artifacts). It does
not change where the product **sources** are compiled from. The sandbox itself is uncommitted, so it does
not exist in another worktree — and a worktree run that used the main tree's linked `Assets\...` files
would silently A/B the wrong code, the classic false-A/B.

**To A/B your patched code from a worktree, run the MAIN tree's launcher with `--source-root <your
worktree>`:**

```powershell
dotnet A:\Zombera\tools\offline-world\sandbox\.build\current\Sandbox.dll --source-root A:\Zombera-worktrees\population-sim --seed 1 --days 7
dotnet A:\Zombera\tools\offline-world\sandbox\.build\current\Sandbox.dll --source-root A:\Zombera-worktrees\population-sim --seed 1 --days 7 --out A:\runs\patched
dotnet A:\Zombera\tools\offline-world\sandbox\.build\current\Sandbox.dll diff A:\runs\main A:\runs\patched
```

The two roots are independent — a code tree and an input tree can be paired freely:

| Flag | Selects | Default |
|---|---|---|
| `--repo-root <dir>` | **inputs**: recorded `chain\` and `city-layout\` data | the sandbox's own repo |
| `--source-root <dir>` | **code**: the worktree's `Assets\...` product files linked into the build | the sandbox's own repo |

Before running, the launcher checks that the source root has **every** linked file (the exact
`<Compile Include="$(RepoRoot)Assets\...">` set in `Sandbox.csproj`). Anything missing is printed by exact
path and the run exits **2**; it never falls back to the main tree's copy. The source root only needs that
`Assets\...` layout — the main tree still supplies the inputs unless `--repo-root` says otherwise.

A `--source-root` build is separate and immutable: `.build\src-<hash8>\current.txt` points at its own
`.build\src-<hash8>\v-*` folder, and the compile uses that root's files and its own intermediate folder.
The **same named mutex** still serialises every build in this checkout, so a default run and a worktree run
cannot compile over each other; each reuses only its own build. Without the flag, the layout, the build
command and `.build\current.txt` are exactly what they were.

Every run prints two provenance lines before `OUT=`:

```
SOURCE=A:\Zombera-worktrees\population-sim
BUILD=A:\Zombera\tools\offline-world\sandbox\.build\src-5201591d\v-20261028T055255105Z-p3236-7755
```

`SOURCE` is the tree whose `Assets\...` files were compiled; `BUILD` is the immutable folder that actually
ran. Both are also written to `<OUT>\run.json` (`SourceRoot`, `BuildFolder`) so the provenance travels with
the run folder. They are deliberately **not** in `summary.json`, whose hash is part of the golden.
`diff` then exits 0 for identical runs, 3 when they diverge (with the first divergent tick/metric in
`diff-summary.json`), and 2 for bad input.

## Rebuild after a source change

Just run the same command. The launcher rebuilds only when a source is newer; there is nothing to force.
Do not run `dotnet run` / `dotnet build` against `Sandbox.csproj` from a chat — always go through the
launcher (or `Run-Sandbox.ps1`) so every caller shares one mutex-guarded build.

## Golden check (no PowerShell)

```powershell
dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --check-golden
```

It runs the sandbox twice into unique `%TEMP%\sandbox-golden-*` folders with timing off, requires identical
SHA-256 for `metrics.ndjson`, `summary.json` and every frame PNG, then compares the run with
`golden\seed-1.json` (default `--seed 1 --days 7`). It prints `GOLDEN PASS ...` and exits `0`, or
`GOLDEN FAIL: ...` and exits **8**. It can run alongside other runs; each gets its own temp folders.

## PowerShell scripts (still supported)

For callers whose policy allows scripts (or who pass `-ExecutionPolicy Bypass`):

```powershell
powershell -NoProfile -File tools\offline-world\sandbox\Run-Sandbox.ps1 -Seed 1 -Days 7
powershell -NoProfile -File tools\offline-world\sandbox\Check-Golden.ps1 -Seed 1   # exit 8 on mismatch
```

They use the same build folder, pointer and named mutex as the dotnet entry, so mixing the two is safe.

## Who cleans up

Each run deliberately leaves its own folder behind — that is what makes concurrent runs safe. Nothing
deletes them automatically. The chat that started a batch owns its folders; anyone can prune old ones:

```powershell
powershell -NoProfile -File tools\offline-world\sandbox\Clean-Sandbox.ps1 -OlderThanHours 24 -DryRun
powershell -NoProfile -File tools\offline-world\sandbox\Clean-Sandbox.ps1 -OlderThanHours 24
```

It removes run folders matching the run-id pattern (`<UTC>-p<pid>-<4 hex>`) older than the cutoff, plus
superseded/unfinished `.build\v-*` and `.build\.staging-*` folders that are not the current version —
and the same under each `--source-root` build root (`.build\src-<hash8>\`), compared with that root's own
`current.txt`. `.build\current\` (the launcher) is not a `v-*` folder and is left alone. Folders still
used by a live process are skipped, not forced. Files directly under `out\seed-<n>\` (pre-run-id legacy
output) are left alone.
