# Asset pipeline — briefing for a new agent

**Read this first, then the registry. Not the other way round.**
Written 2026-10-24 as handoff context. It describes the system as it exists, not as it was designed.
Where this document and code disagree, the code wins and this document is a bug.

---

## 0. What the pipeline is for

It exists to turn a mesh authored in Blender into a shipped, referenceable Unity asset **without a human
remembering a list of traps**. Every trap in this repo was found by running the round trip, not by reading
an API. The traps are the specification.

The system is bigger than it looks, and most of it is not a pipeline:

| Surface | Count | What it is |
|---|---|---|
| `scripts/blender/*.py` | **254** | Generators, exporters, probes, one-off diagnostics; a further **653** `.py` sit under `AgentScripts/` |
| `AgentScripts/*.cs` | **796** | One-off C# probes, builders, rewire scripts |
| `Assets/Editor/*KitImporter.cs` | 4 | Kit → prefab importers |
| `UmaContentPipelineRegistry.Stages.cs` | **17** descriptors | The only real DAG |

**The single most useful thing to understand: the actual pipeline is small and declarative; the ad-hoc
surface around it is enormous.** Improving the system means moving work out of the 796 + 254 into the 17,
not writing a 797th script.

---

## 1. Two different handoff conventions (this is a real inconsistency)

Blender hands off to Unity in two ways, and they are not unified:

**A. Characters, garments, weapons — via the inbox, inside `Assets/`**

```
scripts/blender/<exporter>.py  →  AssetShipper / ExportShirtShellToBody
    →  Assets/00_Inbox/Models/<Item>/<model>.fbx   (+ textures beside it)
    →  UmaContentPipelineRunner  →  UMA slot / overlay / recipe + ItemDefinition
```

The inbox lives **inside `Assets/`** on purpose — a Blender export can be dropped straight in and is visible
in the Project window. The cost is deliberate and documented: Unity imports it with **default** importer
settings before the pipeline sees it, so a malformed export now imports instead of being ignored.
`Ingest` copies it to `<ItemFolder>/Model/` and re-imports *that* copy with the correct settings.

**B. Props, kits, architecture — via `artifacts/`, outside `Assets/`**

```
scripts/blender/build_fence_kit.py  →  artifacts/blender/fence-kit/*.fbx + .json
    →  FenceKitImporter.Queue()     →  Assets/02_Shared/Prefabs/Props Library/...
```

| Kit | Generator | Source dir | Importer |
|---|---|---|---|
| Fence | `build_fence_kit.py` | `artifacts/blender/fence-kit` | `FenceKitImporter` |
| Wall + rail | `build_wall_rail_kit.py` | `artifacts/blender/wall-rail-kit` | `WallRailKitImporter` |
| Arch (3 m tile) | `build_arch_kit3.py` | `artifacts/blender/arch-kit-3m` | `ArchKitImporter` |
| Garage | `build_arch_garage.py` | `artifacts/blender/arch-garage` | `GarageKitImporter` |

**Why B differs:** these importers do more than import. They build URP materials, LODs, a `BoxCollider`
on the `NavMeshBlocker` layer, and named `SnapSocket_Left`/`Right` empties that the city placer measures.
That work has to happen as Unity asset creation, so the generator ships into a scratch dir and C# owns the
asset construction. The reason is sound; the *two conventions* are not. Reconciling them is an open design
question, not an oversight to "fix" casually.

---

## 2. Track A — the UMA content pipeline (the part that is actually engineered)

### 2.1 Source of truth

| Concern | Owner |
|---|---|
| Stage order, prerequisites, outputs | `Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs` |
| Taxonomy (category == wardrobe slot) | `UmaContentPipelineRegistry` |
| Stage execution, queue facade, hard prerequisites, timings, run report | `UmaContentPipelineRunner` (static) |
| Stage bodies | `Assets/Editor/UmaContent/Stages/*` — thin orchestration only |
| Registration | existing `UMAAssetIndexer` — the pipeline does **not** reimplement it |

`UmaContentPipelineRegistry.DescribePipeline()` prints the resolved closure for all three kinds. Run it
before believing any prose about order, including this document.

### 2.2 The DAG

17 stage descriptors, three kinds. What runs is the resolved closure, and it differs per kind:

| Kind | Stages | Closure, in emission order |
|---|---|---|
| `Clothing` | **11** | `EnsureFolderLayout → Ingest → ValidateRig → BuildSlot → AlignBindPoses → BuildOverlay → BuildRecipe → BuildItem → Register → IconCapture → Verify` |
| `Weapon` | **7** | `EnsureFolderLayout → Ingest → ValidateRig → BuildWeaponItem → Register → IconCapture → Verify` |
| `FittedGarment` | **12** | `EnsureFolderLayout → PrepMeshSource → DecimateMesh → FitToBody → TransferWeights → BuildFittedSlot → BuildOverlay → BuildRecipe → BuildItem → Register → IconCapture → Verify` |

- **The fitted garment has no `Ingest` and no `ValidateRig`** — it starts from a bare mesh, so there is no
  incoming rig to validate; `BuildFittedSlot` writes the race's bind poses by construction.
- **Both branch heads are declared as prerequisites of the join stages** — `BuildOverlay` lists `BuildSlot`
  *and* `BuildFittedSlot`; `Register` lists `BuildItem` *and* `BuildWeaponItem`. `ResolvePrerequisiteClosure`
  skips the inapplicable one **without walking it**, which is how one declaration serves all three kinds
  without duplicating the join stages. Declaring only one head was a real bug: the fitted closure came out
  at 6 stages, built an overlay for a slot that never existed, and **reported success**.
- **Prerequisite edges decide membership; declaration order decides emission.** The runner walks the
  registry array, filtered to the closure. This has already caused one shipped bug (`IconCapture` ran before
  `Register`, so `SetSlot(recipeName)` silently resolved to nothing and four icons rendered a bare avatar).
  Both are declared in the right order now, with a comment explaining why.
- **In this branch, order is the safety property.** `DecimateMesh → FitToBody → TransferWeights` is chained
  because decimate and fit both move vertices and weights are only valid for the positions they came from.
  Measured: a garment weighted and *then* sculpted past tore at 13.85×.

### 2.3 Front doors

| Entry point | Use |
|---|---|
| `UmaContentPipelineRunner.QueueClothing(inbox, slot, item, race, targetStage)` | one garment |
| `UmaContentPipelineRunner.QueueWeapon(...)` | one weapon |
| `ItemPipelineBatch.QueueBatch(root, race, targetStage, dryRun)` | **a folder, as ONE job** |
| Menu `Zombera ▸ Main Development Tools ▸ Item Pipeline` | the batch window |
| `UmaContentPipelineRegistry.ValidateReport()` / `.DescribePipeline()` / `.ProbeWardrobeSlot(slot)` | diagnosis |

`QueueBatch` must be one `EditorJobQueue.TryBegin` looping items — `TryBegin` **refuses** a second job rather
than queueing it, so looping the per-item `Queue*` wrappers would run the first item and silently drop the
rest. That is why `RunOneItem` exists separately from its `Queue*` wrapper.

### 2.4 Category is chosen, not inferred

`UmaPipelinePreset` (asset, `Assets/Editor/UmaContent/UmaPipelinePreset.cs`) carries `Kind` +
`WardrobeSlot`/`WeaponCategory`, assigned **per item in the window**, keyed by **item name** — not row
index, because a re-scan reorders rows and an index-keyed table silently moves one item's preset onto
another. `UmaPipelinePresetLibrary.CreateDefaults()` generates 29 presets from the registry's own
vocabulary, so a race that gains a slot cannot leave the list behind.

A model with no preset is **refused** ("no preset assigned — choose one"), amber not red. Discovery
(`ItemPipelineDiscovery`) is filesystem-only and never touches the AssetDatabase, which is what lets the
window show the plan before anything runs.

Refusals, never guesses: `UnknownCategory`, `AmbiguousCategory`, `DuplicateItem`, `MissingModel`,
`MultipleModels`. An unclassifiable folder is not guessed — a wrong guess builds a `SlotDataAsset` for a rifle.

### 2.5 Verification is a stage, not a habit

`Verify` builds the race twice — bare, and wearing the recipe — and compares the merged skeleton:

- merged bone count **unchanged** (a rising count means UMA duplicated bones)
- merged vertex count **increased** (no increase means the recipe never applied)

The float `worstBindPoseDelta` against the race, tolerance **1e-4**, is measured and asserted in
`AlignBindPoses` (`UmaRaceSkeleton.BindPoseTolerance`), not here — `Verify` compares integer counts only.

Counting bones and weights is not enough: a broken rig with mismatched bindposes passed every count and
exported a spiked head.

---

## 3. Track B — the retopo / rig orchestrator

`scripts/blender/run_retopo_pipeline.ps1` — four stages, each self-verifying, each writing to `artifacts/`:

```
1  retopologise   quad_remesh_gui_cli.py      → <Char>_<quads>.blend
2  UV + bake      qr_bake_textures.py         → <Char>_baked.blend
2b pad + gain     measure_albedo_gain.py
                  pad_baked_textures.py       → padded_textures/
3  rig            rig_transfer_weights.py     → <Char>_rigged.blend
4  export         rig_with_padded.py          → <Char>_rigged.fbx → Assets/00_Inbox/Models/
```

**Stage 1 is the exception to "headless":** the Quad Remesher engine requires a live GUI host and reports
`ERR:FERRCNT3` without one. It launches via `Start-Process` with a log, not `--background`.

Read `docs/zombie-retopo-pipeline.md` before changing it. Its five findings each broke the pipeline
*silently*: Auto-Rig Pro seeded finger bones onto the feet (vertices stretched 122×), the FBX armature
imports at scale 0.01, the armature imports **posed** rather than at rest (2.07 m displacement on a 1.9 m
character), Blender's auto-weighting fails one-sidedly here (mass ratio 34.95 vs 0.94 copied), and a coarse
retopo covers ~28% of its atlas so the bake leaves 72% black — measured **97.8% too dark per mip level**.

`$ErrorActionPreference = "Continue"`, deliberately. Blender writes `DeprecationWarning`s to stderr on a
healthy run, and `Stop` turns native-command stderr into a terminating error — the pipeline once aborted on
"`Material.use_nodes` is expected to be removed in Blender 6.0", a warning. Failures are detected by exit
status and by the expected output file existing.

---

## 4. Cross-cutting doctrine

**4.1 Nothing does real work inside a tool call.** A call may queue an `EditorJobQueue` job or read a tiny
cached value. Bulk work runs on `EditorApplication.update` and writes files. This is not style: the MCP
client **re-queues and re-executes** a call that outlives its timeout, about ten times. A 20 s world build
became four minutes of repeated rebuilding, and the repeats called `AssetDatabase.SaveAssets()`.

**4.2 One job at a time.** `TryBegin` refuses, it does not queue. Every job is idempotent.

**4.3 Blender is driven headlessly, from the command line.**

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" `
  --background <file.blend> --python scripts\blender\<script>.py -- <args>
```

Not on `PATH`; always the full 5.1 path. `--` separates Blender's args from yours. Blender-MCP cannot do
this at all — its command queue is drained by a GUI timer — so it is for interactive inspection only.
Scripts never save the source `.blend`; they open read-only and write new files.

**4.4 Numbers, not prose.** Every claim is a measurement against a control: fit in mm median/p05/p95/max,
weight sums, bindpose delta, texture coverage, vertex counts. Three independent verification lanes, because
each has a blind spot:

1. **Cold re-import** into an empty scene — catches structural loss (bones, weights, UVs, size delta).
2. **Before/after measurement** — catches silent displacement. Bounds cannot see a front-for-back rotation:
   a torso is near-elliptical, so a garment turned backwards has near-identical extents and still "covers"
   the torso.
3. **Isolated visual render** — catches inverted winding, which reads as a *missing front*, not a reversed
   model.

**4.5 Artifacts on disk are the interface.**

| Path | Written by |
|---|---|
| `artifacts/jobs/last-job.txt` | `EditorJobQueue` — always check `running=false` before `ok` |
| `artifacts/uma-content/last-run.txt` | UMA pipeline report |
| `artifacts/item-pipeline/last-run.txt`, `stages.txt` | batch summary + per-stage timings |
| `artifacts/blender/<kit>/` | kit generators |
| `artifacts/probes/<name>.txt` | `WorldProbeRunner` |

Per-stage timings are written to disk, never held in memory — a live run causes a domain reload that would
clear any static. A dry run writes no summary, so the window keeps the last real run's timings instead of
zeroes that would read as "instant".

---

## 5. Known defects (do not rediscover these)

1. **Weapon `ValidateRig` passes a model that did not import.** The weapon branch treats "no `SkinnedMeshRenderer`"
   as "static mesh, rig validation not applicable" and returns success without checking that *any* renderer
   exists. A 20-byte text file named `Model.fbx` passes all three stages, then registers a `WeaponData` with
   no mesh — the invisible-weapon failure mode. Fix is one check; it changes stage semantics, so it is
   recorded rather than applied.
2. **Weapon icon framing.** Nine repaired guns fill ~8% of a 1024² canvas against ~70% for pipeline-built
   melee icons. Zoom is not the explanation: both paths use `2f` (`IconZoom` in `UmaWeaponRepair.Icon.cs` and
   the batch's `WeaponsBatchZoomInMultiplier`). Best untested hypothesis: the icons rendered in the same job
   that moved the FBX files, from stale import state. A repaired icon CAN be re-rendered: `QueueReicons` /
   `QueueReiconsAll` (`UmaWeaponRepair.cs`) and `UmaIconRegenerator` do it without rebuilding content.
3. **`ItemDefinition` dual-home risk.** Batch tools compute `<ItemRoot>/<Slot>/<Item>/Data/…` but a
   consolidated item keeps it at `…/<Item>/Data/<Item>.asset`, so the tools may *create a second definition*
   instead of updating. Not idempotent against the on-disk layout.
4. **Wrapper prefab naming mismatch** — tools emit `Wrappers/Wrapper_<Item>.prefab`; shipped content is
   `Wrappers/<Item>_Wrapper.prefab`.
5. Four editor files exceed the 500-line rule in this checkout and were left there:
   `InventoryIconRenderPipelineTool` (1,162), `WeaponEquipmentBatchTool` (776), `ItemsCatalogBuildTool`
   (642), `UmaItemConsolidation` (643).
6. **`ItemsCatalogBuildTool` and `InventoryIconRenderPipelineTool.BatchCaptureIcons…` call
   `EditorUtility.DisplayDialog`.** Calling either from a tool wedges the editor until someone clicks. They
   must go through `EditorJobQueue`.

---

## 6. What it should achieve

Derived from what the existing pieces already do and from the failures they were built to prevent. Treat
this as the target, not as a description.

**6.1 One command per asset class.** `blender → ship → registered asset` with no manual step, no remembered
flag order, no "and then click this menu item".

**6.2 Every stage self-verifies against a numeric contract, and fails loudly.** The failure mode this system
exists to kill is **plausible output that is wrong** — a reflection scoring as well as a rotation, mips
97.8% too dark, four identical icons of a bare avatar. A stage that cannot measure its own output is not
finished. Prefer a refusal to a guess at every branch point.

**6.3 Idempotent, with stable identity.** Re-running overwrites the same path so the `.meta` and its GUID
survive and every existing prefab/scene reference keeps working. A new filename orphans references and has
to be re-linked by hand. This applies to the FBX filename *and* the mesh name inside it.

**6.4 Batch-first.** A folder of exports is one job producing `items=N ok=N failed=N refused=N`, and one
item's failure does not abort the others. Measured: a two-item inbox with one failure reported `2/1/1` and
still ran the second to completion.

**6.5 Reproducible from source.** Same `.blend` in → same metrics out. Raw mesh at rest, pose cleared,
`--factory-startup`, no dependence on viewport state, no dependence on which objects happened to be selected
or visible.

**6.6 Unattended and bounded.** Queue, walk away, read `artifacts/`. No editor-wedging dialogs, no unbounded
loops, no work inside a request.

**6.7 Coverage.** Characters, garments, weapons, props and vehicles go through the same conceptual front
door. Today they do not: garments have a DAG, kits have four bespoke importers, and the 796 `AgentScripts`
files are the shadow system where the rest of it actually lives.

---

## 7. What is genuinely not solved

- **Kit track has no registry.** Four importers, four hard-coded source dirs, no DAG, no shared validation.
  It works because there are four of them.
- **The two handoff conventions** (§1) are unreconciled.
- **`AgentScripts/` is 796 files of accumulated one-offs.** Most are probes that answered one question once.
  There is no index, and no obvious boundary between "keep" and "delete".
- **Icon capture is the least trustworthy stage.** It depends on a dressed avatar, a render rig shared with
  other systems, and a name-based recipe lookup that only resolves after registration.
- **The asset pipeline has zero test coverage.** `Assets/Tests/` holds ~100 EditMode fixtures and every one
  is WorldBuilder / WorldState / BiomeCoverage / HUD — no UMA content, no garments, no kit importers, no
  regression over what the Blender scripts produce. `FenceNavMeshBlockerTests` is about the *world's* NavMesh
  bake, not the fence asset pipeline. Each run verifies itself; nothing verifies that this week's pipeline
  still produces last week's asset. This is the largest structural gap in the system.

---

## 8. Reading order

1. `AGENTS.md` §1 (tooling) and §9 (never block the main thread) — non-negotiable operating rules.
2. This document.
3. `Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs` — the DAG, with the reasoning in comments.
4. `docs/uma-content-pipeline.md` — the six traps, the taxonomy, the batch rules, the open defects.
5. `docs/zombie-retopo-pipeline.md` — the five silent failures in the character pipeline.
6. `docs/uma-shirt-shell-export.md` — the export recipe and the eight checks; the best worked example of
   what a verified stage looks like.
7. `docs/garment-fit-quality.md`, `docs/uma-garment-fitting.md` — measurement discipline.
8. `docs/handoff-fences.md` §0 — what happens when an asset is correct and the *system around it* is not.

---

## 9. Working rules, restated because they are the ones that get broken

- Prefer the **CLI** (`unity command …`, `blender --background …`) over MCP. Say so if you fall back.
- Never do real work in a tool call. Queue a job, read the artifact.
- Never save a source `.blend`. Never save `World_Gen.unity`.
- Never call `ItemsCatalogBuildTool` or the icon batch-capture path from a job — they open modal dialogs.
- Change the **owner**, don't thicken a stage. If a stage grows a second responsibility, it is two stages.
- New `.cs` stays under 500 lines and cognitive complexity 15. Extending an oversized file means a partial.
- When a measurement says something surprising, check the measurement before believing it. That has been
  right more often than not: "the weights are broken" was wrong 14 times out of 14.
