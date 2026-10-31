# Riding lab (offline)

Unity-free proof for the Riding core: the horse model, terrain gating, stamina, crash, XP, accuracy and lance.

## Commands

```
dotnet test tools/offline/riding/tests/Zombera.RidingTests.csproj -m:1
dotnet run --project tools/offline/riding/lab/RidingLab.csproj
dotnet run --project tools/offline/riding/lab/RidingLab.csproj -- --control
```

The test project links `Assets/01_Game/00_Framework/Core/Riding/*.cs`, the shared skill curve and
`Assets/Tests/EditMode/Riding/*.cs` (NUnit 3). `--control` swaps in a deliberately broken lance and
accuracy setup; the lab then exits non-zero and names the failing invariants.

## What the lab does

Runs two R3 scenarios once, then eight scenarios at Riding levels 1, 50 and 100, fixed step 0.02 s:

- `headingslope` - flat, uphill, downhill, sidehill and a degenerate normal
- `treegrid` - 50,000 seeded points: build ms, query ns, and a brute-force agreement check
- `gaits` - halt to gallop: seconds to top speed and the top speed reached
- `stamina` - seconds of gallop before dropping to trot, and time to recover to gallop
- `slope` - a ramp rising to 45 degrees: the angle where the horse stops
- `river` - a depth profile to 1.5 m: speed by depth and the depth where it stops
- `crash` - 10,000 seeded rolls at gallop against the skill's thrown chance
- `xp` - km ridden at canter to reach Riding levels 10, 25, 50 and 100
- `aim` - gun spread, bow hit multiplier and the firing-arc check per gait
- `lance` - a gallop sweep at lateral offsets 0..3 m, plus damage per gait
- `lance-tunnelling` - a 15/30/60 fps gallop pass over a target the tip segment must still hit
- `lance-friendly` - a friendly, the rider, a dead body and a cooling victim are refused
- `lance-recouch` - a hit closes the couch until the 1.5 s re-couch window expires
- `lance-gallop-recouch` - a hit at gallop, then a second hit 1.5 s later at the same speed
- `trample` - canter-plus gate, front-half footprint, speed-scaled damage and 10% speed loss
- `strays` - per-seed counts over a 100x100 tile grid for seeds 1, 2, 3, 7 and 42

## Outputs

Default directory: `artifacts/riding-horses/lab/` (relative to the worktree root)

- `summary.json` - every scenario value and invariant
- `summary.md` - the same numbers as tables

Each invariant prints one console line (`PASS` or `FAIL`); the process exits 0 only when all pass.
