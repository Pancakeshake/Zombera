# Load-time budget — why a built player takes ~14 s to reach Playing

Measured 2026-09-30 on development builds at 1920×1080, warm runs, AMD RX 6600 / Ryzen 9 3900XT.

## The question

The player loads **one character into a premade world**. It should not take ~14 seconds. This document is
the attribution, and the reason the obvious fix for it does not work.

## Where the time is NOT

Three candidates were eliminated by measurement before any optimisation was attempted.

| Candidate | Measured | Verdict |
|---|---|---|
| Zombera's own loading stages | **0.48–0.55 s total** (`Players` 0.37–0.43, NavMesh 0.05–0.18, Terrain 0.00, Zombies 0.00) | Not the problem. The one-character change already took `Players` from 2.8–3.5 s to 0.4 s. |
| Reading the scene from disk | 1,782 MB in **0.45 s** (~3,970 MB/s) | Not the problem. The 1.78 GB file size is a red herring; it reads in under half a second. |
| Our code in general | `loadShape frames=51 managedSeconds=13.6`, one frame of ~7 s | Not the problem. The cost is Unity constructing the scene. |

So ~13 of the ~14 seconds is Unity deserializing, constructing and activating the scene, and it happens
**before the first line of Zombera loading code runs**.

## What the shipped scene actually contains

`BuildSceneShaper` censuses every scene as it is built, into `artifacts/build/scene-shape-<scene>.txt`.
These are the numbers a *build* serialises — not the editor's open scene, which counts differently and
disagrees.

```
scene = World
gameObjects = 249,267   (inactive = 770)
renderers   = 130,178   (all active; 0 skinned)
meshFilters = 129,012
lodGroups   =  78,937
colliders   =  73,137   (mesh = 66,208, box = 4,513, terrain = 144)
terrains    =     144
behaviours  =  21,114
```

**Only ~1,900 of the 130,178 renderers are visible at the spawn point.** 98.5% of what loads is not on
screen when the session starts.

## The model

Three builds of decreasing content, each measured on warm runs (see "Hazards" for why run 1 is discarded):

| Build | GameObjects | Renderers | Load |
|---|---|---|---|
| baseline (no shaping) | 249,267 | 130,178 | **13.8 s** |
| − all `SM*` mesh objects | 87,449 | 39,515 | **11.6 s** |
| − the entire city (`CityNamedAreas`) | 64,754 (−74%) | 35,507 (−73%) | **9.8 s** |

A line through the baseline and the city-stripped run:

```
load ≈ 8.3 s fixed  +  22 µs per GameObject
```

Two consequences, and they are the whole point of this document:

1. **Removing 74% of the objects buys only ~4 s.** The exchange rate is terrible.
2. **Removing *every* object would still leave ~8.3 s.** The fixed cost is not the object count, and no
   amount of object reduction reaches it.

## What does NOT work, and why

### Disabling objects, disabling renderers, or moving content out of range

**An inactive GameObject in a scene is still deserialized and still constructed.** `SetActive(false)`
skips `Awake`/`OnEnable` only. The object, its Transform, its MeshFilter and its Renderer are all built at
load. Disabling content to save load time cannot work; the content has to not be in the loaded scene.

The same applies to `Renderer.enabled = false` and to `LODGroup` culling: they are all post-load.

### Billboards and impostors

Billboards are the right fix for the **frame**, not for the **load**. An impostor still has to exist to be
drawn, and existing is what costs the 22 µs. Billboarding the far city reduces `gpuMs`; it does not reduce
`reachedPlayingAtStartupSeconds` by one millisecond.

### Stripping colliders and LODGroups

Measured, and **inconclusive**: 72,993 colliders + 78,937 LODGroups removed gave a warm run of 16.4 s
against a baseline of 13.8 s — slower, which is impossible, so the result is inside the noise band and the
effect is unmeasured rather than zero.

There is also a reason not to pursue it. Removing the LODGroups took the visible-renderer count from
**1,900 to 3,173**, because the single-level `LODGroup`s on fences and lamps *are* the distance-culling
mechanism (`SM_Fence_modular_D Variant size=4.00m levels=1 -> culls at 150m`). Stripping them is a load
measurement only; shipping it would cost frame time.

## Method

`DevelopmentBuild` builds go through `Zombera.Editor.Build.BuildSceneShaper`, an `IProcessSceneWithReport`
that censuses each scene and applies `artifacts/build/scene-shape.txt`:

```
strip-family:<Prefix>       destroy GameObjects whose name starts with <Prefix>
strip-type:<Full.TypeName>  destroy every component of that type
strip-colliders             every Collider except TerrainCollider
strip-lodgroups             every LODGroup
```

Three properties make this the right tool for the question:

- **The scene asset is never touched.** `World.unity` is a 1.78 GB BINARY scene and a scene save is the
  operation this project has repeatedly been burned by. The strip applies to the copy Unity serialises
  into the player.
- **An absent plan file strips nothing**, so the undo is deleting the file.
- **Every build writes a before/after census regardless**, so a shaped build always states what it removed
  and a rule that matched nothing prints a `0` rather than disappearing.

## Hazards — both cost a wasted cycle to learn

1. **The first player run after a build is 2–6 s slower** than the runs that follow it — a cold page cache
   for a freshly written 1.7 GB `level3`. Measured on *identical* content: 15.75 then 13.99, 14.36 then
   13.81 and 13.82. **Discard run 1, and never compare a run 1 against a run 2.** An earlier baseline of
   19.89 s was a run 1 and overstated the load by ~40%.
2. **A queued build runs the assembly Unity last *compiled*, and editing a `.cs` on disk does not
   recompile it.** `DevelopmentBuild.Queue()` does not force a script compile, and — measured —
   `AssetDatabase.Refresh()` **does not pick the change up either**. The build then succeeds while
   silently running the previous code. Measured: **seven builds in a row** reported
   `strip-type ... removedComponents=0` for a rule that had already been rewritten, and the census carried
   the old `removedComponents=` line format rather than the new `resolved=` one.

   What actually works is forcing the import of the specific files:

   ```csharp
   AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);   // per changed .cs
   AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
   ```

   **Detect it, do not trust the build.** The compiled symbol is evidence the build cannot fake. Read the
   assembly and search it as **UTF-16** — managed string literals are UTF-16, so an ASCII `findstr` on a
   DLL finds nothing and looks like proof of absence. Search at **both byte offsets**, because a PE file
   decoded as UTF-16 from offset 0 only aligns half the metadata heap and the rest reads as garbage — a
   string that is present then reports as missing, which is the same false negative in a new costume:

   ```powershell
   $b = [IO.File]::ReadAllBytes($dll)
   $even = [Text.Encoding]::Unicode.GetString($b)
   $oddB = New-Object byte[] ($b.Length - 1); [Array]::Copy($b, 1, $oddB, 0, $b.Length - 1)
   $odd = [Text.Encoding]::Unicode.GetString($oddB)
   ($even + $odd).Contains('some string literal you just added')   # False => old code is being built
   ```

   Compare the source's `LastWriteTime` against the assembly's: if the source is newer than the DLL,
   nothing has been compiled.

## The plan

Two tracks. Neither alone reaches "a few seconds".

### Track A — the fixed ~8.3 s

Unidentified, and now the biggest prize. Prime suspect: the **144 Terrains**, which are also the dominant
*runtime* cost in this world (`noterrain` measured 29.4 → 12.3 ms/frame, and
`Terrain.UpdateSplatProperties` runs 5.7 ms/frame as the drift control). If terrain is confirmed, the fix
is terrain streaming by distance — which would help the frame at the same time as the load.

**The terrain measurement is one build away and the tool is ready.** It was attempted four times and
returned `removedComponents=0` each time for a different reason, all four of which are now fixed or
understood:

- the rule searched `MonoBehaviour` only, and `TerrainCollider` is not one;
- the replacement `GetComponentsInChildren<Component>` search also does not surface native components —
  the rule now binds the generic method to the resolved type instead, and reports `resolved=` so a
  failure to resolve can no longer masquerade as "nothing was there";
- the edits were not compiled (see hazard 2 above);
- the build queued after the fix never actually started — the MCP call failed for real rather than
  cosmetically, and the waiter accepted the *previous* completed job because it only checked
  `running=false` **without first confirming the job id had changed**. A waiter must capture the current
  `buildId` before queueing and wait for a *different* one.

To run it, write `artifacts/build/scene-shape.txt` containing `strip-type:UnityEngine.TerrainCollider`,
force an import of the shaper, build, and run the player twice (discard run 1). The plan file is deleted
between experiments on purpose: with it absent the shaper strips nothing, and a live plan that reaches a
normal build would ship the measurement.

### Track B — the ~4 s that is object count

The city is 74% of the objects and ~4 s. Two options were considered:

- **Partition the city into cell scenes and load them by distance.** The correct architecture for the
  stated design, and the only approach that removes objects from the load entirely.
  `WorldStreamedCityBuilder` exists but is **off** (`enableStreamedCityBuilder = false`, and the class is
  `abstract`), so today the baked city is all there is.
- **Merge static meshes per spatial cell** — chosen, because it is the only one that attacks *both*
  numbers: 130,178 renderers share just **5,338 distinct meshes**, so the scene is mostly duplicate
  objects, and the same duplication is what produces the 4,074 draw calls behind the GPU-bound frame.

`StaticMeshMerger` implements it, driven by `merge-report` / `merge-meshes` / `merge-cell-metres:<n>` in
the same plan file. Batches are keyed by **(cell, material)** and combined with `CombineMeshes` into one
object per batch, capped by a vertex budget so a batch never exceeds `IndexFormat` limits.

#### REFUTED — per-cell mesh merging makes the load ~7.8 s SLOWER and doubles the build

Measured end to end, A-B-A interleaved on the same 15 s window, same content otherwise:

| build | size | warm load |
|---|---|---|
| unshaped | 5.0 GB | 15.51 / 16.21 s |
| **merged** (73,146 renderers → 3,946 objects) | **9.5 GB** | **22.94 / 22.26 s** |
| unshaped, reverted | 5.0 GB | 14.45 / 14.84 s |

**A ~7.8 s regression, and the build grows 5.0 → 9.5 GB.** The mechanism is not subtle and it is the whole
lesson:

**Merging DUPLICATES geometry that was previously shared.** The scene's 130,178 renderers are built from
only 5,338 distinct meshes, and 51,510 of them are the *same* 0.03 MB fence mesh. A shared mesh asset is
stored once and instanced; a merged per-cell batch stores its own copy of every member's vertices. So
merging trades one asset reference for thousands of copies, and the player then has ~4.5 GB more mesh data
to read and deserialize. `worstFrameMs` rose 8,236 → 12,902 ms — the single blocking load frame got longer,
which is exactly what deserialising more mesh data looks like.

The object reduction was also smaller than forecast: **19,926 objects, not ~69,200**, because the safety
rule kept 49,274 of the 73,146 source GameObjects (they carry colliders, children or other components) and
stripped only their renderer. Colliders were preserved exactly — 73,137 before and after — but so were the
objects, which was the entire point of the exercise.

**What should have caught this without a build.** The duplication is arithmetic, not a runtime surprise:
compare the total vertices in the proposed batches against the total vertices of the distinct meshes they
come from. Here 51,510 instances of one small mesh became 51,510 copies of it. A dry run that reported
*that ratio* would have rejected the merge in the editor, with no build, no 4.5 GB, and no revert. Any
future variant of this idea must report predicted vertex duplication before it is allowed to run.

**What survives.** The per-object cost really is ~22 µs and the renderer count really does drive the load —
`renderers` fell 130,178 → 57,032 and that is a real change in what the player constructs. It is simply
outweighed by the extra bytes, so the conclusion is not "object count does not matter" but "reducing it by
duplicating geometry is worse than not reducing it".

**And the editor-side probe now catches it before a build.** `merge-forecast` (see below) run against the
open World scene reports, in about thirty seconds and with no build:

```
merge candidates=83298
forecast: batches=4060  renderersInThoseBatches=73622
geometry: mergedVertices=83,666,205  distinctSourceVertices=464,536  duplicationRatio=180.11
  addedVertices=83,201,669
VERDICT: REJECT (180x)
  x51435  250 verts each  .../Fence_modular/SM_Fence_modular_D.fbx
```

`addedVertices` of 83.2M at roughly 32 bytes/vertex predicts ~2.7 GB, against the 4.5 GB actually measured
(the rest is indices and the extra attributes) — the right order of magnitude from arithmetic alone. This
is the loop that should have existed first: **content questions answerable in the editor in seconds,
reserving the build for the one thing only a build can measure, the load time.**

**The fences are the GPU-instancing case, not the merging case.** 51,510 instances of a single mesh is what
instancing exists for: it keeps the sharing, needs no readable meshes, no re-import, and no extra bytes,
and it collapses the draw calls. That is the tool for this content. It does nothing for load time.

#### It cannot merge everything, and that is the finding that shapes it

**`Mesh.CombineMeshes` cannot read a non-readable mesh.** Measured across the project's model files:

```
model files with a meta        : 1898
  isReadable: 1  (READABLE)    :  434
  isReadable: 0  (NOT readable): 1464      <- 77%
```

Everything built from an imported FBX — fences, lamps, trees, parked cars — is unmergeable as it stands.
The **building proxies are not in that group**: they are baked `Mesh` assets (26 of them, up to 47 MB),
not imports, and buildings are the single largest block in the scene. So the merge covers the biggest
family first and reports the rest.

Making the remaining 1,464 readable is possible (`isReadable: 1` per model meta) but it is a real cost,
not a formality: Read/Write keeps a CPU copy of the mesh in the player as well as the GPU copy. Meshes
whose renderers get merged away stop being referenced and so stop being loaded, but any mesh kept by an
object we preserve pays that memory for the life of the player. **Decide that on measurement, not
enthusiasm.**

#### Two deliberate restrictions, both about not breaking things

- **Only objects that are nothing but render plumbing are destroyed.** An object is removed outright
  solely when it has no `Collider`, no children, and no component beyond Transform / MeshFilter /
  MeshRenderer / LODGroup. Everything else keeps its GameObject and loses only its renderer — so
  collision, gameplay components and hierarchy survive the merge by construction.
- **Multi-level `LODGroup`s are left completely alone.** Merging a LOD tree's renderers into a flat batch
  would pin it to whichever level was merged and silently defeat the LOD. The single-level groups are the
  distance-culling mechanism (`SM_Fence_modular_D … -> culls at 150m`), so they must not be flattened
  blindly either.

#### Run the dry run first

`merge-report` counts candidates and counts **exactly why each rejected renderer was rejected**, so the
size of the unmergeable group is a number before anything is destroyed. Measured on build
`20260930-183942`:

```
merge candidate renderers = 26,424          (of 130,178)
skipped: notReadable=86,589  multiMaterial=15,441  underMultiLevelLod=546  noMesh=12
forecast: batches=2,278  renderersInThoseBatches=19,063  wouldBecomeObjects=2,278
```

#### The unmergeable group is 9 files, not 1,464

The renderer count says the merge is blocked. It does not say what to do about it, so the dry run also
reports *which* meshes are unreadable — by folder, and then by exact asset:

```
notReadable: distinctMeshAssets=9 across 4 folder(s)
    81213  Assets/03_ThirdParty/GameReady3D
     3092  Assets/03_ThirdParty/AbandonedPropsPack
     2272  (no asset path - built-in or scene-embedded)
       12  Assets/02_Shared/Meshes
```

**Nine distinct mesh assets carry all 86,589 unmergeable renderers, and 94% of them come from one
folder.** That folder contains **360 model files** — of which only a handful are ever placed in the scene.
The other ~140 unreadable FBX in it are never referenced by `World.unity` at all, which is why reasoning
from the `.meta` census (1,464 unreadable models project-wide) badly overstates the work. The exact list,
by renderers carried:

```
51510  Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Meshes/Fence_modular/SM_Fence_modular_D.fbx
 7653  Assets/03_ThirdParty/GameReady3D/NYC_Buildings_Volume2/NYC_Building/Static_Meshes/Foliage/SM_Tree_C.fbx
 7413  .../Foliage/SM_Tree_B.fbx
 7356  .../Foliage/SM_Bush.fbx
 7281  .../Foliage/SM_Tree_A.fbx
 2720  Assets/03_ThirdParty/AbandonedPropsPack/Mesh/SM_WreckedCar.fbx
  372  Assets/03_ThirdParty/AbandonedPropsPack/Mesh/SM_Bench01.fbx
    8  Assets/02_Shared/Meshes/Roads/Tunnel/SM_Tunnel_Portal.fbx
    4  Assets/02_Shared/Meshes/Roads/Tunnel/SM_Tunnel_Mid_10m.fbx
```

**One 0.03 MB FBX is 51,510 renderers — 40% of the entire world.** Seven files carry 84,305 of the
86,589. So the fix is seven `ModelImporter.isReadable` flips (or seven baked meshes), not a project-wide
re-import. The report lists the asset paths for exactly this reason: that list *is* the work.

#### A trap in reading that list: the trees cannot be merged even once they are readable

Recall the skip order — `noMesh` → `notReadable` → `multiMaterial` → `underMultiLevelLod`. The trees are
rejected as **notReadable**, so they never reach the LOD test, and `underMultiLevelLod` reads a misleading
546. Make `SM_Tree_A/B/C` and `SM_Bush` readable and they become *readable renderers under multi-level
LODGroups*, which the merger skips by design: flattening a LOD tree into one batch pins it to whichever
level was merged. The tree renderer counts (~7,300 each) are LOD0+1+2 summed.

So the honest split of the 86,589:

| Group | Renderers | Unlocked by making it readable? |
|---|---|---|
| `SM_Fence_modular_D` (single-level cull at 150 m) | 51,510 | **Yes** |
| `SM_WreckedCar`, `SM_Bench01`, tunnel meshes | 3,104 | **Yes** |
| Foliage `SM_Tree_A/B/C`, `SM_Bush` (3-level LOD) | 29,703 | No — needs LOD-aware merging first |
| no asset path (built-in / scene-embedded) | 2,272 | No |

Readable-only gets mergeable from 26,424 to roughly **81,000**, about a threefold increase. Getting the
trees as well needs the merger extended to rebuild LOD groups rather than skip them.

#### The fences are also the textbook GPU-instancing case, and that needs none of this

51,510 renderers of a *single* mesh is what GPU instancing exists for. The `render-budget` probe recorded
`instancing=off` on the city materials, so enabling it would collapse the fence and foliage draw calls
with no re-import, no merge and no change to the object count — a frame win available today, independent
of everything above. It does nothing for load time, which is the half that needs the objects gone.

**Read that honestly: as it stands, this merge is not worth running.** 19,063 renderers would become
2,278 objects — about **16,800 objects removed out of 249,267, roughly 6.7%**, which at the measured
~22 µs/object is a few tenths of a second against a run-to-run spread of ±0.5 s. It would be measurably
indistinguishable from noise, and claiming a win from it would be exactly the error this document exists
to prevent. The draw-call side is real but similarly partial.

The memory objection to Read/Write is weaker than it first looks, and worth stating precisely because it
is the obvious reason to refuse: a mesh whose renderers have all been merged away is **no longer
referenced by anything**, so Unity does not load it and its CPU copy costs nothing at runtime. The cost
lands on the build (data size, reimport time) and on meshes that survive because a collider kept their
object. For nine files that trade is not close.

A real merge is one word away and just as reversible — deleting `artifacts/build/scene-shape.txt` restores
an unshaped build.

Do not expect object reduction alone to reach a few seconds; the fixed cost has to come down too.
