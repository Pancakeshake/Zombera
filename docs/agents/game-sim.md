# Game Sim play mode

The real Boot -> Loading -> World -> `GameState.Playing` session, with the player's unit
driven by an AI and the display camera flown by the user.

## Enter

Editor menu:

- `Tools/Zombera/Game Sim/Play (free fly)` — stays in play mode.
- `Tools/Zombera/Game Sim/Measure fly route` — 120 s deterministic route, then exits.

Or from the Unity CLI:

```text
unity command eval "return Zombera.Editor.PlayTest.PlayTestHarness.ArmGameSim(true, 120);"
```

This is the normal play-test arm with frame rate uncapped and PerfTrace on; the usual
Boot-active preconditions apply. `GameSimMode.Begin()` is called at join.

## Keys (free-fly mode)

- `WASD` move, `Q`/`E` down/up, `Shift` x4.
- Hold right mouse and move to look; mouse wheel changes speed (5..400 m/s, default 60).
- `F8` toggles free camera <-> normal follow camera.
- `F` (while free-flying) puts the camera above the player.

Route mode ignores the keys: it flies start(player) -> four 15%-inset world corners ->
start at world-length/seconds, 80 m above terrain, looking 25 degrees down.

## Streaming

The player remains `WorldManager.playerTransform`. The director sets the camera as
`WorldManager.SecondaryStreamingFocus`; `ChunkLoader` merges chunks around both focuses,
keeps chunks within the distance clamp of either, and doubles the per-tick set cap so
the player's own area is not trimmed away. Buildings are driven by active world tiles,
so they follow the merged stream automatically. Loot/zombies/events stay on the player.

## Report

`GameSimMode.OutDir` is the play-test run directory in editor, or
`Application.persistentDataPath/gamesim` in a player. Files:

- `gamesim-frames.csv` — one row per frame, up to 20,000 frames.
- `gamesim-fps.txt` — frames, seconds, avgFps, p50/p95/p99/max, threshold counts,
  under-16.7 %, marker availability (`NO` means the profiler name did not exist),
  and the worst 20 frames with their top three markers.

The path is also appended to the play-test summary as `gameSimReport`.

## Player builds

Pass `-gamesim`, optionally `-gamesim-route`, `-gamesim-seconds <n>` and
`-gamesim-out <dir>`. A small bootstrap polls for `GameState.Playing` (0.5 s) and starts
the mode; the default out directory is `Application.persistentDataPath/gamesim`.
