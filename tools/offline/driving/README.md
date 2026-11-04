# Driving lab (offline)

Unity-free proof for the arcade bicycle model and the Driving skill. Nothing here references UnityEngine.

## Commands

```
dotnet test tools/offline/driving/tests/Zombera.DrivingTests.csproj
dotnet run --project tools/offline/driving/lab/DrivingLab.csproj [output-dir]
```

The test project links the core sources plus `Assets/Tests/EditMode/Driving/*.cs` (NUnit 3).

## What the lab does

Runs six scripted courses at FixedStep (50 Hz) for Sedan / Jeep / Interceptor at Driving levels 1, 50 and 100:

- `drag` - full throttle: time to 15 m/s and top speed reached (60 s cap)
- `brake` - from 20 m/s: stopping distance and time
- `circle` - 10 m/s cruise, full right steer for 20 s: mean turning radius
- `figure8` - two 30 m lobes, pure-pursuit steering at 15 m/s: first lap time and max |lateral|
- `handbrake` - 15 m/s, full right steer + handbrake for 1.5 s: yaw change and max |lateral|
- `xp` - 0.65 x the level's effective top speed: km driven to reach Driving levels 10, 25, 50 and 100

## Outputs

Default directory: `artifacts/agent-bridge/vehicle-driving/lab/`

- `summary.json` - every computed number
- `summary.md` - one table per course (preset x level); the XP table has one column per target level
- `<course>-<preset>.svg` - level 1 red, level 50 orange, level 100 green, grid and legend
  (spatial courses use a 10 m grid; time/speed/XP plots pick a round step from their data range)

## Compile proof

`compile/Build-Driving.ps1` builds `Zombera.Core` first, then the eight worktree assemblies, then
`Zombera.Tests.Skills`, `Zombera.Tests.WorldSessionLoad` and `Zombera.Tests.Driving` - once from the
worktree ("ours") and once from `HEAD` ("baseline"). It reads `A:\Zombera\*.csproj` and
`Library\ScriptAssemblies` only as templates/snapshot; nothing is written outside the worktree.

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools/offline/driving/compile/Build-Driving.ps1 -Only all
```

Generated `gen/`, `out/`, `baseline/` and `script-assemblies-snapshot/` folders live next to the
script and are git-ignored there. Per-target verdicts land in `compile/out/<ours|baseline>/<assembly>/`
(`.log`, `.errors.txt`, `.warnings.txt`); exit code 0 means every "ours" assembly built.

## P3 host (Unity side)

`Assets/01_Game/02_World/Vehicles/` is the Unity host: `VehicleDrivingService` (provisioned on
`RuntimeWorldSystems`, gated on `GameState.Playing`) owns the parked-car index, the hotwire hold, seat/exit
and the camera profile; `DrivableVehicle` runs the core model with grounding, the step BoxCast, NavMesh
front-corner walls and the noise gates. The offline compile proof covers it because the folder compiles
into `Zombera.World`.

Play-mode probing is `AgentScripts/Vehicles/VehicleProbe.cs` (no `.meta`; AgentScripts is outside Assets):
`Status`, `TeleportToNearestCar`, `PressE`/`ReleaseE`, `HotwireStatus`, `Drive`, `Handbrake`, `Horn`,
`StopDriving`, `Log`, `FaceNearestWall`, `Reset`. Each entry is one `run_script` call returning a string.
This file has no csproj: compile it in a scratch project outside `Assets/` against the Build-Driving
output DLLs plus Unity's managed assemblies.

## P4 carjack (Unity side)

`VehicleCandidateIndex` (Core, Unity-free) packs a traffic car id into one interaction `TargetIndex` as
`-2 - carId`, so `-1` stays "none" and parked/owned indices stay `>= 0`. `VehicleDrivingService.Traffic`
picks the nearest stopped non-bike traffic car by the same oriented-rectangle distance as the parked
index (footprints cached by `Transform` instance id, capped at 128) and `BeginCarjack` detaches it and
seats the actor instantly under `VehicleEntryKind.Carjack` — no hotwire, no alarm. The probe adds
`BlockNearestTrafficCar` and `TrafficStatus`; the offline compile proof and `dotnet test` cover the new
sources the same way as P3.

