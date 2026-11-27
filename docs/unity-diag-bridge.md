# Unity diagnostics bridge

One command turns a play-test run (and whatever the live editor can add) into a **bounded
diagnostics packet**, hands it to DeepSeek through the existing bridge, and prints a compact answer.
Claude reads that answer (around 1–2 k tokens) instead of opening `run.json`, `profile-gameplay.txt` and
the console capture itself.

```powershell
powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 collect --run latest
powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 analyze --run 20261017-173919-run
powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 compare runA1,runA2 runB1,runB2 [--analyze]
```

The `.ps1` is a thin shim over `scripts/agents/unity_diag.py` (Python 3.10, standard library only).
`python scripts\agents\unity_diag.py ...` behaves exactly the same.

| Command | Does | Writes (under `artifacts/unity-diag/`) |
|---|---|---|
| `collect` | builds the packet | `<runId>/packet.json`, `packet.md` |
| `analyze` | `collect`, then DeepSeek | adds `brief.md`, `analysis.json`, `analysis.md` |
| `compare A B` | interleaved A/B comparison | `compare-<stamp>/compare.json`, `compare.md` (+ analysis with `--analyze`) |
| `player` | parses the development build (`--run` / `--build` first) | `player-<stamp>/player.log`, `packet.json`, `packet.md` |
| `sceneview` | edit-mode Scene View census (`--capture` adds 8 s profiled) | `sceneview-<stamp>/packet.json`, `packet.md`; `sceneview-capture.txt` |

stdout is the markdown summary; the last line names the JSON file. Exit codes: `0` ok, `1` the
DeepSeek analysis failed or was not JSON, `2` missing run / bad input, `3` a live step failed.

## Options

- `--run <runId>|latest`: a directory under `artifacts/playtest/`. `latest` reads `latest.txt`.
- `--arm baseline|perftrace|deepcapture`: arm a **new** run first, through `unity command
  zombera_playtest_arm`. The tool then waits on the filesystem with `scripts\Wait-PlayTestRun.ps1`
  and never polls Unity. **Check that nobody else is measuring before you arm** (a perf session's
  interleaved A/B would be broken by an extra run), and remember that the first run after an
  editor restart is warm-up.
- `--probe <name>`: queue a registered `WorldProbeCatalog` probe through `scripts\Run-UnityJob.ps1
  -EvalFile` and include the first 40 lines of `artifacts/probes/<name>.txt`.
- `--no-live`: artifacts only, with no Unity contact at all.
- `--timeout <s>` (default 420): the DeepSeek cap. `--permission` (default `read-only`): the dsh mode.
- `--top-markers <n>` (default 12).

Run `analyze` as a **background** command: DeepSeek takes about 1–4 minutes, and the bridge writes nothing until it ends.

## What the packet holds (about 12 KB)

| Section | Source | Notes |
|---|---|---|
| `run` | `run.json` options, `manifest.txt` | `settleSeconds`, `perfTrace`, `deepProfile`, `leaveInPlayMode`, **`warmup.firstRunOfEditorSession`** with its basis |
| `confounds` | `run.json` | open Scene View / Inspector / Profiler, screen, vsync |
| `load` | `run.json` | `joinedMs`, stages (`absent` is not zero), load-frame median/p95/max/stalls, top PerfTrace scopes as `msPerCall` |
| `settle` | `run.json` | settle-frame median/p95/max/stalls; counters p50/p95/max (mainThreadMs, gcAllocInFrameKB, drawCalls, …) |
| `markers.gameplayWindow` | `profile-gameplay.txt` | top markers by self time **ms/frame and ms/call**, top GC as **KB/frame** (container markers removed) |
| `markers.settleLanes` | `markers.txt` | ProfilerRecorder lanes over the settle window, `msPerFrame` |
| `driftControl` | both of the above | `Terrain.UpdateSplatProperties` ms/frame |
| `console` | `console.log`, `run.json` | totals plus the top 8 folded warnings/errors, errors first |
| `memory`, `census`, `harnessErrors` | `run.json` | |
| `live` | unity CLI, Editor.log, `artifacts/build`, `artifacts/jobs`, `artifacts/probes` | each part reports `available:false` + a reason when it cannot be read |
| `caveats` | derived | the AGENTS.md §9 rules, stated as facts about this run |

**No raw profiler totals leave the packet.** A `selfMsTotal` is a sum over the window, so it is
divided by `framesRead` (or by `calls`) before it is written. That is the settle-window trap in
AGENTS.md §9.

### The warm-up flag

Editor.log is rewritten from zero at each launch, and every run's `manifest.txt` records
`editorLogOffsetBytes`. Within one editor session that offset only grows. A run whose offset is
**not above the previous run's** is therefore the first run of a new session. When the Editor is
running, its `Unity.exe` creation time settles the question too. Measured: `20261017-173919-run`
recorded 100538 after the previous run's 2475041, so it is flagged as warm-up, and its 504 s join
should not be used as a baseline.

### Console since a cursor

When the Editor is up, `live.consoleSinceCursor` reads `unity command console --since <cursor>` at
level warn+, using its **own** cursor (`artifacts/unity-diag/console-cursor.txt`). That way a
diagnostics pass never takes lines away from `Run-UnityJob.ps1`'s loop cursor. `live.editorLog`
folds the error-shaped lines from the Editor.log slice that mentions the run. That slice exists only
while the run is still in `Editor.log` or `Editor-prev.log`; older runs say so instead.

## `compare`: interleaved or untrusted

`compare <A ids> <B ids>` sorts all the runs by `armedUtc`, pairs neighbours, and reports B−A for
each pair. `trustworthy` is false, and `problems` explains why, when any of these hold:

- the time order does not alternate (`AABB` measures the editor's ~11% drift over a session);
- `settleSeconds`, `perfTrace`, `deepProfile`, `leaveInPlayMode` or `unCapFrameRate` differ between runs;
- a run is the first of an editor session, or did not reach `joined+settled`;
- the drift-control marker differs by more than 5% inside a pair.

Each metric gets one verdict:

- `noise`: below 1.5 s for `joinedMs`, or below 5% otherwise;
- `consistent`: the same sign in every pair;
- `inconsistent`: the sign changes between pairs;
- `outlier-driven`: the mean clears the floor but the median does not;
- `single-pair (unconfirmed)`: only one pair to go on.

Run an A,B,A,B series, then:

```powershell
powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 compare a1,a2 b1,b2 --analyze
```

## `player`: the development build is the authoritative profile

A development build pays none of the editor's EditorLoop, Scene View or Inspector cost, so its
`[BuildReport]` lines are the number to quote for frame time. The packet is parsed from those lines
(`GameManager.CommandLine*.cs`); a missing line stays `null`, so `absent` is never read as zero.

| Command | Does |
|---|---|
| `player` | parses `artifacts/build/player/player.log` |
| `player --run` | runs the existing build via `scripts/Run-BuiltPlayer.ps1` (launched through Explorer) with `-zomberaAutoStart -zomberaRunSeconds <n>` (default 20 s), then parses |
| `player --build` | queues `Zombera.Editor.Build.DevelopmentBuild.Queue()`, waits on `artifacts/jobs/last-job.txt` and `artifacts/build/last-build.txt`, refuses (and never launches) when `result != Succeeded`, then runs and parses |
| `--profiler` | adds `-ProfilerEnable`; it costs real frame time, so read cpu/gpu ratios rather than absolute `meanFrameMs` |
| `--player-probe noscene\|nosunshadow\|nodetails` | adds `-Probe`; it removes one GPU cost inside the window, so compare against a clean run |
| `--log <path>` | parses that log instead of the build's |
| `--analyze` | then hands the packet to DeepSeek |

`--run-seconds` sets the sampling window. Each run's log is archived to
`artifacts/unity-diag/player-<stamp>/player.log` before it is parsed, because the next run deletes
`artifacts/build/player/player.log`. The packet's build block still comes from
`artifacts/build/last-build.txt`; a log older than that file is flagged (`logPredatesLastBuild`) as
measuring a different binary.

The CPU/GPU `bound` verdict is computed from the numbers, not the log prose, with
`GameManager.DescribeFrameBound`'s rule: `GPU` when `gpuMs >= cpuMs` and `mainThreadMs < gpuMs`,
otherwise `CPU`. Older builds printed a fixed sentence containing "GPU-bound" whatever the numbers
said, so that text cannot be trusted. Verified on `artifacts/build/20260930-135455/player.log`:

| field | value |
|---|---|
| `reachedPlayingAtStartupSeconds` | 16.49 |
| `window` | 699 frames, `meanFrameMs` 28.6 |
| `frameTiming` | `cpuMs` 26.40, `gpuMs` 20.35 |
| `bound` | CPU |

The development build had been failing with CS0103 because
`CityLotDecorationCatalogLoader.DefaultTreeFolder` sat inside `#if UNITY_EDITOR` while runtime code
used it. That const now lives in an always-compiled partial.

## `sceneview`: edit-mode Scene View lag

`sceneview` runs `scripts/agents/unity_diag_sceneview.cs` through `unity command run_script` and
reports what the Scene View draws and what runs in edit mode: open scenes and their dirty state,
every Scene View's draw flags, renderer/terrain/light/LOD counts, the `[ExecuteAlways]` types with
their edit-mode callbacks (`Update`, `LateUpdate`, `OnGUI`, `OnRenderObject`,
`OnWillRenderObject`), the `OnDrawGizmos` types, the selection and the open editor windows. The
census is one pass per component type and is timed (`censusMs`); it warns when the World scene is not
open.

| Command | Does |
|---|---|
| `sceneview` | census only |
| `sceneview --capture` | census, then the 8 s capture and resident dump below |

`--capture` records 8 s of EDITOR frames with `SceneView.RepaintAll()` forced on every editor tick,
writes the tick-interval stats to `artifacts/unity-diag/sceneview-capture.txt`, then queues the
existing `PlayTestProfilerDump.DumpResidentFocus("SceneView")` to write `profile-tree.txt`; the
resident frames are cleared afterwards. The capture length is a constant because `run_script` v1
refuses overloaded entry points.

Measured control on the small `Clothes Fitting` scene:

| metric | value |
|---|---|
| editor ticks | 1339 |
| median interval | 5.8 ms |
| p95 interval | 8.4 ms |
| ticks over 50 ms | 0 |

Editor profiling adds overhead and the tick includes the editor loop, so compare capture-to-capture,
not against a player run. The earlier ablation evidence is in
[`artifacts/world-pipeline/SCENE-VIEW-LAG.md`](../artifacts/world-pipeline/SCENE-VIEW-LAG.md)
(`EditorFrameProbe`, probe `scene-view-frames`, reachable with `collect --probe scene-view-frames`).
On the full world a forced-repaint frame was 607 ms and disabling the city content removed 253 ms
(42 %); with city, roads and water off it was still ~100 ms idle at ~500 k GameObjects. Those
absolute numbers include the probe's own forced repaint, so the ranking is the trustworthy part.

## The DeepSeek step

`brief.md` follows the `deepseek-bridge` skill:

- a scope lock and an explicit read-only rule;
- the packet inline;
- a pointer to `docs/playtest-loop.md`, so refuted experiments are not proposed again;
- an exact JSON output shape: `headline`, at most 5 `findings` with evidence, at most 3
  `suspectedCauses`, one `nextExperiment` with its run plan, and at most 3 `doNotTrust`.

The brief's context block differs per source — an editor run (`collect` / `analyze` / `compare`), a
development-build `player` run, or an edit-mode `sceneview` packet — so each carries its own rules and
caveats.

The brief goes to `Invoke-DeepSeek.ps1 -Live -TaskFile -ResultJson`. The full answer is read from the
bridge's `runDir/final.txt`, not from the capped record.

Two checks run on the answer:

- **`ungroundedNumbers`** lists every number (3 or more digits) cited in a finding that does not
  appear anywhere in the packet. An invented figure shows up as a warning and is never relayed as
  fact.
  Measured on the first live run: all 12 flagged numbers were real values from raw files
  DeepSeek opened (`42.55s` in `console.log`, selfMs totals in `profile-gameplay.txt`). So read
  the list as "check before relaying", not as "invented".
- **`filesWritten`** lists the paths dsh's `edit`/`write` tools touched, taken from the bridge's
  `events.ndjson`. It should be empty for a read-only brief. Do **not** use the bridge record's own
  `filesWritten` for this: it counts every tool input that has a `file_path`, **reads included**. On
  the first run it listed six `Assets/` files that DeepSeek had only read, and `git diff` on them was
  empty. `worktreeChangedDuringRun` diffs `git status --porcelain` before and after the run, which
  covers shell writes too. The checkout is shared, though, so an entry there can be another
  session's edit.

Measured: a single-run `analyze` took 324 s of DeepSeek time and 41 tool calls (8 read, 9 grep,
24 pwsh). The brief was 14.7 k characters; the markdown Claude reads back is about 1.5 k tokens.

## Verifying a packet

The numbers in the packet are recomputed from the raw files, not copied from them. To check one:

- a marker's `msPerFrame` × `window.framesRead` should equal its `selfMsTotal` row in `profile-gameplay.txt`;
- `settle.frames.medianMs` should equal `settlePhase.medianMs` in `run.json`;
- `gcAllocInFrameKB` × 1024 should equal the `gcAllocInFrameBytes` counter.
