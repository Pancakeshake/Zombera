# Building lab (offline)

Unity-free test bed for the pure `Zombera.Building` core (`Assets/01_Game/00_Framework/Core/Building/`).
The projects link the core and the EditMode tests **read-only** (never copy them), so the lab cannot
drift from the shipped code. No UnityEngine reference and no scene is needed.

## Test commands

```powershell
dotnet test tools/offline-world/building-lab/tests-data/BuildingData.Tests.csproj -c Release `
  -p:BaseIntermediateOutputPath=tools/offline-world/building-lab/tests-data/obj/ `
  -o tools/offline-world/building-lab/tests-data/obj/out

dotnet test tools/offline-world/building-lab/tests/BuildingCore.Tests.csproj -c Release `
  -p:BaseIntermediateOutputPath=tools/offline-world/building-lab/tests/obj/ `
  -o tools/offline-world/building-lab/tests/obj/out
```

`tests-data` is the data owner's private run (Data only). `tests` is the full core run and links every
`Core/Building/**` folder plus every `Tests/EditMode/Building/**` test.

## Private obj/out rule

Every project (and every parallel task folder: `tests-data`, `tests-placement`, `tests-structures`,
`tests-raids`) builds with its own `BaseIntermediateOutputPath` and `-o` **inside its own folder**.
Never share `obj/`, `bin/` or an output folder between tasks — concurrent `dotnet test` runs would
otherwise overwrite each other's generated files.

## Lab (B1)

`BuildingLab` is the offline scenario runner for the pure `Zombera.Building` core. It follows the
wanted-lab protocol: `--all-scenarios [dir] | --scenario <json> | --out <dir> | --no-frames`, one
`PASS|FAIL <name> ... verdict=...` line per scenario, a final `SUITE pass=N fail=M`, and `OUT=<dir>`
as the last stdout line. Exit `0` means every verdict was as expected (`expectFail` honoured), `9`
means an unexpected verdict, `2` means bad input; an execution error is never "as expected".

```powershell
# Build with the shared sandbox linked read-only and a private output inside the lab.
dotnet build tools/offline-world/building-lab/BuildingLab.csproj `
  -p:SandboxDir=A:\Zombera\tools\offline-world\sandbox\ `
  -o tools/offline-world/building-lab/.build/current

# Run all scenarios (default --out is artifacts/offline-world/building-lab/out/<utcStamp>Z-p<pid>).
& tools/offline-world/building-lab/.build/current/BuildingLab.exe --all-scenarios

# One scenario, no PNGs.
& tools/offline-world/building-lab/.build/current/BuildingLab.exe `
  --scenario tools/offline-world/building-lab/scenarios/08-siege-resolution.json --no-frames

# Lab contract tests (determinism, strict loader, exit codes, expectFail inversion).
dotnet test tools/offline-world/building-lab/labtests/BuildingLab.Tests.csproj -c Release `
  -p:BaseIntermediateOutputPath=tools/offline-world/building-lab/labtests/obj/ `
  -o tools/offline-world/building-lab/labtests/bin/out
```

The `BuildingLab.csproj` links `Assets/01_Game/00_Framework/Core/Building/**/*.cs` read-only and only
`Render/PngWriter.cs`, `Sim/SimClock.cs`, `Sim/UnityShims.cs`, `Sim/HeightGrid.cs` from the sandbox
(plus the read-only `Environment/DayNightClockLogic.cs` that `SimClock` needs). Nothing is copied.

### Scenarios

| # | Scenario | What it asserts |
|---|---|---|
| 01 | placement-heatmap-seed1 | 600 m × 600 m at world origin (0, 0), 3 m samples (40 401 cells), T1 wall/foundation/workbench through the real validator. Measured `all.share = 0.552858`; band recorded as 0.5528–0.5529. Terrain alone yields `Slope` (27 673 validations) and `NeedsPad` (16 394); every other reason is asserted absent. **Slope is a 15 m-cell approximation** from `HeightGrid.LoadChain(A:\Zombera, 1)`. |
| 02 | pad-bands | 0.1 / 0.3 / 0.31 / 1.0 / 1.01 → FlattenImmediate / FlattenImmediate / Absorbed / Absorbed / NeedsPad. |
| 03 | construction-1-to-4-builders | T1 wall (30 game-min at skill 0) by 1–4 workers: 25 / 12.5 / 8.333 / 6.25 real s, monotone. `EasedStub` is a **LAB STUB** smoothstep, not Squad Jobs' curve; level 0 makes it exactly 0, fatigue is 1.0. |
| 04 | interrupt-resume-refund | Interrupt at 40%, resume, complete with one material take. Cancel at 5% → 100% (16 units); at 50% → floor(50%) (2 logs + 3 planks + 3 nails = 8). |
| 05 | breach-barricaded-door | `door_barricade` T1 (140 HP) in front of a 200 HP door, 8 × 5 dps: boards at 3.5 s, door at 8.5 s, zero door damage before the boards break. |
| 06 | tile-save-roundtrip | 3 tiles, 20 structures, 6 fortifications, 2 base claims: serialize → deserialize → re-serialize byte-identical; a version-99 file is rejected. |
| 07 | raid-director-curves | Hand-computed §7A.2 points (chance .35 / .410878 / .189636 / .221242 / 1.0; sizes 14 / 22 / 16 / 14 / 36), night on/off, rural 0/750/1500 m, outbreak/cooldown/zero-turned gates, and two 11×11 heatmaps. |
| 08 | siege-resolution | 8 mixed-tier walls + 2 spike traps vs 24 raiders over 12 h: arrival hour 3, weakest-first order 0,1,2, 672 damage, 2 broken, 24 kills. Two `Resolve` runs are byte-identical; a negative stamp differs. |
| 09 | siege-expect-fail-control | The same siege asserts a corrupted (negative) stamp is identical; that assertion fails and `expectFail: true` keeps the suite at exit 0. |
| 10 | legacy-save-selection | K1: 158 chunk proxies + 12 player pieces → legacy 170 / fixed 12 / 0 under streamer roots. "Legacy picks only player pieces" is asserted and fails (documented bug), `expectFail: true`. |

Measured on the seed-1 run: `SUITE pass=10 fail=0`, exit 0, 54 PNG frames. Two consecutive default
runs produced byte-identical `report.json` (SHA-256 `4EA0790A5DBF032F5F69E3663B2A03437898D9ABE519EF483521B4863407A20C`)
and 13/13 labtests passed. No core bug was found in `Core/Building`; the only intentional failure is
the K1 legacy selector, which the core models as a defect and which scenario 10 pins with `expectFail`.
