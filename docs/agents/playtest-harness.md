# Playtest Harness

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

### The play-test loop

**One call arms a whole play session; nothing needs Unity while it runs.** Through the CLI —
`unity command zombera_playtest_arm -- --mode baseline|perftrace|deepcapture` — or, over MCP, the same
statics:

```csharp
PlayTestHarness.ArmBaseline()      // Boot -> join -> 5 s, clean numbers
PlayTestHarness.ArmPerfTrace()     // + GameManager PerfTrace scopes -> perf-scopes.txt
PlayTestHarness.ArmDeepCapture()   // + binary profiler capture, and STAYS in play mode
PlayTestHarness.Abort()            // end an armed or leave-in-play run
PlayTestHarness.Status()           // armed? playing? last run?
PlayTestHarness.SelfCheck()        // pure-logic checks, no play mode
```

Then wait on the **filesystem**, never on Unity:

```powershell
powershell -File scripts\Wait-PlayTestRun.ps1 -RunId <id> -TimeoutSeconds 420
```

Run it as a background job and collect it with `job_output`. The `runId` is in `artifacts/jobs/last-job.txt` once the arm job has run.

**Four things this harness had to get right, each of which cost a run to learn:**

- **A play session spans a domain reload, so it cannot be one `EditorJobQueue` job.** `EditorSettings` sets `EnterPlayModeOptions = DisableSceneReload`, which leaves the **domain reload enabled**. The arm job therefore only flips the flags and sets `EditorApplication.isPlaying = true`; `PlayTestRecorder` (`[InitializeOnLoad]`) picks the run up from `SessionState` in the new domain. A job that *blocked* for a load would be the MCP retry storm in slow motion.
- **`EnteredPlayMode` is a one-shot edge and can be missed.** It is raised inside the same reload that runs the `[InitializeOnLoad]` constructor, so it can fire before the subscription exists — measured: play mode came up, the game ran for minutes, and nothing captured. Capture is now a **polled condition** on `EditorApplication.update`, not just an edge.
- **Scene reload is disabled, so play mode runs whatever is open, in whatever state it is in.** The harness refuses to arm unless the active scene is `Boot`, and never saves a scene: it clears dirty flags in memory with `SceneDirtiness` instead. An armed run flips `GameManager.autoStartSessionForTesting` (which skips `MainMenu`, so no input is needed) and restores it — on the normal path, on abort, and on a leaked arm.
- **Measure load stalls, not just load totals.** `Players` was 30.9 s in the baseline, and the *stage* number did not show that 25.4 s of it was a single frozen frame. `frames.txt` records per-second buckets and counts frames over 50 ms/100 ms for exactly this reason.

**Discard the first play session after an editor restart.** Measured here: the first run of a session reported `joinedMs=67400` with `Players=30936`, and the next two runs — one with `perfTrace` on, one clean — reported `41247` and `41416` with `Players≈5300`. The whole 26 s difference sat in the single stage that generates the squad's UMA characters, and both later runs agreed to 0.4%. That is one-time warm-up (shader variants, UMA library/atlas), not a regression, and a loop that trusted run 1 as its baseline would have credited the next code change with a 26 s win it did not make. Take the baseline from the second run onward, and change one thing at a time.

**The editor also drifts SLOWER across one long session, so never compare A-then-B.** Eight runs in one session measured `joinedMs` at 41247, 41416, 42671, 44553, 43975, 45845 — a monotonic ~11% climb over about ninety minutes, with identical stage times (5425–5949 ms) throughout. The drift lives outside the stages, in scene load and activation. Two consequences, both learned the hard way:

- **Interleave the A/B**: run A, run B, run A, run B and compare the pairs. A sequential A,A,B,B comparison in this repo compares the change against the clock.
- **Re-establish the baseline in each session**, and treat any single-run difference under ~1.5 s as noise.

**The two runs you compare must have had the same settle window.** `profile-gameplay.txt` reports `selfMsTotal` — a SUM across the sampled frames — so a 25 s window and a 5 s window produce totals that differ by 5× before any code change is considered. This nearly produced a fabricated 5× win: `fix1-buildinggroup-scan` ran `settleSeconds=25` (267 frames) and the next run used `settleSeconds=5` (67 frames), so `WorkerBrain.Update` appeared to fall from 8484 ms to 1617 ms when the real change was 31.8 → 24.1 ms **per frame**, about −24%. Always check `settleSeconds` in both `run.json` files, and compare per-frame (`selfMsTotal / framesRead`) or per-call (`selfMsTotal / calls`), never the raw total. `meanCpuMs` is the same trap in a different shape: it is a mean over a bimodal distribution, so pair it with `frames.txt`'s median, which for a gameplay window runs roughly half the mean.

**Use a marker that cannot have changed as a drift control.** `Terrain.UpdateSplatProperties` is engine-internal and driven by 144 active terrains, so it cannot move because of game code. Measured 5.68 ms/frame and 5.69 ms/frame in the two runs above — the windows were comparable even though their totals were not. When a claimed win is small, check a control marker first; when it is large, a control proves the comparison is not drift.

**And do not run a profile dump before a measurement.** A loaded capture stays resident in `ProfilerDriver`: a run armed right after `PlayTestProfilerDump` started with ~1.3 GB more allocated (18,409 MB vs 16,700–16,800 MB) and came out slower. `PlayTestHarness` now clears resident profiler frames as part of arming and reports `profilerFramesCleared=` in the job details, so check that line if a run looks anomalous.

Two attributions were made from the capture and then **refuted by experiment**, which is why they are recorded here rather than assumed:

- `Application.TickSceneTracker` (6,856 ms of the load frame) was called "Scene View overhead" and the Scene View was closed for a run. The cost did **not** go away: `sceneViews=0` was confirmed in the confound block, yet `joinedMs` did not fall. It is editor-side scene tracking that runs regardless, not the Scene View.
- The Inspector was never actually closed (`inspectorWindows=1`), so its 2,412 ms remains untested. Whether the ~12 s of editor-side branches in that frame can be removed by closing windows is **unproven** — the only honest statement is that they are editor-only costs a build would not pay.

**`fpsMedian` alone is not the metric.** The settle window reports `mainThreadMs` from `ProfilerRecorder` because the frame delta can sit on a vsync/`targetFrameRate` floor. `available=NO` on a counter means the name does not exist in this Unity build and is reported rather than omitted, so a missing name can never be misread as a real zero. A stage reported as `ran=absent` never logged at all — `Buildings` is a permanent example: the ordered chain is Terrain → NavMesh → Players → Zombies and no step awaits it.

**`perfTrace: true` is what fills `perf-scopes.txt`.** `PerfTrace.Scope` calls `Profiler.BeginSample` unconditionally but only logs when `GameManager.enablePerfTraceLogs` is on, and those `[PerfTrace] <label> took <ms> ms` lines are the sub-stage attribution. Read them from the console rather than with a `ProfilerRecorder`: each scope runs once during the load, so a recorder sampled during the post-join window reads zero and would report a fast subsystem.

`PerfTrace` lives in **`Zombera.Core`** (`00_Framework/Core/Debugging/PerfTrace.cs`), not in `Zombera.World`. It was moved because `Zombera.World` *references* `Zombera.World.City`, so the Roads/City code could not see it and adding the reverse reference would be a circular assembly dependency. The namespace is unchanged, so no call site needed editing. Put shared instrumentation in Core.
