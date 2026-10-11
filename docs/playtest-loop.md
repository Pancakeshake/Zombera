# The play-test loop - measured findings

Reference material moved out of `AGENTS.md` section 9 on 2026-10-10, to bring that file back inside
the agent instruction budget. **Nothing was deleted** - this is the long-form evidence behind the
rules that remain inline in `AGENTS.md` section 9.

Read this before changing load time, frame time, allocation, or the play-test loop itself, and before
claiming any performance win. The inline rules say *what to do*; this says *what has already been
measured and refuted*, so you do not re-run a settled experiment.

All numbers below are EDITOR numbers unless a section says otherwise.

---

#### Where the load time actually goes, and two avenues already refuted

Read it from the profile, not by inference: `PlayTestHarness.ArmDeepCapture()` writes `capture.raw`, and
`PlayTestProfilerDump.DumpRun(runId)` (or `Tools ▸ World ▸ Play Test — Dump Latest Profile Capture`) turns it into
`artifacts/playtest/<runId>/profile-tree.txt` — a TEXT hierarchy an agent can read. That is the only supported way to
get the profiler's hierarchy out of Unity: `HierarchyFrameDataView` has **no public constructor**, so it comes from
`ProfilerDriver.GetHierarchyFrameDataView(frameIndex, threadIndex, viewMode, sortColumn, sortAscending)`, and its
accessors are `GetItemName` / `GetItemChildren` / `GetItemColumnDataAsDouble`, not `GetSample*`. Frame duration is
`frameTimeMs` on the base `FrameDataView`. Re-read the API if this stops compiling.

**The dump walks frames BREADTH-FIRST, and that is not a style choice.** Depth-first with a node cap silently hid 11.8
seconds of the largest frame: the biggest branch ate the budget and the walk never reached its siblings, so the report
read as "there is nothing else there" rather than "we stopped looking". Breadth-first spends a bounded budget on the
widest view, which is the question.

The slowest frame of a load is the load: frame 1 was **31,963 ms** — `Application.LoadLevelAsync Integrate` 10.4 s with game code inside totalling ~1.4 s, `Application.TickSceneTracker` 6.86 s, `Application.TickGlobalCallbacks` 2.56 s, `Inspector.Tick` 2.41 s (**the Inspector was never successfully closed, so its share is untested**).

So ~12 s of a 32 s load frame is editor-side work a build would not pay — but **do not claim closing windows removes it** (see the two refuted attributions above; the Scene View was closed for a measured run with `sceneViews=0` confirmed and `joinedMs` did not fall). `frames.txt` records `sceneViews` and `inspectorWindows` so a future run's layout is at least identifiable. Keyword totals settle two suspects: `Shader` summed **0.0 ms** and `GC` 2.0 s.

The four loading stages are stable at ~5.4–5.9 s (`Players` ≈ 5.3–5.8 s, NavMesh ~120 ms, Terrain ~10 ms) in every run so far, and the load phase is ~44–72 frames summing to ~16.5 s with **ZERO frames between t≈5 s and t≈28 s**. Everything outside the stages is where both the drift and the scene-load cost live. `minimumLoadingScreenSeconds` is only **1 s**, so it is not a lever; the one still **untested and free** is `Application.backgroundLoadingPriority`, which nothing sets, leaving it at Unity's `BelowNormal` while the capture shows `Application.WaitForAsyncOperationToComplete` with **6,188 ms of SELF time** — the main thread idling on background loading rather than computing.

- **REFUTED: runtime road-network generation is not the cost.** `WorldMapRoadNetworkGenerator.Generate` looked like ~5 s of avoidable work on a pre-baked world — city placement plus inter-city highway A\* at `pathfindingMaxExpandedNodes = 12000`, and it is rebuilt a second time by `GenerateRoadsForFinishedTerrainInternal(forceRegenerate: true)`. Instrumented, it is **7.3 ms** total (`PlaceCitiesAndHighways` 3.3 ms nested). The 5 s window it sits in is the World activation cascade; road generation merely happens to be the last thing in it. The scopes are still in place and cost nothing when `perfTrace` is off.
- **REFUTED: the intermediate `Loading` scene cannot be dropped.** It is 10 KB and the 8.2 s transition looks like it buys nothing, so `useIntermediateLoadingScene = false` (flipped in memory via `PlayTestHarness.ArmWithGameManagerFlag`, never saved) was tested. The load **fails**: `[GameManager] Timed out loading world scene 'World' before activation`, the session returns to the main menu, and the scene set ends up as `MainMenu, Boot, World, MainMenu`. The direct path through `BeginPendingWorldLoadOrSession` → `TryLoadWorldSceneForStart` is broken, so the intermediate scene is load-bearing. A/B any other flag with `ArmWithGameManagerFlag(label, field, value)` — it restores the original on every exit path and never writes a scene.

#### The world work-list must be shared between squad members

Measured 2026-09-30, and the largest single gameplay win so far: **the median gameplay frame barely moved while p95 halved.**

`WorkManager.CollectCandidates` builds the list of available work by asking every `IWorkTaskProvider` to walk the world — `FindObjectsByType<LootContainer>`, `FindObjectsByType<ConstructionJob>`, plus the crafting queue. **`CollectAvailableTasks(List<WorkTaskDescriptor> buffer)` takes no member argument**, so its answer is identical for all twenty squad members, and each of them used to recompute it independently on every poll.

The shape of the cost is what makes it worth recording. It was not a steady tax: **120 polls landed in only 12 of 71 sampled frames**, so those twelve frames each paid roughly 133 ms for ten simultaneous copies of the same walk. That is exactly what put the p95 at 230 ms while the median sat at 41 ms — the "stutter" was twenty workers agreeing to think at once.

`WorkManager.AcquireTaskBuffer` now rebuilds the list at most once per `taskBufferRefreshSeconds` (0.25 s) and shares it. Same 5 s settle window, before → after:

| | fix4-acquire | fix5-sharedwork |
|---|---|---|
| `Work: collect providers` | 120 calls, 1601 ms = **22.6 ms/frame** | 13 calls, 188.8 ms = **1.83 ms/frame** |
| `WorkerBrain.Update` | in the top 35 | **absent** (< 0.2 ms/frame) |
| settle p95 | 238.5 ms | **105.5 ms** |
| `mainThreadMs` mean | 62.5 ms | **47.4 ms** |
| frames over 100 ms | 10 of 66 (15%) | **7 of 98 (7%)** |
| drift controls | `Terrain.UpdateSplatProperties` 5.74, `TerrainManager.CullAllTerrains` 1.04 ms/frame | 5.76 and 1.04 ms/frame — flat |

Note the frame counts: 66 → 98 frames inside the same five wall-clock seconds, which is the win restated as throughput. The three control markers being flat is what rules out drift, and drift would have worked *against* the result anyway since the later run is the faster one.

**A correction worth keeping.** The first attempt at this — hoisting `CanPerformJob`'s per-candidate `GetComponent<NavMeshAgent>()` out of the scoring loop — measured **neutral**, even though it was obviously correct. `Work: score candidates` fell to nothing and the cost simply reappeared under `Work: collect providers`. That is the argument for splitting a hot method with `PerfTrace` scopes *before* optimising it: the scopes cost one run and turn "this method is slow" into "this loop is slow", which is a different fix.

**`PerfTrace.Measure(label, this, log: false)` is the instrumentation to reach for.** `Profiler.BeginSample` is unconditional, so the marker appears in `profile-gameplay.txt` even with `perfTrace=false`; `log: false` keeps it out of the console. Critically, adding a scope also *splits the attribution*: a managed method called from `Update` gets no `[Invoke]` marker of its own, so without a scope its cost hides inside `Update`'s self time — which is why `WorkerBrain.Update` looked like a 31.8 ms/frame mystery while it was really `TryAcquireTask` underneath it.

#### The region simulation system is NOT a drop-in LOD — do not wire it as a perf fix

Measured 2026-09-30, then corrected the same session. There is a whole region-based simulation architecture in `02_World/Regions/` and `02_World/Spawning/` that **looks** like the distance-based simulation LOD the project wants, and it is not.

**It is an alternative zombie MATERIALIZATION architecture, not a throttle over existing zombies.** `RegionManager.SetRegionLayer` drives `EnsureRuntimeEntities`, which calls `RegionZombieMaterializer.SpawnForRegion(region, region.zombiePopulation, …)` — and that **instantiates new zombies** (`runtimeZombieSpawner.SpawnZombie(...)`, else `Instantiate(zombiePrefabFallback, …)`), up to `maxRuntimeZombiesPerRegion = 64`. `GenerateRegionGrid` seeds each region with `zombiePopulation = Random.Range(8, 35)` over a 4×4 grid. `Abstract` runs the reverse: `ConvertRegionRuntimeToData` **returns the zombies to the pool**.

So enabling it would spawn 8–35 zombies into every region within 80 m and again within 80–250 m, *alongside* the `ZombieManager` that already spawns them — a large regression, not a win. It would not even work reliably: `RegionZombieMaterializer`'s `runtimeZombieSpawner`, `defaultZombieType`, `zombiePrefabFallback` and `runtimeParent` are all `[SerializeField]`, so an `AddComponent`'d instance has them null and `SpawnSingle` returns null after the first attempt.

**What IS real and IS worth having** is the second half: `RegionManager.ConfigureRuntimeEntity` shows the intended reduced-mode recipe (animators off, rigidbodies kinematic, `NavMeshAgent` off, `reducedLayerBrainTickInterval` 1 s vs the 0.4 s baseline) and `WorldSimulationManager` carries `fullSimulationRange = 80` / `reducedSimulationRange = 250`. Treat those as a **design reference to reimplement against the live zombie population**, not as a system to switch on.

**`AITickManager` is the opposite case and should be wired.** It is fully self-contained — `ticksPerFrame` is its only field, with no serialized references to satisfy — and `ZombieController` already calls `Register`/`Unregister` correctly from `OnEnable`/`OnDisable`. The measured cost of its absence was severe: see below.

**Neither appears in any `.unity` file, and nothing `AddComponent`s either one.** `WorldRuntimeProvisioner.EnsureWorldRuntimeComponentsPresent` find-or-creates `WorldManager, RegionSystem, ChunkLoader, ChunkGenerator, ChunkCache, MapSpawner, LootSpawner, WorldEventSystem, WorldSimulationManager, ZombieManager` — and stops there.

The consequence for `AITickManager` is a real, measured cost, because `ZombieController` looks for it on a timer and can never find it:

- `EnsureAiTickManagerRegistration` sees `AITickManager.Instance == null`, falls back to `FindFirstObjectByType<AITickManager>()`, which also returns null, and sets `_nextAiTickManagerResolveAt = now + 1`. It repeats **once per second, per zombie, forever** — a scene-wide search over the 1.78 GB `World` scene. Measured: `ZombieController.OnEnable` cost **8.2 ms per zombie spawn** (435 ms over 53 spawns; 8.0 ms over 92 spawns in an earlier run), and `OnEnable` does nothing else expensive — `RuntimeAiRegistry.RegisterZombie` is a bare `List.Add`.
- Every zombie also self-ticks from its own `Update`, because `ShouldUseExternalTickScheduler()` can never return true — so the frame-spreading `ticksPerFrame = 20` budget is dead too.

Both halves are fixed by one line in the provisioner, and `AITickManager` is safe to create there because it has no serialized references to wire. `Zombera.World` already references `Zombera.AI`, so this creates no circular dependency — but note `Zombera.Core` has `"references": []`, so a component in `Zombera.AI` can never be provisioned from a file that genuinely lives in `Zombera.Core` (namespace is not assembly: `WorldRuntimeProvisioner` is namespace `Zombera.Core` but assembly `Zombera.World`).

**Measured, same 5 s settle window:**

| | fix5-sharedwork | fix5-confirm | fix6-aitickmanager |
|---|---|---|---|
| settle frames | 98 | 98 | **132** |
| settle median | 38.0 ms | 35.1 ms | **31.9 ms** |
| settle **p95** | 105.5 ms | 99.8 ms | **45.4 ms** |
| `mainThreadMs` mean | 47.4 | 47.7 | **36.4** |
| frames over 50 / 100 ms | 15 / 7 | 20 / 5 | **3 / 1** |
| meanCpuMs | 59.66 | — | **44.51** |
| control: `Terrain.UpdateSplatProperties` | 5.76 ms/frame | — | **5.76 ms/frame** |

**The mechanism is exact, and it corrects the obvious reading of the before-numbers.** In fix5, `ZombieController.Update` cost 3.54 ms/frame — which looks like AI tick cost and is not. It was the same once-per-second failed search, amortised: 10 zombies × 1/s ÷ 22 fps × 8.2 ms ≈ **3.7 ms/frame**, against 3.54 measured. `ZombieController.OnEnable` was 8.2 ms × 53 spawns = a further 4.23 ms/frame. So **7.77 of the 15.15 ms/frame improvement is directly attributed** to two call sites of one doomed lookup; the remaining ~7.4 ms/frame is unattributed, though per-frame `GC.Alloc` fell from 5,557 to 4,210 and the control marker is flat.

**Verify the population before believing a "zombies got cheaper" result.** A fix that stops AI from ticking looks identical to one that makes it cheap. The check is the GC table, not the self-time table: `ZombieAnimationController.OnEnable` allocation and `Instantiate` counts must still be there. They were — 54 calls vs 37 before, i.e. *more* zombies, not fewer. The real AI tick moved into `AITickManager.Update` and is genuinely cheap (< 0.16 ms/frame, below the ranking cut-off).

#### `Object.name` ALLOCATES — order your world-scanning predicates accordingly

Two bugs in one coroutine, both found by following the byte count. `RemoveSampleBuildingGroupArtifactsDeferred` walks every transform in the world (~300k on the 130k-renderer `World` scene) applying a predicate that looked innocuous:

```csharp
if (!gameObject.name.StartsWith("Building Group", ...)) return false;   // read FIRST
if (candidate.childCount != 1) return false;                            // read SECOND
```

**`UnityEngine.Object.name` allocates a fresh managed string on every access; `Transform.childCount` is a native int that allocates nothing.** Reading the name first meant ~300k string allocations — **24,613,606 bytes in a single frame**, the largest allocation anywhere in the gameplay window, and the whole of a 425 ms frame. Swapping the two tests cannot change the match (both are pure predicates on the same object, and a candidate still has to satisfy all of them); it only changes how many get asked. Measured: **24,645,073 → 8,813,417 bytes**, i.e. ~36% of transforms have exactly one child and the rest are now rejected for free.

**The second bug was in the batching, and its name gave it away.** The coroutine had a `sampleArtifactCleanupScanBatchSize` field but yielded on `matched % batchSize == 0` — on how many artifacts were *destroyed*. Artifacts are rare, so in the normal case a scan that matches nothing ran the entire world in one frame. Bound **scan progress**, not matches:

```csharp
if (++visited >= nodesPerYield) { visited = 0; yield return null; }
```

Result, same 5 s settle window:

| | fix6 | fix7 (predicate order) | fix8 (scan budget) |
|---|---|---|---|
| `gcAllocInFrameBytes` max | 24,654,476 | 8,813,417 | **448,635** |
| `mainThreadMs` max | 425.2 | 261.8 | **79.3** |
| settle max | 424.9 | 261.0 | **79.8** |
| frames over 100 ms | 1 of 132 | 1 of 128 | **0 of 136** |
| gcAlloc mean | 239 KB | 125 KB | **61 KB** |
| control: `Terrain.UpdateSplatProperties` | 5.76 ms/frame | — | **5.72 ms/frame** |

**Be honest about what the second fix did and did not do.** It did *not* remove the scan's ~8.8 MB of name allocations — it spread them across roughly a thousand frames instead of one, so they fall largely outside a 5 s measurement window. The total work is unchanged; the *hitch* is gone, and a background cleanup nobody waits for is exactly the case where that trade is right. If you need the allocation itself gone, the answer is to stop scanning the world: these are sample artifacts, so finding them at creation time (or bounding the scan to a known parent) removes the work rather than rescheduling it. Note the scan now takes ~39 s to finish at the default 256 nodes per yield; raise `sampleArtifactCleanupScanBatchSize` toward its 2048 cap for ~5 s.

The general rule this cost two runs to learn: **when a predicate runs once per object in the world, every property read is a per-object cost, and any property that returns a `string` is an allocation.** Check the allocating read last, behind every free structural test.

#### Warm the zombie pool during the loading screen, not after joining

`ZombieManager` had two prewarm stages that disagreed about the target: `TryRunLoadingScreenPrewarmStep` filled the pool to `loadingScreenPrewarmTargetCount` (12) behind the overlay, then `PrewarmZombieSpawnerPoolDeferred` topped it up to `runtimeSpawnerPrewarmCount` (40) at 1 per frame **during play**. That top-up was 28 `Instantiate` calls — and `Instantiate` + `Instantiate.Awake` + `ZombieAnimationController.OnEnable` accounted for **6.6 MB of the 8.1 MB total gameplay allocation**, roughly 80% of it, for work that is pure warming and has nothing to do with gameplay.

The fix is to make the loading-screen step warm to the size the runtime prewarm is going to ask for anyway, so the runtime stage finds its target already met and becomes a no-op. It needs no new field and no scene edit — `loadingScreenPrewarmBudgetMs` (1.5 ms) and up to 600 frames already bound the work. Measured:

| | fix8 | fix9 |
|---|---|---|
| `navMeshAgents` at join (the census proves it) | 32 | **60** |
| gameplay allocation per 5 s | 8,108,641 B | **6,089,159 B** (−25%) |
| `GC.Alloc` calls | 96,015 | **61,146** (−36%) |
| `PrewarmZombieSpawnerPoolDeferred` | 2,501,688 B | **absent** |
| `Instantiate` / `.Awake` / `ZombieAnimationController.OnEnable` | in the top ranks | **absent** |
| `joinedMs` | 40,591 | 40,726 (**unchanged**) |

`navMeshAgents` 32 → 60 is the check that matters: it proves the extra 28 pooled zombies now exist before the player joins rather than being created afterwards, and that the join did not get slower.

#### The project could not build a player at all — editor APIs in runtime assemblies

Discovered 2026-09-30 by taking the first-ever development build. **This is the single most important fact in this file**, because it invalidates the assumption behind every measurement above: they are all EDITOR numbers, and until this is fixed there is no way to obtain any other kind.

`BuildPipeline.BuildPlayer` failed. The first pass reported **2 errors**, and because a failed assembly suppresses errors in the assemblies that depend on it, fixing that one unmasked **15 more** in the next pass. They are all one family — a `UnityEditor`-only API or an editor-only member referenced from a **runtime** assembly:

- `PlayerAnimationController.BowVisual.cs` — `AssetDatabase.LoadAllAssetsAtPath` in a method whose three *call sites* were all `#if UNITY_EDITOR`-guarded but whose **body was not**.
- `CharacterCreatorController.Portraits.cs` — `AssetDatabase` (×4) and `_editorFallbackPortraitCatalog` (×5).
- `CharacterCreatorBodyRowLayoutPass.cs`, `CharacterCreatorSliderVisuals.cs` — `_trace` (×4), an editor-only diagnostics member.
- `CityPrefabRoadNetworkBuilder.BuildingAnchors.cs` / `.Parks.cs` — nested type `CityPrefabResidentialLotBuilder.LotBuildingAnchor` and type `CityLotDecorationCatalog`, both declared inside editor-only regions.

**Why the editor never noticed, and why the play-test loop could never have caught it.** Unity makes `UnityEditor` visible to runtime assemblies *while running in the editor*, so this code compiles, plays and profiles perfectly. There are **~170 `AssetDatabase` / `using UnityEditor` references under `Assets/01_Game/`**, and the root cause is structural rather than a handful of typos: **editor tooling lives in runtime assemblies** — notably the whole city pipeline in `Zombera.World.City` and parts of `08_UI`. Only a build reports it.

**The rule to follow when adding code:** if it touches `AssetDatabase`, `EditorSceneManager`, `Undo`, `PrefabUtility`, or any type declared inside a `#if UNITY_EDITOR` region, then *every* reference needs a guard — the **declaration and the body**, not just the call sites — or the code belongs in an editor assembly (`Zombera.Editor`, `Zombera.World.City.Editor`) instead. Guarding the call site while leaving the body unguarded is the exact shape that hid this for so long.

**Build tooling now exists** — `Zombera.Editor.Build.DevelopmentBuild.Queue()` (menu: `Tools ▸ World ▸ Build — Development Player`). It runs through `EditorJobQueue`, so a slow build cannot trip the MCP retry storm, never saves a scene (it calls `SceneDirtiness.ClearForTests` instead), and writes `artifacts/build/last-build.txt` with result, size, duration and error counts. **Builds are cheap — measured 22 s and 44 s** — so treat "does it build?" as a fast check that belongs in the loop, not a rare ceremony.

**Builds go to a STABLE path, and that is load-bearing.** `Queue()` writes to `artifacts/build/player/` (overwriting in place); `Queue(false)` — menu `Build — Development Player (timestamped copy)` — writes to `artifacts/build/<buildId>/` when two builds must coexist. A timestamped folder per build is the wrong default for two measured reasons:

- **Windows Defender prompts on every build otherwise.** Both the firewall and SmartScreen decide **per full executable path**, and a Unity *development* player opens a UDP socket at startup (`Player connection ... Started UDP target info broadcast`), which is what raises the firewall prompt. A new folder per build means a new path per build, so any rule you accept stops applying to the next build. One stable path means one prompt, once, forever.
- **The shader cache stays warm**, which removes the "discard the first player run after a build" hazard above: 34.25 s on the first run of a build against 20.60 s on the second run of the *same* build is a cold GPU/driver cache keyed to a path that had never been used before. It also stops every build from leaving another ~4.9 GB on disk.

**Never edit a `.cs` file while a build is running.** Measured: doing so makes `BuildPipeline.BuildPlayer` return a default summary and the job fails in ~1.5 s with `build result=Unknown` and no `buildSeconds` line — which reads like a mysterious build failure rather than self-inflicted. Wait for `running=false` in `artifacts/jobs/last-job.txt` first.

**A built player needs to be drivable, and now is.** `GameManager.CommandLine.cs` adds four opt-in switches, all completely inert without the arguments: `-zomberaAutoStart` (sets `autoStartSessionForTesting`, which `PlayTestHarness` can only do in the editor), `-zomberaRunSeconds=N`, `-zomberaProbe=<halfres|noshadows|nodetails>` and the standard `-profiler-enable`. `-zomberaRunSeconds` makes the player sample the load as frames, report `[BuildReport] reachedPlayingAtStartupSeconds=`, then sample a frame window and quit itself — so a build run terminates without anyone killing a process. Drive it with `scripts\Run-BuiltPlayer.ps1 -BuildDir <dir> -RunSeconds 20 [-ProfilerEnable] [-Probe halfres]`, which launches **through Explorer** for the same reason the editor restart does.

**`Gfx.WaitForPresentOnGfxThread` DOES NOT EXIST in this Unity build, and `-profiler-enable` will not conjure it.** Measured: the switch *was* passed (verifiable in the generated `launch-player.cmd`), and `ProfilerRecorder` came back `Valid == false` for all four candidate marker names. The player log explains why — `GfxDevice: creating device client; kGfxThreadingModeClientWorkerJobs`. That present-wait marker belongs to the older render-thread model. **Use `FrameTimingManager.GetLatestTimings` instead**; it is the player-only route and it works. Do not spend another cycle on marker names.

#### The player baseline, and the finding that reframes the optimisation work

Measured 2026-09-30 on development build `20260930-134451`, warm runs at 1920×1080:

| Quantity | Value | Reading |
|---|---|---|
| `reachedPlayingAtStartupSeconds` | 20.6–23.8 s | editor was ~40 s, so **~20 s of the editor load was editor-only overhead** |
| `loadShape` | 72–74 frames, **one of them 10.1–15.5 s** | the load is still one giant blocking native frame |
| loading stages, summed | **~3.7 s** | `Players` 2.8–3.5 s, `Nav Mesh` 0.17–0.58 s, Terrain 0.00, Zombies 0.00 |
| `meanFrameMs` | 32.4–34.7 ms (30 fps) | vsync-pinned: **29.5 ms of real work, rounded up to a 2 × 16.67 ms boundary** — see the uncapped row |
| `frameTiming` (32-frame tail) | `cpuMs` 27.0–27.3, **`gpuMs` 24.3–24.4** | |
| | `mainThreadMs` 20.0–20.7, `renderThreadMs` 2.7–2.8, `mainThreadPresentWaitMs` 6.6–7.0 | main-thread *work* is only ~13 ms |

**Uncapping the window barely moved the frame — 32.4 → 29.5 ms — and that is the informative part.** The gap between the vsync-pinned and uncapped numbers is only ~3 ms, so the 33 ms was **not** a refresh floor hiding a fast frame; it was a genuinely ~29.5 ms frame (34 fps) that vsync rounded up. Do not read a vsync-shaped number as "fast but capped", and do not read the uncapped one as a different regime — they are the same frame.

**`gpuMs ≈ 24.3 ms` on a 29.5 ms frame, with the main thread busy only ~13 ms of its 20 ms and present-waiting 7 ms.** So the GPU is the larger half and the main thread is not the limiter — but note what this does *not* yet say: it does not say *what* the GPU is doing. Attributing that is a separate measurement, and the first attempt to make it produced a wrong answer (see the probe warning below).

**Consequence, and it is a correction to the loop that produced everything above:** the CPU work that removed 400 ms hitches (`WorkManager` sharing, `AITickManager` wiring, the `Object.name` predicate order, the scan budget) was real and worth keeping — those were stalls a player feels. But **none of it can raise the frame rate**, because the main thread is not the limiter. Further frame-rate work has to reduce GPU cost: terrain rendering, realtime shadows, post-processing, render scale, or the renderer count. Verify any GPU claim against `gpuMs`, never against `meanFrameMs`.

Two further measurements to read the same report correctly:

- **The loading stages are not the load.** They total ~3.7 s of a 20.6–23.8 s load. ~17–20 s is scene load and activation around them. Optimising a stage is optimising a rounding error; only the scene itself moves this number.
- **`NavMesh` is 0.17–0.58 s in the player and is rebuilt from scratch every run** (`hasAnyBakedTiles=False` → `pendingTileBakes=7` → `hasAnyBakedTiles=True`, `cachedTileHits` 2–3). The editor had cached tiles. It is cheap enough that it is not worth chasing.

#### A black screen in a built player is UI until proven otherwise

Measured 2026-09-30. The development build loaded, drew the HUD, rendered at 30 fps, and showed a **black viewport**; the same scene in editor play mode showed the world. Every number in the frame report looked healthy, and the healthy numbers were the trap: 28 ms frame, 21.7 ms of it GPU, **814 visible renderers with every shader supported** — all consistent with "the world is drawn", and it was.

The cause was an **orphan full-screen UI panel** covering the viewport, not a rendering fault:

- `BootSplashCanvas` — a two-object `DontDestroyOnLoad` hierarchy (a Canvas and one opaque `Background` `Image` at rgb 0.02) living in `Boot.unity`, with **no scripting owner**. Unity resolves overlay canvases by `sortingOrder`, and this one is **-100**: below `WorldHUDCanvas` (10) and below `MouseClickPulseOverlay` (100). So it draws *over the 3D camera* and *under the HUD* — which is exactly why it reads as "the game is black" rather than as an overlay. There is no edge to see against the interface; the HUD stays perfectly legible on top of the black.
- It *was* dismissed, but only from `MainMenuController.Start()`. Every path that skips the main menu — `-zomberaAutoStart`, a direct scene load, a save restore — left it standing. The dismissal now lives in `LoadingScreenOverlay.DismissBootSplash()`, is called from `GameManager.WorldSession` right where the loading screen comes down, and `MainMenuController` delegates to the same method so the name constant has one owner.

**The instruments that found it, all in the player report** (`-zomberaRunSeconds` only, so a shipped player is unaffected):

| Line | What it answers |
|---|---|
| `renderVisibility total/enabled/visible` | `Renderer.isVisible` counts what survived culling. **visible > 0 + black screen = the geometry is drawn**, so the fault is not the camera, the culling mask, or activation |
| `shaders behind the VISIBLE renderers … =renderers/unsupported` | `Shader.isSupported` per distinct shader. Any non-zero `unsupported` is geometry that draws black *because of its shader* |
| `overlay canvas #N '<name>' sortingOrder=… fullScreenElement='<child>' rect=WxH activeSelf=… components=…` | Names any full-screen overlay panel, with its sorting order relative to the HUD |
| `cameras enabled=… main=…` + one line per camera | catch a display camera that is disabled, has `cullingMask=0`, or renders to a `targetTexture` |
| `screenshot=<path> written=True` | The answer to "is the world on screen?" as an artefact, not a description. `ScreenCapture.CaptureScreenshot` is asynchronous, so the report yields 5 frames before quitting or the file is never written |

**Narrow an overlay with `-zomberaProbe=noui:N`** — disable the Nth screen-space-overlay canvas only — instead of editing code. Disabling all of them (`noui`) is what turned "black screen" into "a fully rendered world" in one run.

**The same `/Assets/Resources` gap caused three separate mysteries.** `Assets/Resources` was **empty** in this working copy — not gitignored, and with **nothing ever tracked under it** — while the runtime loads a dozen configs and folders from it. `Resources.Load` cannot see `Assets/02_Shared/ScriptableObjects`, so every one of those loads returned null in a build and nothing said so. That is one root cause behind:

- **an empty world**: `WorldManager.RuntimeReferences` enables the streamed city builder only when its catalog has valid entries, and `WorldBuildingMaterializer` warned `Missing IBuildingArchetypeResolver; building views will not materialize`. Two halves were needed — the resolver had to exist in a player (it did not: `EditorAssembledBuildingArchetypeResolver` is `#if UNITY_EDITOR`, so nothing in a build implemented `IBuildingArchetypeResolver`) and the catalog had to be reachable (it was not).
- **a loading screen with no images**: the slideshow loads `Resources/Art/Title_LoadingImages` in a player, while the editor quietly finds `Assets/02_Shared/Art/Title_LoadingImages` through `AssetDatabase`. The runtime warning says so: *"No loading images found in Resources … Falling back to black background."*
- **a rebuilt NavMesh every run**: the tile cache loads through `Resources.Load<NavMeshData>`, which is why the player reported `cachedTileHits=0` / `hasAnyBakedTiles=False` against a warm editor.

**`Zombera.Editor.Build.RuntimeResourcesBake` now runs inside `DevelopmentBuild.Run`, before `BuildPipeline.BuildPlayer`**, and reports as `runtimeResourcesBake=` in `last-build.txt`. It regenerates the generated catalog and copies the authored assets and folders into the exact `Resources.Load` paths, idempotently (delete then copy), and **names anything it could not bake** instead of skipping it silently. Doing it in the build job rather than by hand is the point: a hand-copied asset is a fix nobody can reproduce, and its failure mode is a silently empty world.

Two traps in that bake, both already paid for:

- **The similarly-named asset is not the same asset.** `02_Shared/ScriptableObjects/StreamedCityCatalog.asset` holds **17** entries; the catalog generated in place by `StreamedCityBuilderQuickTool` holds **26**. Copying the first over the second is a silent downgrade, so the catalog is *regenerated* (through its menu path, because `Assets/Editor/CityPipeline/` carries its own asmdef and `Zombera.Editor` already references it, making a direct reference circular) while everything else is copied.
- **`AssetDatabase.CopyAsset` works on assets, not folder trees.** The loading slideshow needs a per-file loop.

**Resolved, with two traps worth keeping.** Those 2 layout errors — and the on-screen dev-build console they raise, which is a symptom and not a system — come from a genuinely editor-only component baked into `World.unity`. `EditorOnlySceneStripper` (`IProcessSceneWithReport`) strips it at build time instead, because `World.unity` is a **binary** 1.78 GB scene: hex-GUID greps find nothing in it (only the class name appears, as a `Namespace::Type` string) and re-saving it is the wrong tool. Missing `Shader.Find`-only shaders are fixed by adding them to **Always Included Shaders** — and that list must be edited THROUGH Unity (a `SerializedObject` on `ProjectSettings/GraphicsSettings.asset`), never on disk: measured, a hand edit was silently discarded because Unity rewrote the file during the next build.

#### Two measurement hazards that will fabricate a result if ignored

**1. Discard the first player run after a build** — a cold page cache for the freshly written 1.78 GB scene. Measured: 34.25 s against 20.60 s for the second run of the *same* build. It looks exactly like the change you just made, so run once and throw that number away.

**2. Measure with vsync OFF, or you cannot see a win at all.** Shipped settings are `vSyncCount=1, targetFrameRate=0`, and on a refresh-quantised frame the GPU can shed 8 ms of work while the report still says 33.3 ms — every win smaller than one refresh interval is invisible, which is the regime this work is in. The report uncaps the sample window only (reachable solely through `-zomberaRunSeconds`, so a shipped player is unaffected) and restores pacing afterwards.

**Attribute a GPU hypothesis with `-zomberaProbe=`, not by editing code between runs.** `halfres` scales the render buffers to 0.5×0.5 (`ScalableBufferManager.ResizeBuffers`) — a large `gpuMs` drop means the cost is pixel/fill-rate bound; `noshadows` disables realtime shadows; `nodetails` zeroes terrain detail distance and density. Each probe logs a note describing what it actually changed, so a typo in the probe name shows up as `UNKNOWN probe` in the report rather than as a silent no-op that reads like "no effect".

