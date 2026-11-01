# AgentScripts/Riding — probe partials and the single-file `run_script` rule

`RidingProbe` is split by round (`RidingProbe.cs`, `.R3.cs`, `.R4.cs`, `.R5.cs`, `.R7.cs`, `.R8.cs`,
`.BlockHorse.cs`, `.ClearRun.cs`, `.Seat.cs`). Each file is a `partial` class because Unity/`run_script`
compiles **one file at a time**, never the folder.

`run_script` entries take **no arguments**, so call the no-arg wrappers (`RideWalk`, `RideGallop`,
`ShotHaltSide`, `ShotHaltBehind`, `ShotGallopSide`, `ShotGallopBehind`) rather than `Ride(...)` or
`Shot(...)` in a sequence.

## Two ways to run

1. **One self-contained entry** (no helpers from another partial):
   ```powershell
   unity command run_script --project-path A:\Zombera --file AgentScripts/Riding/RidingProbe.BlockHorse.cs --entry AgentScripts.RidingProbe.SpawnBlockHorseNearPlayer
   ```
   `SpawnBlockHorseNearPlayer`, `RemoveBlockHorse` and the `Reset`/`Status` entries in `RidingProbe.cs`
   do not depend on `SeatedHorse` or the R3–R8 helpers, so they compile alone.
   `SpawnBlockHorseOnClearRun` lives in `ClearRun.cs` and calls the `BlockHorse.cs` builder, so it needs
   the merged file (or both files compiled together).

2. **A whole probe session** (`R3`/`R5`/`R7` call `SeatedHorse`, which is defined only in `R3`):
   merge every partial into one file outside `Assets/`, then point `run_script` at the merged file.
   ```powershell
   $merged = powershell -File AgentScripts\Riding\Merge-Probe.ps1
   unity command run_script --project-path A:\Zombera --file $merged --entry AgentScripts.RidingProbe.Status
   ```
   `Merge-Probe.ps1` hoists the `using` lines, because a plain concatenation puts a `using` after a
   namespace block, which is error CS1529. Do not commit the merged file; remove
   `A:\ZomberaTemp\riding-probe` when done.

   `--file` must come after `--project-path`; the CLI global option is only recognised before the
   command, and the package rejects it after `--`.

## Block horse

`SpawnBlockHorseNearPlayer` builds `RidingProbeHorse_Block` at runtime with no asset and no prefab:
a 0.5 × 1.2 × 2.1 m body whose top is 1.55 m, four legs, neck, head and tail from cube primitives, the
root `BoxCollider` sized by `RideableHorse.BodyBox` exactly as `BuildPlaceholderHorsePrefab` does, and
the tack empties at the Blender brief positions. The primitive colliders are destroyed. `RideableHorse`
is added while the root is inactive, the private `_saddle`/`_stirrup*`/`_rein*` fields are assigned by
reflection, and only then is the root enabled, so `Awake` sees the tack. A renamed serialized field is a
`[FAIL]` naming the missing field and the Transform fields the component does have.

There are no clips, so `HorseGaitPlayer` is deliberately absent; the horse stands or runs the core model
with no animation. `Reset` removes it through the shared `RidingProbeHorse` name prefix; `RemoveBlockHorse`
removes only this entry's block horse.

`SpawnBlockHorseOnClearRun` searches rings 6–80 m around the controlled unit (16 directions, 8 headings
per point, budget `ClearRunBudget` candidate headings) and accepts the first point/heading whose ground is
flat and either terrain or a road, whose 50 m body cast and spawn overlap hit no static collider, whose
house check is clear at the point and every 2 m ahead, and which has NavMesh within 1.5 m on the horse's
left. It builds the same block horse at that point and yaw. No clear run returns
`[FAIL] no clear run found (tested N)` before anything is spawned; the success line reports the point, yaw
and candidate count. `MoveIntoReach` warps to the NavMesh spot and returns `[FAIL]` instead of guessing a
position when no NavMesh is within 2 m.

## Save rule

No probe calls `SaveManager`, writes a save, or touches the save list / `CharacterSave`. The block horse
is a runtime object only; it is not registered with `HorseSaveProvider` and `Reset` destroys it.

## R2B — real placeholder prefab

`SpawnPrefabHorseOnClearRun` reuses the same clear-run search (refactored into `TryLocateClearRun`), loads
`Resources/Riding/Horse_Placeholder.prefab` with `AssetDatabase.LoadAssetAtPath` and instantiates it as
`RidingProbeHorse_Prefab`. A missing prefab fails before the search runs. `MoveIntoReach` finds either
`RidingProbeHorse_Prefab` or `RidingProbeHorse_Block`; both share the `RidingProbeHorse` prefix `Reset`
already removes.

`SeatReport` prints world-space hips/upper-leg/foot/hand gaps in metres to 3 decimals, plus the live
`SaddlePoseRig._saddleSplayDegrees` and `RideableHorse._riderSeatOffset` read by reflection, and says the
values are one frame old. `SeatTrialA/B/C` (table at the top of `.Seat.cs`) edit the live instance only and
invalidate `RidingService._appliedHipsHeight`, because `TickMount` reads the offset every frame but writes it
to the rider only at mount or when the hips height changes. `SeatTrialReset` restores the defaults.
`ShotDefault*`, `ShotTrial<A|B|C>*` and `ShotPrefab*` write `r2b-<stem>-side.png` / `-behind.png` at 4 m.
