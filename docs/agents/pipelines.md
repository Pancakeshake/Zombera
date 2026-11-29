# Content pipelines — one owner, one entry, one check

> **The governing rule (the user, 2026-11-08):** "its best that we don't get lost manually do work except for
> automated investigation clis like screenshots, selected logs, information we can send back to the agent to
> attempt to debug autonomously".

What that means here:

- **Every change goes through the owning pipeline or CLI**, listed below.
- **The only steps allowed outside a pipeline are investigation CLIs that return evidence**: screenshots, selected
  logs, probes, `orch evidence`.
- **A step that can only be done by hand is a gap**, not a workflow. It needs a CLI or recipe; the known ones are
  listed at the end. Don't paper over a gap by doing the step manually and moving on.
- **Never write a pipeline's output directly.** That covers house prefabs, `World.unity`, NavMesh tiles, Clothing,
  Inbox and the baked clips. The pipeline regenerates those files and overwrites your edit. The bridge guard
  (`scripts/agents/OwnedOutputGuard.ps1`) refuses a run that tries.

## The wrapper: `orch asset`

```powershell
orch asset list                                     # one line per type
orch asset <type> list                              # owner, entry command, inputs, outputs, check, never-do
orch asset <type> run   [-Param k=v ...]            # prints the plan only
orch asset <type> run   -Slot <id> -Execute         # gate -> run -> check; run dir artifacts/orch-asset/<type>-*/
orch asset <type> check                             # reads report files only; needs-slot checks exit 2
```

Types: `prop`, `garment`, `house`, `world`, `anim`, `weapon`, `zombie`, `kit-fence`, `kit-fence-barbed`,
`kit-wall-rail`, `kit-arch3`, `vehicle`. The table lives in `scripts/orch/recipes/assets.json`. `orch asset`
wraps the entry commands below; it does not reimplement them.

`-Execute` passes through the existing recipe gate, which refuses with exit 6 when the conditions aren't met:

- **Unity kinds** need the editor slot. Book it through the Queue. They run only via `scripts\Run-UnityJob.ps1`
  with a committed eval file, never a direct `unity` call.
- **Blender kinds** need a blender holder, and only one Blender may run at a time. It runs at Idle priority, from the
  full path `C:\Program Files\Blender Foundation\Blender 5.1\blender.exe`, with parallelism forced to 1.
- **Weapon and zombie** publish into `Assets/00_Inbox/Models`, which is a live Assets write, so they gate on the
  editor slot.

**The check decides success, not the exit code.** Several pipelines exit 0 on failure, and Blender exits 1 on
healthy runs.

## Per type

| Type | Owner | Entry (what `orch asset` runs) | Inputs → outputs | Check |
|---|---|---|---|---|
| **prop** | Prop bakery `scripts/blender/props/run_convert.py` → `prop_bake.py` | `python scripts\blender\props\run_convert.py --stage <dir> --source-root <dir> --workers 1 [--select a,b] [--reduce decimate\|triage]` | CGAxis library `D:\Condran_Game_Assets\Models` (read-only) → `<stage>\<cat>\<sub>\<stem>\SM_<stem>.fbx` + `Textures\` + `report.json` | `artifacts/prop-bake/_pipeline-pilot/convert-progress.json`: every row `state=done`, `pass=true` |
| **garment** | `scripts/blender/BatchConvertClothingToModular.py` → `ModularGarmentManifestImporter` | `blender --factory-startup --background Master_with_UMA.blend --python scripts\blender\BatchConvertClothingToModular.py` → `Tools/Zombera/Modular Rig/M3: Import Full Garment Manifest` | `Assets/01_Game/03_Characters/Clothing/` + `Master_with_UMA.blend` (read-only) → `Assets/02_Shared/Models/ModularCharacters/Garments/` + `Assets/Resources/ModularCharacterCatalog.asset` | stdout `DONE_BATCH_CONVERT ok=True failed=0`; live 82/82 bind check `missingBones=0`. **UMA 2 is retired.** |
| **house** | `ModularSingleLevelHouseGeneratorTool` | `return Zombera.Editor.ModularSingleLevelHouseGeneratorTool.QueueRegenerateAllInPlace();` (dry run: `DryRunRegenerateAllInPlace()`) | `Building_Modular_Parts`, `BuildingKitConfig.asset`, `house-placement-pins.json` → `Buildings_Modular_Complete/`, `Proxies/Buildings_Complete/`, `Proxies/HouseChunks/`, `StreamedCityCatalog.asset` | `artifacts/jobs/last-job.txt` `job=house regenerate in place`, `running=false ok=true`; `artifacts/house-interior/regen/regenerate-report.txt` `result=` per house |
| **world** | World Builder; order lives only in `WorldBuildStageRegistry` | `return Zombera.Editor.WorldPipelineFullRun.QueueFullRun();` (content only: `QueueContentRun()`) | stage registry → `World.unity`, `World_Gen.unity`, `Streaming/Resources/NavMeshTiles/`, `Streaming/FenceProxies/` | `last-job.txt` `job=world pipeline …`, `running=false ok=true error=`; `artifacts/world-pipeline/progress.txt` |
| **anim** | UAL → UMA baker `Assets/Editor/Animation/UalToUmaClipBaker.cs` | **no queued entry yet** — `UalToProjectShape.Run(apply, removeObsolete)` → `UalToUmaClipBaker.Run()` / `RunZombies()` → `Verify()` | `Animation Packs/UAL1.fbx`, `UAL2.fbx` → `UAL_Converted/`, `UMA_Baked/`, `Zombie_Baked/` | `artifacts/master-studio/bake-report.txt` `VERDICT: every sampled clip animates its skeleton` |
| **weapon** | `scripts/blender/ExportWeaponsToInbox.py` | `"<blender>" --background --python scripts\blender\ExportWeaponsToInbox.py` | `Assets/01_Game/05_Combat/Weapons/` (read-only) → `Assets/00_Inbox/Models/<Item>.fbx` | `artifacts/uma-export/weapon-export.json` every `ok:true`; stdout `EXPORT_DONE ok=N failed=0` |
| **zombie** | `scripts/blender/run_retopo_pipeline.ps1` ([runbook](../zombie-retopo-pipeline.md)) | `powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse` | `Master.blend` (read-only) → `artifacts/pipeline/`, `artifacts/export/<C>_rigged.fbx` → `Assets/00_Inbox/Models/<C>_Retopo.fbx` | stdout `PIPELINE OK` + log `DONE_RIG ok=True`; in a slot `AgentScripts/CheckHumanoidRetopo.cs` (`isValid=True isHuman=True`) |
| **kit-fence** | `scripts/blender/build_fence_kit.py` | `<blender> --background --factory-startup --python scripts\blender\build_fence_kit.py -- --out {item}` | library item `Condran_Kits\fence-kit` (default) → `{item}` | `kit-manifest.json` exists in `{item}` |
| **kit-fence-barbed** | `scripts/blender/build_fence_barbed_kit.py` | `<blender> --background --factory-startup --python scripts\blender\build_fence_barbed_kit.py -- --out {library}\_build\kits\fence-barbed --publish {item}` | library item `Condran_Kits\barbed-wire-kit` (default) → `{item}` | `barbed-manifest.json` exists in `{item}` |
| **kit-wall-rail** | `scripts/blender/build_wall_rail_kit.py` | `<blender> --background --factory-startup --python scripts\blender\build_wall_rail_kit.py -- --out {item}` | library item `Condran_Kits\wall-rail-kit` (default) → `{item}` | `kit-manifest.json` exists in `{item}` |
| **kit-arch3** | `scripts/blender/build_arch_kit3.py` | `<blender> --background --factory-startup --python scripts\blender\build_arch_kit3.py -- --out {item}` | library item `Condran_Kits\arch-kit-3m` (default) → `{item}` | `kit-manifest.json` exists in `{item}` |
| **vehicle** | `scripts/blender/run_car_pipeline.ps1` | `powershell -File scripts\blender\run_car_pipeline.ps1 -Only <car> -OutDir {library}\_build\vehicles\<car> -ExportDir {item}` | `Master_with_UMA.blend` (read-only) → `{item}` (e.g. `Condran_Vehicles\Harley`) | at least one `.fbx` in `{item}` |

## Library → Unity

The library root is `A:\Condran_Game_Assets` in `scripts\orch\recipes\asset-library.json`; `CONDRAN_ASSETS_ROOT`
overrides it. `CONDRAN_ASSETS_LIBRARY_CONFIG` points a test at another config. `D:\Condran_Game_Assets` is
read-only raw source: nothing writes there. `Condran_Cleaned_Models` is written only by prop conversion; export
reads it only after the prop chat agrees. A missing root is exit 3; a root that cannot be listed is exit 1.

Items live under the sibling item trees `Condran_Kits\<kit>` and `Condran_Vehicles\<car>`. The Unity copy-out
also has `UnityLibrary\{Props,Building_Modular_Parts}\...` (not an item tree yet — added when the prop recipe
turns on) and `UnityLibrary\_shared\` (files used by several items; never an item, export never writes it).
`_build` is build scratch, never an item tree. An item outside the trees, a protected path, or a config whose
item tree or build folder overlaps a protected tree is refused (exit 3).

`Condran_Game_Ready\<Category>\<Sub>\<Name>` is export-only: `ready`, `export plan`, `export run` and `export list`
work there, but any recipe build (`orch asset run ... -Execute`) refuses it with `export-only tree: <item>`. Builds
still happen in `Condran_Kits` / `Condran_Vehicles`.

```powershell
orch asset ready Condran_Kits\fence-kit -By cody
orch asset export plan Condran_Kits\fence-kit
orch asset export run  Condran_Kits\fence-kit -Slot <id> -Execute
```

The source map is `{root}\_organise\unity-source-map.tsv` (UTF-8, LF, one header row):
`library_path  unity_path  guid  sha256  status  kind  size  used_by_prefabs`. `library_path` is relative to
root with backslashes; `unity_path` starts `Assets\`; status `copied` or `existing`. The map's sha is
informational — copy/same hashes the library file against the current Unity file.

`plan` ignores `ready.json`, `*-manifest*.json` and `*.log`; any other file with no map row, an owned output, a
missing `.meta`, a GUID mismatch or a bad row refuses the item (exit 1). A stale or missing `ready.json` also
refuses it. `run` needs a booked editor slot (2 without one, 6 on the gate), counts dirty `Assets/` objects
first, copies with a backup under `artifacts\asset-export\runs\`, then refreshes. It never saves an asset or a
scene, and fails if any `.meta` in the target directories appears, disappears or changes.

A new item's first `.meta` is never created by export. Take it from a booked slot; the meta is exactly two
lines, `fileFormatVersion: 2` and `guid: <32 lowercase hex>`, copied from a live meta.
The prop recipe is unchanged until the prop chat agrees.

## Never do

- **prop**
  - `--publish`
  - Any write to `D:`.
  - Saving `bakery-original.blend`.
  - Quad Remesher or a metallic bake. Prop metallic is noise; QR is for garments only.
  - Mesh-wide `recalc_face_normals`.
  - `--workers` above 1.
  - Killing processes by name.
- **garment** — read [garment-export-findings](garment-export-findings.md) first. Stage 1 retopo is headless by
  default since A13 (`headless_garment.py` class presets: shirts, pants/shorts, shoes/boots, gloves, caps). Quad
  Remesher is the last resort for classes with no preset (helmets, armour, backpack; TODO: move them to headless) and
  runs only with `-Engine qr` otherwise. Jackets stay hand-edited.
  - Full 80-cell builds; target with `--items`.
  - A bare yaw. Solve the frame, det +1, orientation from the feet.
  - A posed master (`moved>1mm` must be 0).
  - Copying the frame across races.
  - Splitting one blend object into two items.
  - Blaming weights before measuring them.
  - Committing `Clothing/` or `00_Inbox/Models/` output.
  - A Unity export while the hold is on.
- **house**
  - Hand-editing a prefab.
  - New prefabs; GUIDs must survive.
  - Scene-only fixes.
  - Side re-bakes (`HousePlanBaker`) outside the generator.
- **world**
  - Editing `World.unity` directly; change the stage or generator instead.
  - Saving `World_Gen.unity` or calling `SaveOpenScenes` / `SaveAssets` by hand.
  - Running it inside `eval`/MCP.
  - Inventing or reordering stages.
  - Running in `MainMenu`.
- **anim** — read [animation-sources](animation-sources.md) first.
  - Retargeting in Blender for a Humanoid target.
  - Relying on finger curves; UMA has none that move.
  - Counting curves by `binding.path` alone.
  - Skipping `UalLoopSettingsFix` on `_fixed` clips.
- **weapon**
  - Exporting `TestBlade`.
  - Modifying the source FBX.
  - Running while another Blender is open.
- **zombie** — read [retopo-findings](retopo-findings.md) first.
  - Modifying `Master.blend`.
  - Trusting ARP auto-detect or auto-weights.
  - Skipping Stage 2b padding.
  - `$ErrorActionPreference='Stop'`.
  - Renaming the inbox FBX.

## Gaps — steps that are still manual (each needs a CLI or recipe)

| Gap | Where | What closes it |
|---|---|---|
| Zombie Stage 1 needs **GUI Blender**, not `--background` (ERR:FERRCNT3) | `run_retopo_pipeline.ps1` | a headless Stage 1, or a recipe that opens and closes the GUI by itself |
| **Anim has no queued entry** — the baker steps are synchronous editor calls | `Assets/Editor/Animation/` | an `EditorJobQueue` wrapper (`UalToUmaClipBaker.Queue…`) + an `asset-evals/anim.cs` |
| **Meshy import is a click** ("Send to Unity" in the Meshy Bridge plugin, `Assets/ai.meshy`; cars are downloaded by hand) | `Assets/MeshyImports/`, `import-car-fbx.py` | an API fetch recipe that stages files and writes `pilot-list.csv` rows, plus a `--models-root` flag (the bakery's input root `MODELS` is hardcoded to `D:`); the flag waits for the props chat |
| **No Unity import check for props** — the bakery's gates are Blender-side only | after `run_convert.py` | a bounded probe that imports a staged prop and reports tris, materials and bounds |
| Garment UMA export (`ExportOutfitSet.ps1` → `QueueOutfitSet.cs`) | on HOLD by the user | stays a gap until the hold is lifted |
| `orch asset` itself depends on `OrchRecipeGate.ps1` / `OrchRecipeProcess.ps1`, which are **untracked** on live | `scripts/orch/` | commit them, so HEAD runs on its own |
