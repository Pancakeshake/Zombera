# Landscaping lab (offline, L1)

One command, from the worktree root:

```powershell
dotnet run --project tools/offline-world/landscaping-lab/LandscapingLab.csproj -c Release -- --all
```
One scenario: `-- --scenario trench`. Exit `0` = every verdict as expected (an `expectFail`
scenario inverts its verdict; an execution error is never expected), `9` = unexpected,
`2` = bad input. The last stdout line is `OUT=<dir>`; output goes to
`artifacts/landscaping/l1/out/<scenario>/`.

It links the L0 core under `Assets/01_Game/00_Framework/Core/Landscaping/**/*.cs` and the
sandbox `Sim/HeightGrid.cs` + `Render/PngWriter.cs` **read-only**; nothing is copied and no
Assets file is written. `SandboxDir` defaults to `A:\Zombera\tools\offline-world\sandbox\`;
override with `-p:SandboxDir=<dir>\`. The core tests are L0's:
`dotnet test tools/offline-world/landscaping-lab/tests/LandscapingCore.Tests.csproj -c Release`.

The world window is selected deterministically: most clipped street length among 10x10
core tiles with lots, above sea level and a sloped pad site; the flat winner is printed.
Heights are bilinearly resampled to the live 1.953125 m / 513x513 lattice.
Protection = streets (polyline + width + 1 m), building footprints (polygon + 1 m) and
water below sea + 0.5 m; lots are not protected and their ids are reported.
Each scenario writes `before.png`, `after.png` and `diff.png` (blue = cut, red = fill,
grey = protect mask); `plan-pit` adds `pass0..pass3.png`. The job table is written to
`out/job-table.md`, and `out/summary.md` holds every scenario's key numbers.

Scenarios: `pad-flatten`, `trench`, `berm`, `smooth`, `seam`, `protect-road`, `depth-clamp`,
`plan-pit`, `delta-roundtrip`, `job-table`, `control` (deliberately wrong expectation).
No clock, no `System.Random`, invariant formatting; repeated runs are identical.
