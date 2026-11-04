# Jobs lab (offline)

A deterministic, Unity-free 2D test bed for `Zombera.Jobs` — the core at
`Assets/01_Game/00_Framework/Core/Jobs/`. The core, the sandbox `Sim/SimClock.cs`, `Sim/UnityShims.cs`,
`Render/PngWriter.cs` and `DayNightClockLogic.cs` are linked **read-only**; nothing is copied and the
sandbox is never edited. Scenarios are JSON (setup + timed steps + assertions) and each one renders a
start/mid/end PNG frame.

## Smoke (one command)

```powershell
dotnet build tools/offline-world/jobs-lab/JobsLab.csproj -c Release; if ($?) { dotnet tools/offline-world/jobs-lab/.build/bin/Release/net10.0/JobsLab.dll --all-scenarios }
```

Exit `0` = every scenario's verdict is as expected (`expectFail` honoured), `9` = an unexpected verdict,
`2` = bad input. Frames and per-scenario JSON go under `artifacts/jobs/p1/`.

## Bench

```powershell
dotnet tools/offline-world/jobs-lab/.build/bin/Release/net10.0/JobsLab.dll bench
```

Writes `artifacts/jobs/p1/bench.txt`: 12 workers x 500 jobs, 2000 scheduler ticks + matching
`AdvanceWork`, mean/p99 per call, allocated bytes per tick, and the 60 fps per-frame equivalent against
the PLAN 12 budget of <= 0.3 ms/frame.
