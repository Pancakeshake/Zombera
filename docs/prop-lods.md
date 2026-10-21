# Modular building props — LOD and performance

**Status:** applied. 606 prop prefabs under `Assets/02_Shared/Prefabs/Props_Per_Room/` carry a measured cull
`LODGroup`. Everything below is measured, not estimated; the reports are the source of truth.

| Artifact | What |
|---|---|
| `artifacts/prop-lod-audit.txt` / `.csv` | the audit and its per-prop table |
| `artifacts/prop-lod-authoring.txt` | what the authoring pass wrote |
| `artifacts/prop-lod-verify.txt` | live cull distances + renderer diagnosis |
| `artifacts/prop-lod-render-check.txt` | pixel proof that props still draw |
| `artifacts/prop-renderer-split.txt` | renderer/mesh/material shape of the heaviest props |
| `artifacts/prop-merge-saving.txt` | exact size of the un-done intra-prop merge |
| `artifacts/prop-animatable.txt` | proof the props are pure render plumbing |

## The measurement that made this work necessary

| | before |
|---|---|
| props with an `LODGroup` | **0 / 606** |
| assembled modular buildings | 50, **23,508 renderers**, 6.19 M triangles per instance |
| props a typical building carries | **30 instances → 76 renderers** (~16% of the building's renderers) |
| props with **non-readable** meshes | **601 / 606** |
| distinct materials across the props | 137 (105 instancing on, 32 off) |

## Why the chain is one level, and why there is no decimated mesh

Two decisions here look like omissions and are not.

**No low-poly level.** A separate simplified mesh requires `ModelImporter.isReadable` on the source model. The
project has already priced that trade in [`load-time-budget.md`](load-time-budget.md): it costs build size,
reimport time, and — for a mesh that *survives* the optimisation — a runtime CPU-side copy. Here it would buy
the least valuable level there is, because props are read from **inside a room at 1–20 m**. A
half-resolution chair is not where the frame time goes. The earlier draft of this tool built a shadow-off
level by *cloning* every renderer, which would have written a second copy of all **22,550 renderer
references** in the assembled buildings. `load-time-budget.md` measures object count as the load cost
(~22 µs/object), so that trade was refused.

**One level, not a shadow chain.** `Renderer.shadowCastingMode` is per-renderer, not per-LOD, so switching
shadows off at distance genuinely requires duplicated renderers — see above. Reusing the *same* renderer array
at two LOD levels, which is the alternative, pins the prop to whichever level is active and is therefore not a
LOD at all.

What is authored is the shape the project already runs and has measured: `CitySmallPropCullTool` puts a
single-level cull `LODGroup` on every fence, lamp, sign, bench and tree, and `load-time-budget.md` records
that *removing* those groups took the visible-renderer count from **1,900 to 3,173** — i.e. the single-level
chain **is** the distance-culling mechanism. Props had none of it.

## What was written

```
LOD0  full geometry, shadows on     — the range a player reads the prop at
LOD1  CULLED                        — past 60 m
```

**60 m is not a guess.** It is the project's own interior cull distance, already shipped as
`BuildingProxyBaker.InteriorCullMeters`, where the whole building interior is discarded because interiors stop
being legible through doors and windows. A prop that outlives its own building's interior would be drawn for
nobody.

**Thresholds are solved, never copied.** A LOD threshold is a fraction of the object's *own* bounds, so one
number cannot express one distance — the project measured a shared `0.02` culling a 1.5 m car at ~130 m and a
9.57 m lamp at ~828 m, a 6.4× spread from the same constant. Every threshold here is solved per prop through
`CitySmallPropCullTool.ResolveCullThreshold`, which also divides `QualitySettings.lodBias` back out (the game
runs it at **2**) so the achieved distance is the distance asked for.

```csharp
PropLodAuthoringTool.Queue(root, dryRun)     // dry run reports and writes nothing
```

Idempotent: the level count and threshold are a pure function of the prop's geometry, so a re-run reports
`already correct` and saves nothing.

## Verification

| Check | Result |
|---|---|
| coverage | **606 / 606** props have a root `LODGroup`; 0 lost one |
| live cull distance | 40 sampled props, **all cull at 60.0 m**, **0 out of band** (±25%) |
| pixels | 12 rendered, **12 drawn**, **0 invisible** (background confirmed in frame, so a black render cannot read as a pass) |
| inheritance | **0** props had a pre-existing chain, so none was skipped |

Bounds sizes span 0.13 m to 5.29 m and the solved thresholds span `0.0046` to `0.0746` — the spread is the
point: one constant could not have produced any of them correctly.

## Two findings worth recording

**The proxy swap is one-way, which is what makes the cull real.** `StreamedCityBuildingProxySwap` replaces a
building's proxy with the full prefab once a unit comes within **10 m**, sets `_swapped = true`, and has **no
reverse path**. Every building the player has ever approached therefore keeps all of its props for the rest of
the session, at any distance. Before this change that geometry was unculled at every range.

**The re-save normalises each variant's root name to its file name.** 540 props had a root name that disagreed
with their file name (`Chair01` in `Chair01 Variant.prefab`); Unity's
`LoadPrefabContents`/`SaveAsPrefabAsset` round trip rewrote the name to match. This is **safe** here because
prop identity is resolved by **GUID first, then prefab file name** — `RoomPropPlacementTool.ResolveProp`, and
`RoomPropMeasure` sets `prefabName` from `Path.GetFileNameWithoutExtension` — never from the root GameObject's
name. It also makes the two agree, which is what the code already assumes.

## What was considered and rejected

| Idea | Why not |
|---|---|
| Decimated LOD meshes | needs a read/write flip on 601 source models; props are read at 1–20 m. See above. |
| Shadow-off LOD level | per-renderer property, so it needs the renderer set duplicated. |
| `StaticBatchingFlags` on the props | static batching pins a level, defeating the LOD. Verified moot anyway: every building and prop prefab has `m_StaticEditorFlags: 0`. |
| Enabling GPU instancing on the 32 materials that lack it | under URP the **SRP Batcher** wins over instancing whenever the shader is compatible, so this is a no-op for most of them. 105 of 137 already have it on. |
| Intra-prop sub-mesh merge | **measured, safe, and deliberately not done** — see below. |

## The intra-prop merge: measured, safe, not done

`artifacts/prop-merge-saving.txt` sizes it exactly, and `artifacts/prop-renderer-split.txt` shows what the
mergeable props actually are:

```
props with >1 renderer       : 240
  ...MERGEABLE (1 mat, N meshes): 179      renderers 685 -> 179
RENDERERS SAVED ACROSS LIBRARY : 506
  per building (30 props/bldg) : 25.0  =  5.33% of ~470 renderers
                                       = 32.96% of the ~76 PROP renderers
```

The mechanism is real: `Dresser_189x052x120_Black` is **one body mesh plus nine distinct drawer meshes**, all
sharing one material — ten draw calls that a sub-mesh combine collapses to one. And it is **safe**: every one of
the 606 props is pure render plumbing, with **0 Animators**, **0 scripts**, **0 skinned meshes**, and the only
non-render components in the whole library being 161 `CapsuleCollider` + 4 `MeshCollider` on socket markers
(`artifacts/prop-animatable.txt`). Nothing animates or scripts a child, so merging cannot change behaviour.

**It is not done because its payoff is the wrong currency.** A merge reduces *draw calls* — CPU work. This
project has measured that its frame is **GPU-bound**: `gpuMs` was ~24 ms of a ~29.5 ms frame while the main
thread was not the limiter, and the CPU work that removed 400 ms hitches *left the frame rate unmoved*
([`playtest-loop.md`](playtest-loop.md)). Adding ~1 ms of main-thread headroom to a GPU-bound frame at the cost
of rewriting 179 prefabs and re-authoring every LOD is not a trade to make on faith.

**It is one job away when the frame work starts.** If prop draw calls ever show up in a profile, the merge is
the next step: run it, then re-run `PropLodAuthoringTool` (idempotent, and it rebuilds each chain against the
new renderer set), then A/B against `gpuMs`. Do not credit it with a frame win before that measurement —
that is the exact error [`load-time-budget.md`](load-time-budget.md) exists to prevent.


## Remaining opportunity, honestly sized

Props are ~**76 of ~470 renderers** on a typical building (~16%). The cull removes them past 60 m; it cannot
reduce what is drawn at 1–20 m. The larger share of a building's renderers is the modular kit itself, and the
largest lever on the GPU-bound frame is recorded in [`playtest-loop.md`](playtest-loop.md): realtime shadows,
terrain, post-processing, render scale, renderer count — verify any GPU claim against `gpuMs`, never against
`meanFrameMs`.

## Reproducing

```powershell
# audit (read-only)
unity command run_script --project-path A:\Zombera --file AgentScripts\QueuePropLodAudit.cs --entry AgentScripts.QueuePropLodAudit.Run
# author (dry run first)
powershell -File scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\queue-prop-lod-dryrun.cs
powershell -File scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\queue-prop-lod-apply.cs
# verify
powershell -File scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\queue-prop-lod-verify.cs
powershell -File scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\queue-prop-lod-rendercheck.cs
```
