# UMA Content Pipeline (design)

**Status: PROPOSED.** Mirrors the World Builder contract — a registry is the source of truth, stages are
thin, and this document is routing only.

Purpose: turn a mesh authored in Blender into an equippable UMA asset **without a human remembering six
non-obvious traps**. Every trap below was found by running the round trip, not by reading UMA.

## 1. Why this exists

A throwaway torso garment was pushed through the whole loop by hand. It worked, and it cost six
discoveries that no amount of reading would have produced:

| # | Trap | What it does if unhandled |
|---|---|---|
| 1 | `DynamicCharacterAvatar.markNotReadable` defaults **true** | UMA frees the CPU mesh; the export is silently empty |
| 2 | A generated avatar is **POSED**, not bound (DNA rotates bones) | 111/167 bindposes mismatched → exported rig deforms into a spiked head |
| 3 | Non-deforming ancestors are absent from `SkinnedMeshRenderer.bones` | FBX arrives in Blender as **3 armatures**, then renders as shredded triangles |
| 4 | `apply_unit_scale=True` + `FBX_SCALE_ALL` on the way back | Garment **100× too large** (Z=135.98 vs body 1.36) |
| 5 | `SlotBuilderParameters.keepAllBones = true` | Keeps unweighted ancestors → `UMASkeleton.HashesToTransforms` throws `KeyNotFoundException` (it is a **direct** dictionary index) |
| 6 | `UMASlotProcessingUtil.CreateSlotData` leaves `slot.tags` **null** | `SlotData.cs:179` NREs → **no recipe can ever be built** from a fresh slot |

1–3 are the exporter's job. 4–6 belong to the ingest side. None are discoverable from a signature.

## 2. Contract

- **SoT registry:** `UmaContentPipelineRegistry` — stage order, hard prerequisites, outputs, invalidates,
  **and the category taxonomy**. This document must never be trusted for order.
- **Inbox:** `Assets/00_Inbox/Models/<Category>/<Item>/<model>.fbx` (+ textures), shape per §9. It lives
  **inside `Assets/`** so it is visible in the Project window and a Blender export can be dropped straight
  into it. That deliberately gives up the old quarantine property: Unity imports anything placed here with
  **default** importer settings *before* `Ingest` runs, so a malformed export now imports rather than being
  ignored, and an FBX will typically get an auto-created `<name> Materials/` folder beside it. `Ingest`
  still copies the file to `<ItemFolder>/Model/` and re-imports **that** copy with the correct settings
  (`animationType=Generic`, `importAnimation=false`, `materialImportMode=None`), so pipeline output is
  unaffected — but the inbox copy remains and is imported loosely.
- **One job at a time**, through `EditorJobQueue`. No MCP call does real work (AGENTS.md §9).
- **Every stage is idempotent** and writes its outcome to `artifacts/uma-content/last-run.txt`.

## 3. Ownership

| Owner | Responsibility |
|---|---|
| `UmaContentPipelineService` | Facade, session, artifacts |
| `UmaContentPipelineRunner` | Stage execution + hard prerequisites |
| `UmaContentPipelineRegistry` | DAG truth + taxonomy |
| `Stages/*` | Thin orchestration only |
| `scripts/blender/*` | Mesh + weights only; exports to the inbox |
| `UMAAssetIndexer` (existing) | Registration — the pipeline does **not** reimplement it |

Change the **owner**; don't thicken stages.

## 4. Stages

| Stage | Prereq | Does | Output |
|---|---|---|---|
| `IngestStage` | — | inbox → `Assets/UmaContent/<category>/`, importer `animationType = Generic` (**never Humanoid** — it remaps bones and UMA resolves by name) | imported prefab |
| `ValidateRigStage` | Ingest | required UMA bones present by name; every vertex weighted; single armature | pass/fail + report |
| `BuildSlotStage` | ValidateRig | `CreateSlotData` with **`keepAllBones = false`**, then **initialise `slot.tags`** (trap 6) | `SlotDataAsset` |
| `AlignBindPosesStage` | BuildSlot | see §5 | slot with race-exact bindposes |
| `BuildOverlayStage` | BuildSlot | `OverlayDataAsset`; channel count read **after** touching `material.material` (`SetupUMAMaterial` rewrites channels under URP: 5 → 3) | `OverlayDataAsset` |
| `BuildRecipeStage` | BuildOverlay, BuildSlot | recipe via `UMAEditorUtilities.CreateRecipe`, then set what it does **not**: `wardrobeSlot`, `compatibleRaces`, `Hides`, `DisplayValue` | `UMAWardrobeRecipe` |
| `RegisterStage` | BuildRecipe | `EvilAddAsset` ×3 + `ForceSave` (without `ForceSave` the assets resolve this session then vanish) | index updated |
| `VerifyStage` | Register | the merge test from §6 | pass/fail |

`ValidateRig` and `Verify` are not optional politeness. `Verify` is the only stage that catches a
bindpose mismatch, and traps 4 and 5 were both found by it.

## 5. The open problem, and the stage that closes it

Measured with the unit bug fixed, comparing the garment slot against the race's own bindposes:

```
bones=19  matched=0  poseMismatch=19  nameMissing=0     worstBindPoseDelta = 0.778190
```

Fixing the unit trap moved the delta from **164.82 → 0.778** — real, and not enough. UMA's tolerance is
**1e-4**, so 19/19 still fail and UMA **duplicates 8 bones** (`bare bones=111` → `worn bones=119`). A
duplicated bone is one no animation drives, so the garment will not track the body correctly.

**The fix is not to chase Blender's exporter.** `nameMissing=0` — every garment bone already matches the
race **by name**, and UMA's own comparison is `(name hash, bindpose)` as a pair. So `AlignBindPosesStage`
rewrites each garment bindpose from the race's value for the same name hash. That makes the pair match
exactly by construction, which is both the correct semantics (a garment *is* bound to the race skeleton)
and independent of exporter quirks.

This should be a first-class stage, not a post-hoc cleanup: getting bindposes from the DCC is the wrong
model for UMA, and every future garment would otherwise hit the same 8 duplicated bones.

## 6. VerifyStage

Builds the race twice — bare, and wearing the recipe — and compares the merged skeleton:

- `worstBindPoseDelta` against the race, tolerance 1e-4 → expect **0 mismatches**
- merged bone count must be **unchanged** (a rising count means duplicated bones)
- merged vertex count must **increase** (no increase means the recipe never applied)

Counting bones and weights is not enough — the broken rig in trap 2 passed every count.

## 7. Taxonomy

**A category IS a UMA wardrobe slot name.** UMA validates that itself
(`DynamicCharacterAvatar` only considers recipes whose `wardrobeSlot` is in
`activeRace.racedata.wardrobeSlots`), so a category cannot be silently wrong the way an invented
gameplay-only grouping can. The game's `EquipmentSlot` is a *second* naming layer that the registry maps
onto UMA slots; that mapping lives in one table so it can be validated, and mismatches (e.g.
`EquipmentSlot.Belt → "Belt"` where UMA's default list has `Waist`) surface as a registry error rather
than a recipe that never resolves.

The concrete slot list per race is being read from the project's own data — `RaceData.wardrobeSlots` is
**binary** and must be read through the Unity API, and the base recipes define the valid `Hides` targets.
Do not populate this table by guessing; an empty or invented slot list is the failure mode this design
exists to prevent.

## 8. Weapons are a separate stage family

Weapons are **not** wardrobe slots. UMA attaches props through `UMAMountedItem` at a bone, which is a
different asset type from `WardrobeRecipe`. Same registry, same inbox, same `Ingest`/`ValidateRig`
stages, then diverging:

- **Clothing family:** `BuildSlot → AlignBindPoses → BuildOverlay → BuildRecipe → Register`
- **Mounted family:** `BuildMountedSlot → RegisterMount` (`UMAMountedItem` on the target bone)

Sharing `Ingest` is the whole point: importer settings, bone-name preservation and rig validation are
identical, and traps 4–6 are clothing-only.

## 9. What is built

Everything below exists and has been run end to end. All entry points are called over MCP with
`reflection-method-call`, or from the named menu item. Anything expensive is QUEUED through
`EditorJobQueue` - read `artifacts/jobs/last-job.txt` for the outcome, and
`artifacts/uma-content/last-run.txt` for a pipeline report.

| Entry point | What it does |
|---|---|
| `UmaContentPipelineRunner.QueueClothing(inbox, wardrobeSlot, item, sourceRace, targetStage)` | FBX in the inbox -> UMA slot + overlay + recipe + `ItemDefinition` + `ArmorData` + icon, registered |
| `UmaContentPipelineRunner.QueueWeapon(inbox, weaponCategory, item, sourceRace, targetStage)` | FBX -> equip prefab + `ItemDefinition` + `WeaponData` + icon, registered. No UMA assets |
| **`ItemPipelineBatch.QueueBatch(inboxRoot, sourceRace, targetStage, dryRun)`** | **Sorts a whole folder of exports by category and runs every item in it as ONE job. The batch front door** |
| `UmaContentPipelineRegistry.ValidateReport()` / `.DescribePipeline()` / `.ProbeWardrobeSlot(slot)` | Mapping validation, resolved stage order, and a single-slot probe |
| `UmaContentFolderMigration.QueueClothingCategoryRename()` | Renames legacy `EquipmentSlot`-named clothing folders to UMA slot names. Idempotent |
| `UmaItemAuditAll.QueueAudit()` | Project-wide duplicate-`itemId` audit with referrer evidence per group |
| `UmaAssetReferenceScan.QueueScan(item, category)` | What references each side of one item's duplicate collision |
| `UmaItemDeduplication.QueueDeleteDuplicates(item, category, canonicalPath)` | Deletes same-type duplicates. **Requires the survivor to be named explicitly** |
| `UmaItemConsolidation.Report(item, category)` / `.QueueConsolidate(item, category, apply)` | Dry run and apply for moving an item's scattered assets into its canonical folder |
| `UmaWeaponDuplicateMigration.QueueRun()` | One-off migration for the five weapons that had three `ItemDefinition`s each |

`Assets/Editor/UmaExport/UmaRaceBodyExporter.cs` is retained but is NOT part of this pipeline: it exports
the **race base body** to FBX as the Blender reference to model against. The pipeline consumes meshes; it
does not produce body references.

### The Item Pipeline (batch, and its own window)

`Zombera ▸ Main Development Tools ▸ Item Pipeline` opens the window
(`Assets/Editor/UmaContent/ItemPipelineWindow*.cs`). Point it at a root folder and press Run; it sorts the
folder by category, then builds every item. Reports to `artifacts/item-pipeline/last-run.txt` with a
`items=N ok=N failed=N refused=N` summary.

Inbox root: **`Assets/00_Inbox/Models`** (`ItemPipelineDiscovery.DefaultInboxRoot`). Two shapes, both keyed
on the folder name being the category:

```
Assets/00_Inbox/Models/<Category>/<Item>.fbx          one loose model per item
Assets/00_Inbox/Models/<Category>/<Item>/<model>.fbx  one folder per item, model plus textures inside
```

A window preference pointing at the old `artifacts/uma-content/inbox` is migrated on load
(`ItemPipelineWindow.LegacyInboxRoot`); without that the moved default would be masked by the stored value.

**The batch must be ONE `EditorJobQueue.TryBegin` whose work loops the items.** `TryBegin` REFUSES a second
job rather than queueing it behind the first, so looping `QueueClothing`/`QueueWeapon` per item would run the
first item and silently refuse every other one. That is why `UmaContentPipelineRunner.RunOneItem` exists as
a separate unit from its `Queue*` wrappers - the wrappers queue a one-item job, the batch calls the unit in a
loop.

**Order is never hard-coded in the window.** The stage list it shows comes from `DescribePipeline()`, which
resolves the real prerequisite closure from the DAG, so the UI cannot advertise an order the runner would not
use. Measured closures: clothing at `Verify` is 11 stages, weapons 7, and the weapon closure contains no
clothing stage.

**An unclassifiable folder is REFUSED, never guessed.** The category folder name is the only thing that
decides which branch runs, and a wrong guess does not fail loudly - it builds a `SlotDataAsset` for a rifle.
`ItemPipelineDiscovery` reports six statuses, each naming a different operator fix:

| Status | Meaning |
|---|---|
| `Resolved` | The only runnable status |
| `UnknownCategory` | Neither a wardrobe slot nor a `WeaponCategory`. Rename the folder |
| `AmbiguousCategory` | BOTH. Undefined which branch to run. Rename the folder |
| `DuplicateItem` | Same category + item name supplied twice. Every entry in the group is marked, not just the later one - which of the two is real is not ours to decide |
| `MissingModel` | Item folder holds no model |
| `MultipleModels` | Item folder holds more than one model, so which one is the item is undefined |

`QueueBatch` refuses before queueing when the target stage or race is unknown, or when the inbox yields no
runnable item - burning a job on a no-op only produces an empty report to go and read. Dry run is the
default in the window and resolves every closure while executing nothing, so it writes nothing under
`Assets/`.

**Measured 2026-10-02, by running the batch over fixtures.** Routing is correct and the batch survives a
failure - a two-item inbox where one fails at `ValidateRig` reported `items=2 ok=1 failed=1` and still ran
the other item to completion, and a dry run over five category folders left the `Clothing`, `Weapons` and
`Assets/Editor/UmaContent` trees byte-for-byte unchanged.

**DEFECT FOUND (not fixed, needs a decision).** That same live run proved `UmaValidateRigStage` accepts a
weapon whose model did not import. The fixture was a 20-byte text file named `Model.fbx`; the clothing item
correctly failed with `no SkinnedMeshRenderer in .../Model.fbx`, but the weapon PASSED all three stages,
because the weapon branch of `ValidateRig` (`UmaSharedStages.cs:108`) treats "no `SkinnedMeshRenderer`" as
"static mesh, rig validation not applicable" and returns success **without ever checking that any renderer
exists at all**. Unity's FBX importer still yields a non-null but empty root GameObject, so the
`prefab == null` guard at line 95 does not catch it. Consequence: a bad weapon export sails through to
`BuildWeaponItem` and registers a `WeaponData` with no visible mesh - the "invisible weapon" failure mode.
The fix is one check in the weapon branch (require at least one `MeshRenderer` in children), but it changes
stage semantics, so it is recorded here rather than applied unasked.

### Operational rules learned by running it

- **Dry-run before any move.** `UmaItemConsolidation.Report` changes nothing. The one time it was skipped
  for an item assumed to be a "known special case", a separate item sharing a folder was renamed onto the
  target name, collided, and was deleted; it had to be restored from git.
- **Name the survivor explicitly.** `DeleteDuplicates` refuses to pick. Referrer counts from
  `ItemSaveRegistry` and `PlayerSpawner` prove nothing - both sweep every `ItemDefinition` in the project.
- **De-duplicate before consolidating.** Four assets can collide on one target filename, and each would
  overwrite the last.
- **Moving is `AssetDatabase.MoveAsset`**, never `File.Move` - only the former preserves GUIDs.
- **Do not call `ItemsCatalogBuildTool` from a job.** It ends in `EditorUtility.DisplayDialog`, which
  blocks until clicked and would wedge the queue. The registry cleanup is done inline instead.

`Assets/Editor/UmaExport/` now holds exactly one file: `UmaRaceBodyExporter.cs` (body → FBX, traps 1–3
solved, bind-pose reset, `bindpose-vs-current` self-check). The three superseded prototypes —
`UmaGarmentImportProbe`, `UmaTestSlotBuilder`, `UmaTestGarmentBuilder` — were the reference implementation
the stages were drawn from, and were deleted once the stages passed. `Assets/TempGarmentTest/` is gone too.

## 10. Weapon content state, and the repair backlog

Verified by filesystem audit, 2026-10-02. **Consolidation is not the blocker for the guns — repair is.**

### Complete

Five melee weapons are fully consolidated (12 files each, icon present, old locations empty):
`Melee/Katana`, `Melee/Fire_Axe`, `Melee/FryingPan`, `Melee/Pool_cue`, `Melee/SledgeHammer`.

### Nine guns, in three different states

Every reference below was resolved by GUID, not inferred. Each gun has its model, material and textures
sitting *flat* in `Assets/01_Game/05_Combat/Weapons/<Name>/`.

**Complete already — needs consolidation only (1):**

| Gun | `ItemDefinition` | `itemId` | visual | `WeaponData` | icon |
|---|---|---|---|---|---|
| `50_Cal` | `01_Game/05_Combat/Weapons/50_Cal/` | `weapon_50_cal` | `50_Cal_Wrapper.prefab` ✓ | `02_Shared/SO/Weapons/50_Cal.asset` ✓ | `Generated/50_Cal.png` ✓ wired |

**Broken — needs a created `WeaponData` (8):**

| Gun | `ItemDefinition` | `itemId` | visual | `WeaponData` |
|---|---|---|---|---|
| `Glock`…`LMG`, `M14`, `Revolver`, `CrossBow`, `Shotgun`, `Uzi` (7) | `02_Shared/SO/Items/Guns/Meshy_AI__<timestamp>_texture/` | `weapon_meshy_ai_<timestamp>_texture` | `<Gun>_Gun.prefab` ✓ | **MISSING** |
| `Rocket_Propelled_Rifl` | `02_Shared/SO/Items/Guns/Rocket_Propelled_Rifl/` | `weapon_rocket_propelled_rifl` | `RPG_Gun.prefab` ✓ | **MISSING** |

**The Meshy folder names are misleading — do not read them as AI junk.** Each of those seven
`ItemDefinition`s is the *real* gun, and its `equippedVisualPrefab` resolves to the matching shipped equip
prefab: `…_0524081057_…` → `Glock_Gun.prefab`, `…_0524082050_…` → `Shotgun_Gun.prefab`,
`…_0524093540_…` → `Revolver_Gun.prefab`, `…_0524093907_…` → `Crossbow_Gun.prefab`,
`…_0524082630_…` → `M14_Gun.prefab`, `…_0524082646_…` → `UZI_Gun.prefab`,
`…_0524082115_…` → `LMG_Guns.prefab`.

The eight missing `WeaponData` guids were searched in **both** `Assets/**/*.meta` and `Packages/**/*.meta`
— **0 hits in each**. These are genuinely dangling references, not assets that moved into a package.

### Two duplicate `ItemDefinition`s — de-duplicate BEFORE consolidating

Both are still registered in `ItemSaveRegistry`, and both must be left alone until a survivor is named
explicitly (the rule from §9).

- **`50_Cal_Wrapper`** (`02_Shared/SO/Items/50_Cal/`, `itemId: weapon_50_cal_wrapper`) is a duplicate of
  `50_Cal`: it points at the **same** `equippedVisualPrefab` guid, and its `equippedWeaponData` is missing.
  Only two files in the project reference that prefab — `50_Cal.asset` and `50_Cal_Wrapper.asset`. It is
  legacy debris from the old wrapper-per-item pipeline. Note this prefab is *shared*, so any move of it
  must happen exactly once or the reference breaks.
- **A second `Rocket_Propelled_Rifl`** at `01_Game/05_Combat/Weapons/Rocket_Propelled_Rifl.asset` — a
  **sibling file** of the same-named folder, not inside it. Its `itemId` is path-derived
  (`weapon_guns_rocket_propelled_rifl_rocket_propelled_rifl`), and **both** its `equippedVisualPrefab` and
  `equippedWeaponData` guids are missing. A dead orphan; the salvageable one is the `02_Shared` copy.

### `animationProfileId` is the LOWERCASE CATEGORY NAME

Set by `UmaContentPipelineRegistry.BuildAnimationProfileId`, matching the shipped
`Katana_WeaponData.asset` (`animationProfileId: melee`). Only `melee`, `rifle` and `bow` are in use today,
so `pistol` and `shotgun` will be **new but correct** values when the first pistol and shotgun are
repaired — not invented ones. `weaponCategory` is the `WeaponCategory` enum ordinal
(`Pistol=0, Rifle=1, Shotgun=2, Melee=3, Throwable=4, Bow=5`), and `itemType` is `ItemType.Weapon = 4`.

### Other scattered content found in the same audit

- `02_Shared/ScriptableObjects/Weapons/Weapon_Bow.asset` (`weapon_bow_default`, profile `bow`) — no
  `ItemDefinition` references it.
- `02_Shared/Prefabs/Systems/Weapons/Guns/` — 24 equip prefabs, a **second** spread location alongside
  `01_Game/05_Combat/Weapons/`.
- `02_Shared/Prefabs/Systems/Clothing/` — 5 prefabs still under pre-migration slot names
  (`Back/`, `Head/`), which `UmaContentFolderMigration` did not touch because it only walks `01_Game/`.

### OPEN: weapon icon framing — computed framing disagrees with the render

Nine guns were repaired through `UmaWeaponRepair` (see below). Everything except icon framing is done
and verified. **The icons render, are wired, and use the correct clean background, but each weapon fills
only ~8% of its 1024×1024 canvas**, against ~70% for the pipeline-built melee icons.

This has now been diagnosed to the point where three plausible causes are **ruled out**, which is where
the next attempt should start rather than re-deriving:

- **NOT the zoom constant.** `UmaFinalStages.cs` passes `1f` and `UmaWeaponRepair.Icon.cs` passes
  `IconZoom = 1f`. Identical.
- **NOT oversized bounds, and NOT a shared-library prefab problem.** `Glock_Gun.prefab` is a 59-line
  prefab *variant* whose source resolves to the item's own `Model/Glock.fbx`. Measured
  `bounds.extents.magnitude` is ~1.0–1.15 for every gun and `size` is ~1.9 units long — comparable to
  the Katana. Each prefab has exactly one renderer.
- **NOT the models being authored at a small scale.** Same measurement.

`UmaWeaponRepair.ProbeIconBounds()` prints the per-item bounds and the *predicted* fill percentage. It
predicts **74–88%** for all eight guns, while the rendered PNGs show ~8%. **The framing formula and the
render therefore disagree, and the fault is in the render path, not the measurement.** Next step is to
instrument the render itself — `PreviewRoot`'s scale and the instance's world scale after
`SetParent(rig.PreviewRoot, false)`, and the camera's `orthographicSize` as actually applied at capture
time — rather than re-measuring the prefabs.

**Also ruled out since: `PreviewRoot` scaling.** `TryGetRenderableBounds` reads world-space
`renderer.bounds` (lines 509/514) *after* parenting, so a parent scale would be reflected in both the
bounds and the render and the fill percentage would not change.

**Suspect the probe's own figure before the render.** If `ProbeIconBounds` derives "fill" from the raw
max extent it ignores the fixed 30°/35° view direction and will overstate fill for any model not
presented broadside — in which case its 74–88% is not evidence that the render is wrong.

**Best remaining hypothesis (untested): the models had just MOVED.** The icons were rendered inside the
same job that relocated `Weapons/<Item>/<Item>.fbx` → `Weapons/<Category>/<Item>/Model/`, so a stale
import/bounds state at capture time would produce exactly this symptom. The supporting fact is that
`50_Cal` has the only correct-looking icon and is the only item whose icon was **moved rather than
re-rendered**. Test by re-rendering one gun to a scratch path and measuring it — if a fresh render is
correct, the entire fix is re-rendering the 8 and no instrumentation is needed.

**Tooling status at time of writing:** `ProbeIconBounds` and `ProbeBounds` work;
`ProbeRenderAtZooms(assetPath)` exists but **throws** on invocation (`Exception has been thrown by the
target of an invocation`, no inner message surfaced) — its inner exception needs surfacing before it can
be used. `QueueReicons` is **not implemented**, so nothing can currently re-render an already-repaired
item; that entry point is required for any fix on this path.

**Two traps found while looking for a way to re-render without new tooling:**

- **`InventoryIconRenderPipelineTool.BatchCaptureIconsFromWeaponsRootFolder()` is NOT safe to call over
  MCP.** It routes through `RunBatchCaptureIconsFromRootFolder`, which calls
  `EditorUtility.DisplayDialog` on the invalid-folder and no-prefabs paths (lines ~220 and ~230). A modal
  dialog blocks until clicked and would **wedge the editor** from an MCP call — the same hazard already
  recorded for `ItemsCatalogBuildTool`. Anything that batch-renders must go through `EditorJobQueue`.
- **The weapons batch path does NOT use zoom `1f`.** It passes `WeaponsBatchZoomInMultiplier` into
  `RunBatchCaptureIconsFromRootFolder`. If that constant is not 1, then the tool has always framed
  weapons differently from the per-item pipeline path, and `UmaWeaponRepair` calling
  `CapturePrefabIconToPath(..., 1f, ...)` would be using the wrong multiplier for weapons. **Check that
  constant first** — it is a cheaper lead than any of the instrumentation above, and it would explain why
  every weapon-shaped item rendered through the repair tool is under-scaled.

**ANSWERED: the constant is `2f`.** `InventoryIconRenderPipelineTool.cs:64` —
`private const float WeaponsBatchZoomInMultiplier = 2f;` — and the weapons batch menu passes it at line
199. So the tool has always framed **weapons** at 2× while both `UmaWeaponRepair` and `UmaFinalStages`
pass `1f`. **This is a real defect the repair introduced (it rendered weapons with the generic
multiplier) and the safe first fix is to pass `2f` for weapon icons.**

It is **not the whole story**: 2× zoom moves ~8% fill to ~16%, not to the ~74% the probe predicts and the
Katana achieves. Treat it as a confirmed contributing factor, apply it, and re-measure — do not stop here
and assume the framing is solved.

Note `50_Cal` is the outlier: its FBX measures `size=(190.98, 59.38, 65.48)`, i.e. ~100× the others.
Its icon was **moved**, not re-rendered, so it is unaffected — but anything that frames it will need to
handle that scale.

Byte size is the tell that exposed this: the eight new icons are 20–27 KB against 73–515 KB for the
existing ones. An existence check passes all eight.

### Known tooling defects (found while fixing stale paths; NOT yet fixed)

1. **`ItemDefinition` dual-home risk.** The batch tools compute `<ItemRoot>/<Slot>/<Item>/Data/…`, but on
   disk a consolidated item keeps its `ItemDefinition` in its own `Data/` folder
   (`…/Weapons/Melee/Katana/Data/Katana.asset`). The tools may therefore **create a second
   `ItemDefinition` instead of updating the existing one**. Pre-existing relative-path design, not a
   constant — the path constants were corrected around it, but the tools are not yet idempotent against
   the on-disk layout.
2. **Wrapper prefab naming mismatch.** The batch tools emit `Wrappers/Wrapper_<Item>.prefab`; shipped
   content is `Wrappers/<Item>_Wrapper.prefab`.
3. **`ZombieVariantPrefabBuildTool.cs`** points at dead `Assets/Prefabs/Zombies/`; the real prefab is
   `02_Shared/Prefabs/Systems/Zombies/Zombie Type1.prefab`.
4. **Four editor files already exceed the 500-line rule** at HEAD and were left over it:
   `InventoryIconRenderPipelineTool` 753, `WeaponEquipmentBatchTool` 776, `ItemsCatalogBuildTool` 642,
   `UmaItemConsolidation` 525.

### Paths that were dead, and now are not

`Assets/Systems/*` and `Assets/Prefabs/*` **do not exist**; `Assets/ScriptableObjects/` holds only
`Buildings/BuildingSaveRegistry.asset`. Eight editor tools pointed into those dead roots. The worst was
`ItemsCatalogBuildTool.ItemSaveRegistryPath`, which aimed the save registry at a folder that was never
there — so the registry silently never resolved. Canonical replacements: content under
`01_Game/05_Combat/Weapons/` and `01_Game/03_Characters/Clothing/`, ScriptableObjects under
`02_Shared/ScriptableObjects/{Items,Weapons}/`, icons under `02_Shared/Art/InventoryIcons/`.
`Legacy*` constants in those tools are deliberate discovery fallbacks and were left in place; both are
`IsValidFolder` no-ops now.

## 11. The skeleton, settled: we are authoring against the RIGHT rig

Recorded 2026-10-02. Four different bone counts had accumulated around this work — 120, 153, 158, 167 — and
they are not four answers to one question but **three different measurements of three different things**.
The rig itself was never in doubt once the names, rather than the counts, were compared.

### The counts are not comparable

| Count | What it actually measures |
|---|---|
| **120 / 121** | `SkinnedMeshRenderer.bones` — the skin-joint list in the FBX `Deformer`. Of these, only **102 carry any weight** (`weightedDistinct=102`, both sexes). |
| **153** | Bones Blender builds from the transform hierarchy — this is what our garments bind against. |
| **158** | Transform (`Model`) nodes in the FBX, less the one mesh node. Verified by direct binary parse. |
| **159** | Every `Model` object in the file, *including* the mesh node. Also exactly what a UMA `UmaTPose` declares. |
| **167** | **Not in any file.** An in-memory `SkinnedMeshRenderer.bones` array length at one moment in the exporter's report — and internally inconsistent with that same report, whose own bind-pose line sums to 158 (`restored 102` + `inherited 56`). |

### The proof is name-set equality, not counts

`scripts/blender/CompareRigs.py` imports each binary FBX into a clean scene and diffs bone **names**
against `uma_work.blend`. Both directions matter: "in ours only" catches a bone we invented, "in theirs
only" catches one we are missing.

| Rig | Bones | in ours only | in theirs only |
|---|---|---|---|
| `source_male` (`Male_Unified_binary.fbx`) | 153 | **0** | **0** |
| `source_female` | 153 | **0** | **0** |
| `generated_male` (runtime avatar) | 158 | **0** | 5 |
| `generated_female` | 158 | **0** | 5 |

The five extras are UMA's hierarchy wrappers — `Root`, `Global`, `Position`, `Hips`, `Uma_HumanMale`.

`scripts/Compare-UmaRigNames.ps1` then diffs our 153 against **all four** `UmaTPose` assets UMA actually
ships. Every variant declares 159 and every variant reports the same shape:

```
declared=159  ours=153  shared=153
in ours only  (0): (none)
in TPose only (6): Global, Hips, Position, <race>, UMA_<sex>_Rig, UMA_Human_<sex>
```

**159 = 153 + 6, exactly, for both sexes and all four variants.** There is no bone we are missing and none
we invented. The rig is correct.

- The `HumanMale` race asset references `Male_Unified_TPose_NoJaw.asset`; `HumanFemale` references
  `Female_Unified_TPose_Mecanim_Tight.asset`. Both 159. Resolve the TPose through `RaceData`, not by
  guessing a filename — the plain `*_TPose.asset` is **not** the one the male race uses.
- **`Hips` is a bone in UMA's declaration but not a bone in our Blender rig** — Blender makes it the
  *armature object* name instead. This is an importer convention, not a missing bone, and it is why the
  earlier "`Hips` is missing but is `RequiredBones[0]`" concern was raised and then retracted:
  `UmaValidateRigStage.HasBone` matches `renderer.bones` on a live avatar, where `Hips` **is** a bone.

### Ground truth without an importer

`scripts/blender/ScanFbxNodes.py` parses binary FBX directly, so no importer's opinion can hide a node.
All four files contain **exactly 159 `Model` objects, 159 unique, zero duplicates**:

| File | Subtypes |
|---|---|
| `HumanMale.fbx` / `HumanFemale.fbx` (generated) | `LimbNode=157, Mesh=1, Root=1` |
| `Male_Unified_binary.fbx` | `LimbNode=119, Mesh=1, Null=38, Root=1` |
| `Female_Unified_binary.fbx` | `LimbNode=120, Mesh=1, Null=37, Root=1` |

**Two traps in that parser, both of which cost a run:**

- **A leaf node has no terminating null record.** Only nodes *with children* are null-terminated, so a
  child loop that relies on the null record makes a leaf swallow its next **sibling** and silently
  desynchronises the entire parse — which presents as a hang, not as an error. Bound the child loop by the
  **parent's end offset** and reject any record whose `endOffset` does not advance.
- **The object name is not property 0.** Objects written by the FBX SDK carry a UID first; the identifier
  is the *next* property, encoded `Name\x00\x01Type`, with the subtype (`LimbNode`/`Null`/`Mesh`) after it.
  Reading `props[0]` finds integers and reports "0 models" against a file that plainly has them.

### Tooling added

- `scripts/blender/CompareRigs.py` — FBX bone-set diff vs the working blend (headless, read-only).
- `scripts/blender/ScanFbxNodes.py` — importer-free binary FBX object listing.
- `scripts/Compare-UmaRigNames.ps1` — TPose-vs-rig name diff.
- `Assets/Editor/UmaExport/UmaRigDump.cs` — queueable Unity-side dump (`UmaRigDump.Queue()`) of every
  `UmaTPose` and the source FBX skin joints to `artifacts/uma-export/unity-rig-dump.txt`.

**A path trap worth remembering:** `EditorJobQueue.ArtifactDirectory` is `<root>/artifacts/jobs`, **not**
the project root. Combining it with a project-relative report path nests the result
(`artifacts/jobs/artifacts/uma-export/…`) and writes a file nothing will ever look for while still
reporting success. Resolve project-relative report paths against `Path.GetDirectoryName(Application.dataPath)`.

## 12. Making the shirt texturable: UV repair and a deliberate re-unwrap

Recorded 2026-10-02, on `Shirt_Fix` in `artifacts/uma-export/uma_work.blend`. The garment is now
**2589 verts / 2507 faces, all smooth, 4 UV islands, 0 faces without UV area**.

### The "4 faces" were 10, in two kinds

A UV-area scan found ten faces with no UV area, and they were **not** one bug:

| Faces | 3D area | UVs | Fix |
|---|---|---|---|
| 614, 622, 291, 745, 746, 703 | 2.0e-5 .. 2.7e-5 m² | all four corners at the **same u** | re-projected |
| 401, 607, 701 | 1.3e-7 .. 3.5e-6 m² | all four corners **identical** | re-projected |
| 2407 | **0.0** | identical | **deleted** |

The repair fits `UV = M·(x,y,z) + t` by least squares over the vertices of an adjacent face that
shares an edge and has valid UVs, then applies it. That keeps the new UVs continuous with the island
the face belongs to instead of dropping it somewhere arbitrary.

**A zero-3D-area face can never be fixed by projection** — any affine map sends zero area to zero
area — so 2407 had to be deleted. Deleting it also removed 2 coincident vertices.

### Re-unwrapping: why smart projection was not enough

The original layout was machine-made and badly fragmented: **103 islands, 55 of them a single face,
692 seam edges**, using 40% of the tile. Texel density was *even* (p95/p05 = 1.34), so the problem was
purely fragmentation — and 55 isolated faces cannot be painted across.

An angle-limit sweep of `uv.smart_project` plateaus well short of usable:

| angle | islands | seam edges | density spread | tile used |
|---|---|---|---|---|
| (original) | 103 | 692 | 1.34 | 40.0% |
| 45° | 180 | 1018 | 1.08 | 66.7% |
| 60° | 108 | 771 | 1.22 | 61.3% |
| 75° | 95 | 681 | 1.29 | 59.0% |
| 85° | 73 | 532 | 1.40 | 49.6% |

**73 islands is still unusable for painting**, so the seams were built deliberately instead:

- **Armhole seam (93 edges)** — the shirt is skinned to the UMA skeleton, so the boundary between
  faces dominated by *arm* bones and faces dominated by *torso* bones **is** the armhole. One loop
  per arm. This is exact and needs no geometric heuristic.
- **Side seam (83 edges)** — on a torso tube the front half and back half meet exactly where the
  surface crosses `y = 0`, which yields one curve per side running neck → waist.

With the existing neck / cuff / waist boundaries that gives **4 islands**:

```
islands 73 -> 4      largest [1021, 942, 294, 250]     single-face islands 55 -> 0
seam edges 532 -> 176      tile used 49.6% -> 63.5%      faces without UV area: 0
```

**The trade, made deliberately:** p95/p05 density spread rose 1.40 → **2.52**. For a garment about to
be painted, 4 islands at 2.5× density variation beats 73 islands at 1.4×, because 73 islands cannot be
painted across at all. `uv.average_islands_scale()` did **not** help (2.46 → 2.52), which proves the
variation is intra-island distortion at the armpits, not a per-island scale mismatch — so do not reach
for it again to fix this.

### Blender-MCP context traps (each of these cost a run)

Driving Blender's operators from inside `execute_code` is fragile in ways that fail *silently*.

1. **Never call `wm.open_mainfile` in a script that then uses operators.** Measured: after a reload,
   `bpy.ops.object.mode_set(mode="EDIT")` **does nothing and raises nothing** — `context.mode` stays
   `OBJECT` — and every UV operator then fails its poll with "context is incorrect". Work on the file
   that is already open, and take backups with `shutil.copy2`, which never touches Blender's context.
2. **Leaving a `temp_override` block reverts the context.** Entering edit mode in one `with` block and
   calling the operator in a second block fails, because the second block sees object mode again. Keep
   the whole mode_set → operator → mode_set sequence inside **one** block.
3. **The minimal override is the working one.** `temp_override(active_object=…, object=…,
   selected_objects=[…], selected_editable_objects=[…])` works. *Adding* `window`/`screen`/`area` to
   it is what broke it.
4. **`mesh.select_all` polls False here** (it wants a 3D-view area, and `execute_code` runs with
   `area=None`), while `uv.select_all`, `uv.unwrap`, `uv.smart_project`, `uv.pack_islands` and
   `uv.average_islands_scale` all poll True in edit mode. Set selection through
   `mesh.polygons/edges/vertices[].select` instead — it carries into edit mode.
5. **An exception escaping while the mesh is in edit mode strands Blender in `EDIT_MESH`**, and in that
   state **`mesh.uv_layers.active.data` reads as length 0**. That looks exactly like total UV data loss
   and is not — switching back to `OBJECT` restores all 10033 entries. Always put the mode restore in a
   `finally:`.
6. **`bmesh.ops.find_doubles` returns `None`** in this build, so counting coincident vertices must be
   done with a `mathutils.kdtree` instead.
7. **The bridge loses its response whenever a script saves the .blend** (and after long renders), while
   `ping` keeps answering. The work still completes. Write the report to a file *incrementally*, after
   every step, and read the file rather than trusting the response.

### A rejected "fix" worth not repeating

Welding the 16 coincident vertices does remove the single zero-area face, but it converts **15 quads
into triangles** and drops **16 boundary edges**, reshaping the neck and cuffs. `dissolve_degenerate`
at 0.1 mm is worse still: 22 triangles, 4 pentagons, 22 boundary edges lost. The mesh was already
2507 quads + 1 ngon9; the ngon triangulates on export and the zero-area face is invisible, so the
topology is deliberately left alone. **Sliver-chasing costs more than it buys here.**

## 13. Exporting a garment to the inbox — two traps that fail silently

Recorded 2026-10-03. Working script: `scripts/blender/ExportShirtToInbox.py` (headless, never saves the
blend). Output: `Assets/00_Inbox/Models/Chest/TestShirt/TestShirt.fbx` — 154 bones, all 2564 vertices
weighted, 1–4 influences, world size identical to source to 4 decimals.

### Trap 1 — a HIDDEN object cannot be selected, and `select_set` fails SILENTLY

The first export produced a static mesh: **1 Model object, 0 Deformers, no vertex groups at all.** The
mesh exported and the armature did not, even though both were "selected".

```
context.selected_objects at start: ['Shirt_Fix']
after select_set, selected_objects: ['Shirt_Fix']   <- armature never got selected
active=Hips                                          <- but `active` DID take
...
Hips       hide_get()=TRUE   visible_get()=FALSE   collections=['Collection']
Shirt_Fix  hide_get()=FALSE  visible_get()=TRUE    collections=['Scene Collection']
```

The armature was hidden with the **eye icon** — `hide_get()`, a per-view-layer hide, *not*
`hide_viewport`. In that state `Object.select_set(True)` does nothing and raises nothing, and the object
is skipped by `use_visible` too, so **both** filters drop it. `hide_viewport` was `False` throughout, so
testing only that flag would have missed this entirely.

**Fix, and the rule to follow:** never rely on selection or visibility for an export. Reduce the scene
to exactly the objects you want (`bpy.data.objects.remove` needs no operator) and export with **no
filter at all**. Detach the armature from its EMPTY ancestor chain first, **preserving `matrix_world`**,
or dropping those ancestors moves the garment.

### Trap 2 — the rig has no `Hips` BONE, and `RequiredBones[0]` is `Hips`

`HasBone` matches `renderer.bones`. In the 2014 source FBX `Hips` is the **root node**, which Blender
turns into the **armature OBJECT's name** — it never becomes a bone. A garment exported straight from
the source rig therefore has 153 bones and no `Hips`:

| file | bones | `Hips`? | rootBone |
|---|---|---|---|
| export from the source rig, before the fix | 153 | **False** | LowerBack |
| pipeline's own `Chest/TestShirt/Model/TestShirt.fbx` | **158** | **True** | Uma_HumanMale |
| export after synthesising the bone | **154** | **True** | Hips |

The existing working garment has **158** bones because it came from a **generated UMA avatar**, whose
skeleton is the 153 plus `Root`, `Global`, `Position`, `Hips`, `Uma_HumanMale` — UMA's canonical
skeleton really does have `Hips` as a bone. **The source rig is what is missing it, not the exporter.**

**Fix:** synthesise a `Hips` bone at export time — head at the mean of the existing roots' heads
(`LowerBack`, `LeftUpLeg`, `RightUpLeg`), `use_deform=False`, and reparent those three to it. Because
`edit_bone.head`/`tail` are armature-space, leaving them untouched preserves every existing bone's rest
position and the skinning is unchanged; `AlignBindPosesStage` then matches it to the race by name hash.
Synthesising at export time keeps the blend unmodified, but the blend and the export then disagree about
the rig. Adding the bone to the source rig permanently is the alternative, and is a rig change that
wants a deliberate decision.

`T-Shirt1.fbx` is **not** a usable reference: Unity reports **no `SkinnedMeshRenderer`** for it at all,
and its mesh object carries scale 0.6279 with a 1.21 m wingspan against a 0.61 m shirt. It is the
oversized old shirt, not a template.

### Verifying an export without trusting an importer

Scan the container directly (`scripts/blender/ScanFbxNodes.py` parses binary FBX with no importer) and
count `Model` / `Deformer` objects — a static mesh shows `Model=1, Deformer=0`, which is the exact
signature of Trap 1. Then confirm in Unity, because `renderer.bones` is what `ValidateRig` reads:
`Hips present`, `required missing`, `rootBone`, weighted-vertex count.

## 14. Presets, the flat inbox, and the step view

Recorded 2026-10-03.

### The category is now CHOSEN, not inferred

`ItemPipelineDiscovery` used to read the category from the inbox **folder name** and refuse anything it
could not classify. That made a path load-bearing — renaming a folder silently changed which branch of
the stage DAG ran — and it meant the operator's intent was never stated, only implied by where they put
a file. The category now comes from an `UmaPipelinePreset` (`Assets/Editor/UmaContent/UmaPipelinePreset.cs`)
chosen **per item** in the window.

| Concern | Owner |
|---|---|
| Finding the model, and the item name | `ItemPipelineDiscovery` — **filesystem only**, still never touches the AssetDatabase |
| Which family and category | `UmaPipelinePreset` — `Kind` + `WardrobeSlot`/`WeaponCategory` |
| Choosing it, per item | `ItemPipelineWindow.Presets.cs` — dropdown per row, plus multi-select bulk assign |

Discovery and presets are deliberately split: presets are **assets**, and the property that lets the
window show the plan before anything runs is that discovery never reads the AssetDatabase. So a candidate
leaves `Scan` with **no preset attached**, and the window calls `AttachPreset`. A model with no preset is
**refused with the reason "no preset assigned - choose one"**, which is an unfinished decision (amber)
rather than an error (red).

**Assignments are keyed by ITEM NAME, not row index.** A re-scan can reorder or add rows, and an
index-keyed table would silently move one item's preset onto another — exactly the wrong-recipe failure
the old refusal logic existed to prevent. The two parallel lists are `[SerializeField]` so they survive
the domain reload a live run causes.

`UmaPipelinePresetLibrary.CreateDefaults()` generates **29** presets from the registry's own vocabulary —
23 usable wardrobe slots (`None` excluded) + 6 weapon categories — so a race that gains a slot cannot
leave the preset list behind. Idempotent.

### The inbox is FLAT

```
Assets/00_Inbox/Models/<Item>.fbx            one loose model per item
Assets/00_Inbox/Models/<Item>/<model>.fbx    one folder per item, model plus textures inside
```

No category level. One level of item folder only — deeper nesting would make "which model is the item"
ambiguous, and that is a refusal rather than a guess.

**Consequence to know about:** the inbox is inside `Assets/`, so Unity imports whatever lands there with
**default** importer settings *before* the pipeline sees it — including a material import mode that
auto-creates materials. `IngestStage` still copies the file to `<ItemFolder>/Model/` and re-imports
**that** copy with the correct settings (`animationType=Generic`, `importAnimation=false`,
`materialImportMode=None`), so pipeline output is unaffected; only the inbox copy is imported loosely.

### The step view

`ItemPipelineWindow.Steps.cs` is modelled on the World Builder hub: one collapsible section per stage
family, a duration and an ok/failed count per step, and the first error inline. The section is **derived**
from `UmaContentPipelineRegistry.IsApplicable` (both kinds → `Shared`, clothing only → `Clothing`,
weapon only → `Weapon`) because this registry declares no section field — deriving it keeps the grouping
honest without adding a field the runner would have to maintain.

**Per-stage timings are written to disk, not held in memory.** `UmaContentPipelineRunner` times each
stage and appends an `UmaStageTiming` to `ItemRunResult.Timings`; the batch folds those into
`artifacts/item-pipeline/stages.txt`, one line per stage:

```
stage|ms|ok|failed|firstError
```

A live run causes a **domain reload**, which would clear any static holding them — so the window re-reads
the file on the job-finished edge. A **dry run writes no summary at all**, so the window keeps showing the
last REAL run's timings instead of replacing them with zeros that would read as "instant".

### Verified end to end

```
routing=per-item preset (the inbox folder name is not read as a category)
Runnable  Chest  TestShirt/TestShirt          preset=Chest
PLAN  Clothing  Chest/TestShirt  (11 stage(s))
EnsureFolderLayout -> Ingest -> ValidateRig -> BuildSlot -> AlignBindPoses
  -> BuildOverlay -> BuildRecipe -> BuildItem -> IconCapture -> Register -> Verify
items=1 ok=1 failed=0 refused=0
```

A live run then produced real per-stage timings, and **`ValidateRig` passed**:
`rig OK: all 12 required bones present, 2752/2752 vertices weighted` — which also proves §13's
synthesised `Hips` bone works.

### RESOLVED — `BuildSlot` no longer fails (was: `FindRoot` NRE on a source-rig export)

> **RESOLVED.** The NRE below was real and is fixed: the export now synthesises the full wrapper chain
> `Uma_HumanMale -> Root -> Global -> Position -> Hips` (§13), so the hard-coded `rootBone` resolves and
> `BuildSlot` passes — measured `BuildSlot|6035 ms|ok=2 failed=0`. The diagnosis is kept because it is the
> reason the wrappers exist. **But note the follow-on:** once `Root` existed, passing it as `rootBone`
> turned out to be the WRONG choice — see §15, which changes it to `Global`.

```
NullReferenceException
  at UMA.UMAMeshData.FindRoot(Transform rootBone, Transform[] bones)   UMAMeshData.cs:975
  at UMA.UMAMeshData.UpdateBones(...)                                  UMAMeshData.cs:886
  at UMA.UMAMeshData.RetrieveDataFromUnityMesh(...)                    UMAMeshData.cs:593
  at UMA.SlotDataAsset.UpdateMeshData(...)                             SlotDataAsset.cs:1019
  at UMA.Editors.UMASlotProcessingUtil.CreateSlotData(...)             UMASlotProcessingUtil.cs:314
```

`UmaBuildSlotStage` passes **`rootBone = "Root"`** (hard-coded). Measured on the ingested model:

```
ASSET / INSTANCE   rootBone=Hips   bonesNull=0/154
instance transforms=157   contains a transform named Hips=True
                          contains a bone named Root=False        <-- never exists in this rig
```

**`Root` exists in a GENERATED UMA avatar** — the same 5 wrappers (`Root`, `Global`, `Position`, `Hips`,
`Uma_HumanMale`) that §13 found — and NOT in the rig exported from the 2014 source FBX, whose root is
`Hips`. The working `Chest/TestShirt/Model/TestShirt.fbx` in this project came from a generated avatar,
which is why it worked.

Two candidate fixes, neither applied yet because they disagree about where the adapter belongs:

- **Synthesise a `Root` bone in the export**, as §13 does for `Hips`, so the export matches UMA's
  canonical skeleton. Keeps the stage untouched and matches the garment that already works.
- **Pass the rig's real root** (`Hips`) instead of the literal `"Root"`, i.e. resolve `rootBone` from the
  model rather than hard-coding it. Fixes it for any rig, but changes stage semantics.

Whichever is chosen, the other wrapper bones may matter later for the same reason.




## 15. The garment was distorted: three separate space bugs, and how each was found

Symptom: the item equipped correctly, sat in the right place, and was **completely distorted** — smeared
geometry, not a misplaced shirt.

`AlignBindPoses` reported `worstBindPoseDelta before=2.198087 after=0.000000`. That number is the whole
diagnosis, and reading the stage is what makes it interpretable: `UmaAlignBindPosesStage` **unconditionally
overwrites** `poses[i] = racePose`, so `after` is trivially zero and only `before` carries information.
A `before` near zero means the garment was already authored in the race's space; a large one means it was not.

**Where the race's bindposes actually come from** decides what "the race's space" means.
`UmaRaceSkeleton.TryLoad` does NOT read a skeleton asset — it loads the base race recipe and harvests
`bindPoses` out of each **base slot's meshData**. So the reference space is the *body mesh's mesh-local
space*, and the target is measurable rather than a matter of opinion:

```
MaleTorso   min=(-0.6401,-0.1965,1.0561) max=(0.6401,0.1709,1.7363) size=(1.2802,0.3674,0.6802)
```

Metres, up in Z, origin at the feet. All 9 HumanMale base slots agree, and all 9 report `RootBoneName='Global'`.

### Bug 1 — Blender's 0.01 armature scale decided the mesh space

`ExportShirtToInbox.py` exported with the armature object at **scale 0.01** (the 2014 source rig's scale).
Blender exports a *skinned* mesh's vertices in **armature space** and compensates on the node, so a
0.01-scale armature divides the vertices by 100 and puts `x100` on the node. Unity then folded that into a
file scale of its own. Net world position was correct the whole time, which is exactly why this hid: the
garment *looked* plausible in the viewport and only UMA's bindpose replacement exposed the mismatch.

**Fix:** bake the object scale into the bone data at the top of the export, so the rig is authored at unit
scale with metre-scale coordinates — how UMA's own content is authored.

```python
armature.data.transform(Matrix.Scale(scl.x, 4))
armature.matrix_world = Matrix.Translation(loc) @ rot.to_matrix().to_4x4()
```

**The obvious implementation is WRONG.** Scaling each bone in a loop —

```python
for bone in armature.data.edit_bones:
    bone.head = bone.head * scl.x      # DO NOT DO THIS
    bone.tail = bone.tail * scl.x
```

— double-scales every **connected** child, because setting a connected child's head also moves its parent's
tail. Measured on a toy rig with one connected chain: **0.350 m** of bone drift; on the real rig **1.047 m**.
`Armature.transform(matrix)` and `bpy.ops.object.transform_apply(scale=True)` both measure **0.000000**.
The export now asserts this and aborts if a bone moves more than 1e-4, which is how the loop was caught
rather than shipped.

### Bug 2 — Unity's `useFileScale` re-scaled the mesh on import

With the FBX now in metres, `ModelImporter` still applied `useFileScale=True, fileScale=0.01` — Unity read
the FBX's unit declaration and divided the mesh-local vertices by 100 again, compensating on the node.

Measured on the *same file*, differing only in this flag:

| `useFileScale` | mesh-local size | node `localScale` |
|---|---|---|
| `true` (default) | `(0.0061, 0.0038, 0.0075)` | `(100,100,100)` |
| `false` | `(0.6097, 0.3798, 0.7489)` | `(100,100,100)` |

**Fix:** `importer.useFileScale = false` in `UmaIngestStage`. Note this makes the pipeline's contract
"every inbox FBX is in metres" — an FBX authored in centimetres will come out 100x too big, which is
exactly what happened to the second inbox item until it was re-exported. Both items must be written by
`ExportShirtToInbox.py`.

The residual `x100` that Blender writes onto the armature and mesh **nodes** is harmless: UMA builds its
bone hierarchy from the race skeleton and consumes only `vertices`, `boneWeights` and `bindposes`, so the
imported node transforms are never used at runtime.

### Bug 3 — `rootBone` was `"Root"`, and every UMA slot says `"Global"`

`UmaBuildSlotStage` hard-coded `rootBone = "Root"`. That becomes `UMAMeshData.RootBoneName`, the bone whose
rest space the mesh-local vertices are expressed in. Measured: **all 9 HumanMale base slots report
`RootBoneName='Global'` and none reports `'Root'`.** Both bones exist in the wrapper chain, so naming the
wrong one binds the garment against a node whose rest transform is not the space the vertices are in.

**Fix:** `rootBone = "Global"`.

### The result, and the number that is still not zero

After all three fixes, `ValidateRig` reports `mesh=T-shirt verts=2752 bones=158`, and the produced slot's
vertices land in exactly UMA's convention:

| | x | y | z |
|---|---|---|---|
| `MaleTorso` (UMA) | ±0.640 | −0.197..0.171 | 1.056..1.736 |
| our `T-shirt` slot | ±0.305 | −0.164..0.216 | 0.997..1.746 |

**`before` is still 3.121, not ~0, and that is now expected rather than a failure.** It compares OUR FBX's
own bindposes (Unity computes them from our imported hierarchy, which carries the synthesised wrapper bones
and the `x100` node) against the race's. `AlignBindPoses` replaces all 20 of them, and the replace is only
valid if the VERTICES are in the race's space — which the table above is the evidence for. Do not chase
`before` to zero; check the vertex bounds instead.

### Verifying a garment has to happen ON A BODY

Neither existing signal could see this. The item icon renders the **raw prefab**, which proves the mesh is
coherent and says nothing about where skinning puts it; `Verify` counts vertices and bones, which a garment
passes while sitting nowhere near the body.

`UmaWornPreviewJob.Queue(recipePath, race)` builds a bare avatar and a dressed one, reports both sets of
world bounds, and renders front/back/side to `artifacts/uma-export/worn-<recipe>-*.png`. The numeric half is
the useful half:

```
bare bounds center=(0.000, 0.985, 0.000) size=(0.551, 2.031, 0.842)
worn bounds center=(0.000, 0.985, 0.000) size=(0.506, 2.031, 0.846)
growth  center=(0.000, 0.000, 0.000) size=(-0.045, 0.000, 0.004)
```

An identical centre and a few centimetres of growth is a garment that fits. A mis-bound mesh inflates the
bounds instead.

**Two traps in that tool, both paid for:**

- **UMA avatars face +Z.** The first version put the "front" camera at -Z and every front render was the
  character's back.
- **Two avatars both default to the origin.** Rendering one framed BOTH, so the "bare" shot came back with
  the garment draped over it and the body poking through the chest — which reads as a poke-through bug that
  is not there. They are now offset ±1.1 m.

### STILL OPEN — `hides=MaleTorso` also deletes the arms

The worn render shows the torso correctly clothed and **no arms at all**, with the hands floating at hip
level. Cause, measured — `MaleTorso` owns 12 arm bones and 758 vertices:

```
MaleTorso  bones=27  arm=12  leg=2  verts=758
   owns LeftArmAdjust, LeftForeArmAdjust, LeftForeArmTwistAdjust, LeftHand, LeftHandFinger05_01,
        RightArmAdjust, RightForeArmAdjust, RightForeArmTwistAdjust, RightHand, RightHandFinger05_01,
        LeftShoulderAdjust, RightShoulderAdjust, Left/RightTrapezius, ...
```

So `hides=MaleTorso` — written to stop the body poking through the shirt — also removes the arms, and a
short-sleeved shirt cannot hide that slot without taking them with it. The sleeves then appear to point
upward because they follow the (now invisible) raised arm bones.

UMA's mechanism for hiding only the covered triangles is a **`MeshHideAsset`**, not a whole-slot `Hides`
entry. That is the likely fix and it is NOT done.


## 16. The sleeves, and a control experiment that makes garments judgeable

The garment fits the torso correctly but its **sleeves fly up**, while UMA's own garments on the same body are
perfect. This section records what has been RULED OUT by measurement, because that is the part that stops the
next attempt repeating it.

### `hides=MaleTorso` was wrong, and it was deleting the arms — FIXED

`UmaContentPipelineRegistry.BodySlotFragmentsToHide` mapped `Chest -> "Torso"`, so every Chest garment hid
`MaleTorso`. That slot is not just a torso. Measured, it owns **27 bones and 758 vertices including the whole
arm** — `LeftArmAdjust`, `LeftForeArmAdjust`, `LeftForeArmTwistAdjust`, `LeftHand` and the mirrored right
side — so hiding it to stop poke-through also deleted the arms, leaving the hands floating at hip level.

UMA's own content is the precedent, and it is unanimous. Of **99** stock wardrobe recipes, every shirt-type
garment hides **nothing**:

```
MaleShirt1/2/3        slot=Chest  hides=-
FemaleShirt1/2/3/4    slot=Chest  hides=-
GirlShirt1            slot=Chest  hides=-
MaleChallengerTorso   slot=Chest  hides=-
ToonCropTShirt1       slot=Chest  hides=UMA_Toon_TORSO-Female   (a TOON body, not a HumanMale slot)
FemaleTankTop_Recipe  slot=Chest  hides=-
```

`Hides` is used only by garments that **replace** the body part: `MaleJeans`/`MalePants` hide `MaleLegs`,
`MaleGloves` hides `MaleHands`, `MaleChallengerBoots` hides `MaleFeet`, and the full-body
`MaleRobe`/`ClothRobeRecipe` hide `MaleTorso,MaleLegs`. The single shirt that trims the body at all is
`MaleHoodie`, via a per-triangle `MeshHideAsset` on the neck (`HoodieNeckMeshHide -> MaleTorso`) — **not** a
whole-slot `Hides`.

`Chest` now hides nothing. A garment that genuinely replaces the torso must say so explicitly rather than
inherit it from its wardrobe slot. If per-triangle trimming is ever needed the mechanism is
`pUMATextRecipe.MeshHideAssets` -> `MeshHideAsset`, which hides triangles of a **named slot** and leaves the
rest of it alone; `DynamicCharacterAvatar` collects them into a `MeshHideDictionary` keyed by `AssetSlotName`
and `UMAData.UMARecipe.UpdateMeshHideMasks` sets `sd.meshHideMask` for the matching slot.

### The control experiment — do this first next time

Rendering our garment and calling it wrong is not evidence, because a garment can look wrong and be right.
`UmaWornPreviewJob.Queue(recipePath, race, stockRecipePath)` builds three avatars **in one frame**:

| avatar | what it is |
|---|---|
| Bare | the race alone — the measuring stick |
| Worn | our recipe |
| Stock | **UMA's own `MaleShirt1`**, through the same `BuildCharacter` + `GenerateSingleUMA` path |

The stock avatar is the control that makes the comparison meaningful. Repeatedly during this investigation a
garment looked broken when the two avatars were simply at **different points in an idle clip** — each avatar
carries its own `Animator`, so a bare render and a worn render taken separately are two different poses. One
frame fixes the pose by construction.

Measured with the control: **UMA's `MaleShirt1` fits perfectly; ours has a sleeve flying up and a hole in the
chest.** That is the evidence that the defect is real and ours.

### Ruled out, each by measurement

- **The mesh.** Rendered raw, from front/side/top, it is a correct t-shirt with the sleeves pointing
  down-and-out. Not a modelling problem.
- **The vertex space.** The produced slot is metres, up in Z, origin at the feet, and its ranges sit inside
  the body's: our `x +-0.305  y -0.164..0.216  z 0.997..1.746` against `MaleTorso`'s
  `x +-0.640  y -0.197..0.171  z 1.056..1.736`.
- **The weights.** Correct in Blender *and* correct as stored in the slot. Sleeves land on the arm bones:
  `left sleeve -> LeftArmAdjust 79%, LeftShoulderAdjust 13%`, `right sleeve -> RightArmAdjust 79%`, torso ->
  spine bones, collar -> trapezius. `ManagedBonesPerVertex=2752`, all `8714` weights consumed.
  (Note the slot stores weights in the MODERN layout — `ManagedBonesPerVertex` + `ManagedBoneWeights`
  (`BoneWeight1[]`). `boneWeights` (`UMABoneWeight[]`) is **empty**, length 0, and reading only that field
  looks exactly like "the garment has no weights at all".)
- **The animation.** `Animator.enabled = false` does not change it.
- **A posed export.** `CheckArmaturePose.py`: **0 of 153** bones have a posed head differing from their rest
  head. The rig is exported at rest.
- **`RootBoneName`.** Was `"Root"`; now `"Global"`, matching all 9 HumanMale base slots.

### What the evidence actually points at

`AlignBindPoses` IS load-bearing, and the experiment proves it: run the pipeline only as far as `BuildSlot`
(`QueueBatchForPreset(..., targetStage: "BuildSlot")`) so the slot keeps OUR bindposes, and **the garment
disappears entirely** — the avatar renders fully naked. With the race's bindposes it is visible but the
sleeves are wrong. So our own bindposes are not merely different, they are inconsistent with our own mesh.

The per-bone comparison says why they differ. Our bones are at **the same distances** from the mesh origin but
with **different rest orientations**:

```
LeftTrapezius    ours t=(-0.094, 0.099, 1.676)   race t=( 0.094, 0.100, 1.676)   |t| 1.682 vs 1.682
LowerBackAdjust  ours t=( 0.000, 0.015, 1.142)   race t=( 1.142, 0.000,-0.039)   |t| 1.142 vs 1.143
Spine1Adjust     ours t=( 0.000, 0.062, 1.503)   race t=( 1.503, 0.000, 0.063)   |t| 1.503 vs 1.504
```

`MaxElementDelta` compares all 16 elements, so a rotated bindpose reads as a large *translation* delta — which
is what `before=3.121256` is. **That number is not itself the bug** (the bindpose maps mesh-local to
BONE-local, so its axes are the bone's, not the world's), but it is the symptom of the real difference: our
rig's bone orientations are not UMA's.

**Do not chase `before` to zero.** The falsifiable check is the vertex bounds against `MaleTorso`, and then the
control render.


## 17. RESOLVED: the garment was 180 degrees round, and the poke-through underneath it

### The measurement that found it

Every earlier check passed because every earlier check was the wrong shape. Bounds, weights, bindpose
magnitudes and the mesh-space check all agreed, and the garment still deformed wrongly. The check that
worked compares the garment to the body **anatomically** rather than dimensionally:

> For each garment vertex, find the distance to the nearest vertex of the RACE's own `MaleTorso`, and do it
> for each candidate transform of the garment.

A garment in the right space sits **5-40 mm** off the body surface. Measured:

| transform | median | p90 |
|---|---|---|
| `rotZ 180` | **0.0222 m** | 0.0362 |
| `identity` | 0.0468 m | 0.1095 |
| `rotY ±90` | 1.4590 m | 1.7085 |
| `rotX ±90` | 1.6663 m | 1.8605 |

**The model was facing backwards.** `rotZ 180` ties with `mirrorY`, which fits equally because the body is
left-right symmetric; a rotation is the sane reading and a mirror would ship a handedness flip.

Applied in `ExportShirtToInbox.py` as a rotation of the armature and the mesh **together** (so their
relationship, and therefore the skinning, is untouched). Re-running the SAME measurement afterwards swapped
the two rows exactly:

```
            before      after
identity    0.0468  ->  0.0222
rotZ 180    0.0222  ->  0.0468
```

That is the cleanest confirmation available: the applied transform is precisely the inverse of the error.

### Why nothing else could see it

**Bounds cannot.** A torso is roughly elliptical, so a garment rotated front-for-back has near-identical
extents and still "roughly covers" the torso. Our slot measured
`x ±0.305  y -0.164..0.216  z 0.997..1.746` and `MaleTorso` measures
`x ±0.640  y -0.197..0.171  z 1.056..1.736` — every one of those ranges reads as compatible, and the y
centre differed by only 39 mm. That 39 mm was the entire clue and it was not enough on its own.

**`worstBindPoseDelta` cannot.** It stayed at `3.121256`, *unchanged*, across the fix — because bindposes are
**invariant under a rotation applied to both the armature and the mesh**:
`bindpose = bone.worldToLocal * mesh.localToWorld`, so a common `R` cancels. §15 said "do not chase `before`
to zero"; §16 added "check the vertex bounds instead". Both were still too weak. **The falsifiable check is
the nearest-neighbour fit against the race's own slot mesh.**

**A pose-controlled render was not needed after all.** The apparent "sleeves flying up" survived every render
because it was real, not because of animation drift.

### The guard that fired on its own fix

The export script asserts that normalising the rig to unit scale does not move anything (`> 1e-4` aborts).
The 180-degree rotation was first inserted *above* that check, so the check compared pre-rotation bone
positions against post-rotation ones and aborted with `bones 1.521149, garment 0.037164`. **The guard was
right and the placement was wrong** — the rotation must run AFTER the verification, since it moves everything
on purpose. Worth keeping as a pattern: a guard that fires on a deliberate change is telling you the change
is in the wrong place in the sequence.

### What is left: the garment has no clearance from the body

With orientation fixed the wings are gone and the shirt sits on the torso with both arms visible — but the
body pokes through it. Measured as the garment's front-most depth minus the body's, per height slice,
restricted to `|x| < 0.25` so `MaleTorso`'s arms do not contaminate the comparison:

```
height   body max|y|   shirt max|y|   clearance
1.10        0.1636        0.1488       -0.0148   POKE-THROUGH
1.20        0.1708        0.1632       -0.0075   POKE-THROUGH
1.30        0.1709        0.1636       -0.0073   POKE-THROUGH
1.40        0.1661        0.1596       -0.0065   POKE-THROUGH
1.50        0.1507        0.1433       -0.0074   POKE-THROUGH
1.60        0.1191        0.1199       +0.0008   ok
1.70        0.0405        0.0502       +0.0096   ok
```

A near-uniform **7-15 mm inward** offset across the entire torso. This is why `hides=MaleTorso` was reached
for originally — the symptom was real, and hiding the body was the wrong cure for it.

Two legitimate fixes, and they are not equivalent:

- **Give the garment clearance** — displace the shirt ~15-20 mm along its normals in Blender. This is the
  modelling fix, it is what UMA's own garments have (which is why all 99 of their shirts hide nothing), and
  it keeps the body intact underneath. Requires touching the source mesh.
- **`MeshHideAsset`** — hide only the covered triangles of `MaleTorso`, leaving the arms. This is UMA's own
  mechanism (see `MaleHoodie`'s `HoodieNeckMeshHide -> MaleTorso`) and needs no mesh edit, but it is a
  per-recipe asset and it does not fix the underlying fit.

Do **not** go back to a whole-slot `hides=MaleTorso`: that is what deleted the arms (§16).


### APPLIED: 18 mm normal displacement at export

`ExportShirtToInbox.py` now displaces the garment along its vertex normals, **after** the mesh transform is
baked (so the vertices are in world metres and the offset is a plain metres value) and **before** the
wrap-chain and export steps:

```python
OUTWARD_CLEARANCE_M = 0.018
mesh = shirt.data
normals = [v.normal.copy() for v in mesh.vertices]      # READ ALL FIRST
for i, vert in enumerate(mesh.vertices):
    normal = normals[i]
    if normal.length_squared < 1e-12:
        continue                                        # degenerate normal = no outward direction
    vert.co = vert.co + normal.normalized() * OUTWARD_CLEARANCE_M
```

**Reading every normal before writing any `v.co` is not a style choice.** Writing a vertex position updates
the mesh's normals, so displacing in the same pass as reading makes each vertex move along an
already-perturbed normal and the surface drifts. Same class of bug as the connected-bone loop in §15.

**It is applied at EXPORT, not saved into `uma_work.blend`.** The script opens the blend read-only and never
saves, so the source mesh is untouched, the offset is one named constant, and re-exporting is reproducible.
Bake it into the blend only if the clearance should survive editing the shirt somewhere else.

Offset chosen as 18 mm against a measured worst deficit of **14.8 mm**, so it clears with margin. Measured
result — the same slices as the table above:

```
height   body max|y|   shirt max|y|   clearance        height   back clearance
1.10        0.1636        0.1715       +0.0080  ok      1.10      +0.0460  ok
1.20        0.1708        0.1812       +0.0105  ok      1.20      +0.0470  ok
1.30        0.1709        0.1816       +0.0107  ok      1.30      +0.0444  ok
1.40        0.1661        0.1775       +0.0114  ok      1.40      +0.0373  ok
1.50        0.1507        0.1612       +0.0105  ok      1.50      +0.0375  ok
1.60        0.1191        0.1411       +0.0220  ok      1.60      +0.0379  ok
1.70        0.0405        0.0771       +0.0365  ok      1.70      +0.0512  ok

worst clearance across all slices = +0.0080
slices still poking through = 0
```

Front and back are both checked. Displacing along normals pushes both ways, and a fix that only helped the
chest would not be a fix.

**Worth a future look, not a defect now:** the front sits at +8-11 mm while the back sits at +37-51 mm, so the
garment is roughly 13-19 mm further back than the body's centre. That is a small residual Y offset, not a
poke-through, and tightening it is a fit refinement rather than a correctness fix.

`hides` stays `(none)` throughout — with real clearance the body does not need hiding, which is exactly why
all 99 UMA shirts hide nothing.


## 18. Overlay textures: one per channel, and a real albedo can now be dropped in

### The bug this fixes

`UmaBuildOverlayStage` assigned ONE texture to every channel of the overlay:

```csharp
overlay.textureList = new Texture[channelCount];
for (var i = 0; i < channelCount; i++)
    overlay.textureList[i] = texture;      // the same image in the diffuse, normal AND metallic slots
```

For `UMA_Diffuse_Normal_Metallic` that put the albedo into the normal slot, so a flat brick red
`(190,60,50)` was being used as a normal map — where a flat normal is about `(128,128,255)`. Nothing threw,
so nothing said so: the garment rendered with blotchy, over-shiny shading and it read as "the placeholder
looks a bit rough" rather than as a defect. It would have survived a real albedo too, because the copy loop
did not care what the image was.

### Identifying a channel needs BOTH its type and its property name

Measured on this project's slot material — **do not match on `channelType` alone**:

```
[0] channelType=Texture    materialPropertyName='_BaseMap'           <- diffuse
[1] channelType=NormalMap  materialPropertyName='_BumpMap'           <- normal
[2] channelType=Texture    materialPropertyName='_MetallicGlossMap'  <- metallic/gloss
```

Slots **0 and 2 are both `ChannelType.Texture`**, so the type cannot separate the diffuse from the metallic;
matching on it alone would hand the metallic slot the albedo, which is the original bug one channel over.
Reading `.material` also forces `UMAMaterial.SetupSRP()`, which rewrites `_MainTex` to `_BaseMap` for SRP, so
the matcher accepts both naming families. `UmaOverlayTextures.KindOf` uses the type first (`NormalMap` /
`DetailNormalMap` are unambiguous) and the property name for the rest.

### Per-channel defaults

| channel | generated default | why |
|---|---|---|
| diffuse | `(190,60,50)` flat | unchanged placeholder; a real albedo replaces it |
| normal | **`(128,128,255)`** | a flat normal — the actual fix |
| metallic/gloss | `(0,0,0,128)` | R=0 is non-metallic, which is correct for cloth |
| anything unrecognised | `(255,255,255)` | neutral, rather than guessing |

An unrecognised channel gets neutral white rather than a guess. Feeding a channel we do not understand the
garment's albedo is exactly how the original bug produced confident nonsense.

**Import settings matter as much as the pixels.** A normal or metallic map carries DATA, not colour, so it
must not be sRGB-decoded, and a generated normal must be imported AS a normal map. Verified:

```
T-shirt_Albedo_Flat.png      4x4  type=Default    sRGB=True   mipmaps=False wrap=Clamp
T-shirt_Metallic_Flat.png    4x4  type=Default    sRGB=False  mipmaps=False wrap=Clamp
T-shirt_Normal_Flat.png      4x4  type=NormalMap  sRGB=False  mipmaps=False wrap=Clamp
```

### Supplying a real albedo

Drop a texture into `<item>/Material/` whose file name ends with one of these, case-insensitively:

| channel | accepted suffixes |
|---|---|
| diffuse | `_Albedo`, `_Diffuse`, `_BaseColor`, `_BaseMap`, `_MainTex` |
| normal | `_Normal`, `_NormalMap`, `_Bump`, `_BumpMap` |
| metallic | `_Metallic`, `_MetallicGloss`, `_MetallicSmoothness`, `_Gloss` |

So `Material/T-shirt_Albedo.png` is all it takes. Verified by writing exactly that file and re-resolving:

```
[0] _BaseMap (Texture)          <- authored 'T-shirt_Albedo'
[1] _BumpMap (NormalMap)        <- generated 'T-shirt_Normal_Flat'
[2] _MetallicGlossMap (Texture) <- generated 'T-shirt_Metallic_Flat'
```

The authored texture went to the diffuse channel **only**; the other two kept their flat defaults. The mesh
already carries a `UVMap` from the re-unwrap in §12, so it is ready for one.

### Generated textures now live in `Material/Generated/`

They used to be written straight into `Material/`, and the authored search — `AssetDatabase.FindAssets`, which
**recurses into subfolders** — found the previous run's placeholder on the next run and logged
`using authored texture ..._Placeholder.png`. An untextured garment then looked textured, and the warning that
would have said otherwise never appeared again.

`FindAuthored` therefore compares the asset's own directory against `Material/` and skips anything deeper, so
a generated file can never be mistaken for an authored one. The two stale `*_Placeholder.png` files were
deleted.

### Result

`hides=(none)`, `items=2 ok=2 failed=0`, and each overlay now references **three distinct guids** where it
previously had one repeated three times. The shirt renders as smooth matte cloth.


## 19. Colour variants: where the cost actually is, and the icon path that blocked them

Goal: many colours of one garment, cheaply. Three choices were made up front - **pure colour tints** of one
fabric, **separate inventory items** per colour, and **shrunk icons** - and measuring changed two of the
answers.

### Measured: the icon dominates, not the mesh

One garment as the pipeline produced it (T-shirt, 2753 verts):

| | on disk | share |
|---|---|---|
| `Icons/*.png` (1024x1024) | 996 KB | **55%** |
| `Model/*.fbx` | 508 KB | 28% |
| `*_slot.asset` (the mesh UMA uses) | 287 KB | 16% |
| overlay + recipe + item + textures | ~5 KB | 0.3% |

In RUNTIME terms it is starker: the icon is 1.00 MB of VRAM (DXT5 at 1024x1024) against ~0.15 MB for the
mesh, so **the icon is ~87% of a variant**. Twenty shirt colours would be 20 MB of icons and 3 MB of shirts.

The pipeline also already duplicated meshes: `T-shirt_slot.asset` (287,356 B) and `TestShirt_slot.asset`
(287,368 B) are the same 2753-vertex mesh stored twice.

### Icons: 512, and the number is DERIVED

`InventoryIconRenderPipelineTool.RenderResolution` went 1024 -> **512** (256 KB, a 4x VRAM cut, applied to
every item in the game because the constant is shared with the clothing and weapon batch tools).

512 rather than 256 because of how icons are DRAWN. The largest use is the inventory grid cell,
`InventoryTabController.grid.cellSize = (100, 100)`, with 78x78 in `InventoryPanelVisualFactory`, 72x72 for
the squad drag ghost and 40x40 for jobs. Those are REFERENCE pixels on canvases using
`ScaleWithScreenSize` at 1920x1080, and the accessibility text-size setting
(`GameSettings.ApplyTextScale`, 0.85 to 1.4) LOWERS the reference resolution, which raises the factor.
Worst case, 4K with the largest text: `3840 / (1920 / 1.4) = 2.80x`, so a 100 px cell draws at **280 real
pixels**. **256 would have been upscaled; 512 has 1.8x headroom.**

Changing the constant only affects NEW captures - existing icons keep their size until re-captured.

### The blocker: a garment icon cannot come from the model

`UmaIconCaptureStage` rendered the item's imported prefab, `Model/*.fbx`. That model carries the **FBX's own
material**; a garment's real appearance lives in its UMA slot and overlay, which exist only once an avatar
has been dressed and generated. Measured: the icon was a **WHITE** shirt while the worn garment is red.

That is fatal for colour variants specifically - every variant would have produced an identical white icon,
so the colour would be invisible in the inventory. It is also why the overlay textures wired in §18 never
showed up in an icon.

**The fix, and it reuses the tooling built for §15-§17:**

- `UmaDressedAvatar.Build(...)` - extracted so the worn-preview job and the icon stage dress an avatar the
  same way through one implementation.
- `InventoryIconRenderPipelineTool.CaptureLiveObjectIconToPath(instance, path, framingBounds?, zoom, ...)` -
  renders an already-built GameObject, sharing the framing and render body with the prefab path. It does NOT
  destroy what it is handed; the caller owns it.
- The stage degrades rather than fails: a weapon has no recipe and no slot, and a scene with no
  `UMAGeneratorBuiltin` cannot build an avatar, so both fall back to the old prefab path and SAY SO in the
  report via `source=`.

Two framing facts had to be measured, and the first attempt at each was wrong:

- **Frame the garment, not the body.** A dressed avatar renders as ONE merged mesh, so there is no renderer
  that is "the garment". Framing on the avatar's bounds produced a full-body photograph with the shirt small
  in the middle. `UmaDressedAvatar.TryGetSlotBounds` instead takes the world positions of the bones the
  slot is weighted to - a slot lists exactly the bones its vertices use - and pads the box, since bones are
  points and cloth has thickness.
- **UMA avatars face +Z and the icon camera looks from -Z.** `FrameCameraToBounds` places the camera at
  `target - viewDirection * distance`, so every garment icon came back as the character's BACK. The subject
  is now rotated 180 degrees inside a WRAPPER object, because the capture resets the rotation of whatever it
  is handed - rotating the avatar directly would have been undone.

### Authored textures: the project's own naming was not being matched

`Clothing/Chest/T-Shirt1/Material/` already holds a real texture set - `Base_Map.png` (1.8 MB),
`Normal.png` (3.9 MB) and `Emission_Map.png`. **`Base_Map` does not end with `_BaseMap`**, so §18's matcher -
which only knew the shader-property spelling - would have silently ignored the one genuine texture set in the
project. Both families are now listed, and that is the concrete answer to "let the pipeline pick up a real
albedo": there is one, and it was one suffix away.

### Still to do

- **One slot per SHAPE.** Variants should be overlays + recipes sharing a mesh, not new slots. This is the
  remaining structural change and it needs the variant concept in the preset/window.
- **Colour as a tint.** UMA supports it - `ChannelType.TintedTexture`, `OverlayColorData`,
  `DynamicCharacterAvatar.SetColor(name, colour)`, with `TextureProcessPro` baking the tint at generation
  time and shared colours referenced BY NAME so one `SetColor` recolours everything using that name. But a
  tint only renders on a channel whose `UMAMaterial` ChannelType is `TintedTexture`, and the project's slots
  use UMA's stock `UMA_Diffuse_Normal_Metallic` (diffuse = plain `Texture`). It needs our own UMAMaterial
  outside `Assets/UMA/`. Setting a colour before that exists is silently ignored - which is why
  `UmaDressedAvatar.Build` currently takes a tint it is never given.


## 20. Tinting, part 1: the material is right, and the colour binds somewhere unexpected

### What is in place

The project now has its OWN `UMAMaterial`, so the pipeline still never writes into `Assets/UMA/`:

```
Assets/02_Shared/ScriptableObjects/UmaContentMaterials/UMA_Tinted_Diffuse_Normal_Metallic.asset
  [0] TintedTexture  '_BaseMap'            <- the one field that differs from UMA's stock material
  [1] NormalMap      '_BumpMap'
  [2] Texture        '_MetallicGlossMap'
```

`UmaBuildSlotStage.DefaultMaterialPath` points at it. Changing the diffuse channel's `channelType` from
`Texture` to `TintedTexture` is the whole difference, and it is NOT cosmetic: **setting a colour on a plain
`Texture` channel is accepted and then silently ignored**, so the channel type has to be right when the slot
is BUILT, not applied afterwards.

The tint path was measured rather than assumed. The shader is `UMA/Diffuse_Normal_Metallic`, which has
`_Color` but **no** `_OverlayCount`, so `TextureProcessPro` takes the SIMPLE branch:

```csharp
else if (textureChannelNumber == 0) generatedMaterial.material.color = fragment.baseColor;
```

A compositor shader would instead get per-overlay `ColorTints` via `SetCompositingProperties`.

**The albedo default became a MASK.** A tinted channel multiplies its texture by the colour, so generating
the usual brick-red placeholder there would compute `red x colour` and no colour could ever come out right -
including white, the one that should look untouched. A tinted diffuse channel therefore generates
`<Item>_Albedo_Mask.png` (white) instead of `<Item>_Albedo_Flat.png` (brick red), and the overlay report now
says `(TintedTexture, tinted)` so the two cases are distinguishable in the log.

### Measured: the tint does NOT bind yet

Built a dressed avatar with a deliberately saturated blue (`0.15, 0.35, 0.95`) on shared colour `"Cloth"`
and rendered it: **the shirt came out WHITE.** The channel type and the mask are correct, so the colour is
being lost between the avatar and the shader.

`UMAGeneratorPro` says where `baseColor` comes from:

```csharp
tempMaterialDefinition.baseColor = overlay0.colorData.color;
```

**`OverlayDataAsset` has no colour field at all** - its fields are `overlayName`, `rect`, `alphaMask`,
`textureList`, `overlayBlend`, `tags`, `material`, `materialName` and the LOD/occlusion flags. So the colour
cannot live on the overlay, and `UMAData`'s merge can only bind one that already has a name:

```csharp
if (mergedSharedColors.TryGetValue(overlay.colorData.name, out sharedIndex))
    originalOverlay.colorData = sharedColors[sharedIndex];
```

With no name on the overlay's colour data, nothing matches and the colour stays at its default. The colour
lives in the recipe's **packed** payload - `UMAPackRecipe.sharedColors` plus a per-overlay `colorIdx` that
`UMAPackedRecipeBase` unpacks as `overlayData.colorData = umaRecipe.sharedColors[packedOverlay.colorIdx]`.

**So the remaining work is in `UmaBuildRecipeStage`, not in the material or the overlay:** the recipe must
carry a NAMED shared colour and point its overlay at it. That is the next step, and it is what makes a
variant cost zero texture bytes.

### Current appearance, stated plainly

The garment now renders **white** where it previously rendered brick red. That is not a defect and not a
finished state - it is a white mask with no tint bound to it. Both are placeholders; white is the honest one
for a tinted channel because it shows shading without asserting a colour. Colours arrive with the recipe work
above.


## 21. Tinting, part 2: colour now binds, and costs nothing per variant

### The missing link

§20 ended with a white shirt where blue was asked for. The colour was being lost between the avatar and the
shader, and the cause was that `UMAPackedRecipeBase` only records a colour for an overlay whose `colorData`
matches an entry of `recipe.sharedColors` **by name AND by equality**:

```csharp
if (cData.name != null && cData.name.Equals(colorData.name) && cData.Equals(colorData)) { colorIndex = cIndex; break; }
```

`UMAEditorUtilities.CreateRecipe` builds its overlay with **no colour at all**, so nothing matched, `colorIdx`
came out `-1`, and on load `overlayData.colorData` stayed at its default. `OverlayDataAsset` cannot carry the
colour either - it has no colour field - so it has to be written into the recipe's packed payload.

`UmaBuildRecipeStage` now calls `BakeTint`, which rebuilds that payload with a named shared colour:

```csharp
var colourData = new OverlayColorData(3);
colourData.name = UmaContentPipelineRegistry.TintColourName;   // "Cloth"
colourData.color = context.TintColour;

var overlayData = new OverlayData(overlay);
overlayData.colorData = colourData;          // the SAME instance the recipe shares
...
umaRecipe.sharedColors = new[] { colourData };
recipe.Save(umaRecipe, UMAContextBase.Instance);
```

Using ONE instance for both the overlay and `sharedColors` is deliberate: the packer's match is an equality
test, and one instance cannot fail to equal itself.

Verified in the written asset:

```json
"overlays":[{"id":"T-shirt","colorIdx":0, ...}]
"fColors":[{"name":"Cloth","colors":[255,255,255,255, ...]}]
"sharedColorCount":1
```

### The full chain, now measured end to end

```
context.TintColour  ->  recipe fColors["Cloth"]  ->  overlay colorIdx 0
                    ->  UMAGeneratorPro: baseColor = overlay0.colorData.color
                    ->  TextureProcessPro (TintedTexture + no _OverlayCount):
                            material.color = fragment.baseColor
                    ->  the white mask is multiplied by the colour
```

Verified by building a dressed avatar with `SetColor("Cloth", (0.15, 0.35, 0.95))` and rendering it: **the
shirt came out blue.** Nothing else changed - same mesh, same slot, same overlay, same single texture.

**This is what makes a colour variant cost nothing.** The per-variant assets are a recipe and an item; the
texture bytes, the mesh and the overlay are shared. Twenty colours is one 4x4 mask, not twenty textures.

### Bonus: player dyeing is now a call, not a re-export

Because the colour is referenced BY NAME and UMA merges shared colours by that name, a runtime
`DynamicCharacterAvatar.SetColor("Cloth", c)` recolours every garment using `"Cloth"` at once. The recipe
carries the default; the avatar overrides it.

### State

`items=2 ok=2 failed=0`. The default tint is WHITE, which is the identity for the multiply, so the shipped
garment renders as its albedo until a variant sets a colour. `UmaContentContext.TintColour` is the single
input a variant will drive.


## 22. Colour variants, working: one slot, N items, zero new art

`UmaVariantFactory.Create(itemFolder, itemName, variantName, colour, sourceRace, category, slot)` turns an
existing garment into a colour variant. Verified end to end on the T-shirt - **three inventory items, one
slot**:

```
T-shirt        id=clothes_chest_t_shirt        slot=38706197  icon=512px
T-shirt_Blue   id=clothes_chest_t_shirt_blue   slot=38706197  icon=512px
T-shirt_Red    id=clothes_chest_t_shirt_red    slot=38706197  icon=512px

distinct slots used by all variants: 1
   slot 3870619713db9e347bfb40f2d9a058fa  used by 3 item(s)
slot assets physically present: UMA_T-shirt\T-shirt_slot.asset   287,356 B
```

The slot GUIDs are compared rather than paths, because the real folder is `T-Shirt` with a capital S and a
path comparison reports a false mismatch on casing alone - which it did, first time.

### What a variant costs, and what it does not

A variant is a recipe, an `ItemDefinition`, an `ArmorData` and a 512px icon. It adds **no mesh** (the recipe
references the shape's existing `SlotDataAsset`), **no overlay** and **no texture** - the colour is a shared
tint on the shape's existing white mask. Compare with the shape itself, which carries 287 KB of slot plus a
508 KB model.

### Two things that fail silently, both hit while building this

- **An unregistered recipe dresses nothing.** `SetSlot(slotName, recipeName)` resolves BY NAME through the
  indexer's `raceRecipes`, so the first variant icon came back as a **nude avatar** from a recipe that was
  otherwise correct and shared the right slot. Fixed with `EvilAddAsset(typeof(UMAWardrobeRecipe), recipe)`
  followed by `ForceSave()` - the latter only persists what the former added.
- **An unregistered item loads back NULL.** `ItemSaveRegistry` is what the save system resolves `itemId`
  through, and a missing entry does not error. Red was created before that call existed and was silently
  absent from the registry while Blue was present; re-running Red took the registry from 20 to 21 entries.
  Anything that creates an item must register it.

### Where the colour keeps coming from

The variant recipe is built exactly as §21 describes: one `OverlayColorData` named
`UmaContentPipelineRegistry.TintColourName`, used for BOTH the overlay and `umaRecipe.sharedColors`, with the
variant's colour. The packer's match is by name and equality, so one instance cannot fail to equal itself.

### Not done, and deliberately out of scope for the four items

There is no UI or inbox syntax yet for DECLARING a variant set - variants are created by calling the factory.
A preset- or folder-driven declaration ("these five colours") is a convenience layer on top of a mechanism
that now works; the pipeline window would be the natural home for it.


## 23. Colour variants are part of the pipeline now

§22 left `UmaVariantFactory` working but only callable by hand. It is now a first-class part of a run.

### Declaring a variant

Variants are authored in the Item Pipeline window, in a **Colour variants** section below the item list. Tick
exactly one item and it becomes the SHAPE; add rows of name + colour.

They live in their own section rather than as columns on the item rows deliberately. Those rows already
reserve 400 px for fixed columns and hand the item name whatever is left - putting variable-width controls
there is exactly how this window previously grew wider than itself and clipped every row against the edge.

Rows are validated as you type, in place, and say what is wrong on the ROW that caused it: an empty name, a
name with characters that cannot go in an asset name, or **white**, which is rejected because it is the
identity for the tint multiply and would produce an item indistinguishable from its own shape while still
costing a recipe, an item and an icon. `+ Add variant` seeds from a six-colour palette and never creates a
duplicate name.

Assignments are keyed by ITEM NAME and serialized, for the same reason presets are: a re-scan reorders and
rebuilds the candidate objects, and an index-keyed table would silently move one item's variants onto
another. `ApplyStoredVariants` re-attaches them after every scan, exactly as `ApplyStoredAssignments` does.

### Running

`ItemPipelineBatch` builds the variants immediately after an item's own run succeeds, because a variant
consumes what that run produced - the same `SlotDataAsset` and overlay, looked up from
`ItemRunResult.ItemFolder`. Verified through the batch, not just the factory:

```
items=2 ok=2 failed=0 refused=0 variants=1 variantFailures=0
variants: 1 declared, sharing .../UMA_T-shirt/T-shirt_slot.asset
  'Green' (Green 33853D) -> .../Data/T-shirt_Green.asset
```

**A failed variant does not fail its item.** The shape is still good and usable, so the run reports the
variant failure and carries on. The tally gained `variants=` and `variantFailures=`, which appear only when
variants were declared.

`ItemPipelineBatch.QueueCandidates` is now `public` as well as being the window's entry point, so a run with
per-item variants can be driven from the console/MCP rather than only by clicking.

### End state, all four colours off one shape

```
T-shirt        id=clothes_chest_t_shirt        slot=38706197  icon=512px
T-shirt_Blue   id=clothes_chest_t_shirt_blue   slot=38706197  icon=512px
T-shirt_Green  id=clothes_chest_t_shirt_green  slot=38706197  icon=512px
T-shirt_Red    id=clothes_chest_t_shirt_red    slot=38706197  icon=512px

distinct slots: 1  =>  ONE MESH SERVES EVERY COLOUR
TOTAL slot bytes for all four items = 287,356
```

### Also removed

The `MessageType.Info` help box at the top of the window ("Drop exports into ... The preset supplies the
category, so the inbox is NOT filed by category.") is gone, along with `DrawHeader`. The Inbox root field,
the Rescan button and the per-item preset dropdown already say all of it, and the box occupied the top of the
window permanently to explain something read once.


## 24. Two bugs the variants exposed: a colour leak, and icons full of terrain

### The colour leak, and why one shared name was wrong

Every garment was rendering the same colour. The cause is that UMA merges shared colours **by name**, so the
single name `"Cloth"` I introduced in §21 was a namespace shared by everything - a Red T-shirt and a Blue
T-shirt both used it, and whichever was set last tinted both.

§21 called that a feature: "a runtime `SetColor("Cloth", c)` recolours everything using it". It is a feature
for one garment and a BUG for many, and the variants made that concrete rather than theoretical.

Two changes:

- **The name is now per item** - `UmaContentPipelineRegistry.TintColourNameFor(itemName)` returns
  `"Cloth_" + itemName`. Each item's colour is its own, and it is still nameable at runtime for a dye system.
- **`UmaDressedAvatar` no longer calls `SetColor` at all.** The recipe already carries its colour - that is
  the whole point of the tint work - so setting it on the avatar was redundant AND was the actual leak: UMA
  caches character colours past the avatar, so setting one while rendering an item's icon left the NEXT item
  tinted with it. An icon must show what the ITEM is, and the item's own recipe is the only authority.

Verified by sampling the chest of each icon rather than eyeballing it:

```
T-shirt          rgb(220,217,213)   #DCD9D5   (no tint)
T-shirt_Green    rgb( 51,114, 57)   #327239
T-shirt_Blue     rgb( 43, 77,175)   #2B4CAF
T-shirt_Red      rgb(171, 39, 37)   #AB2625
```

### Icons were photographs of whatever scene was open

The camera was ALREADY `CameraClearFlags.SolidColor` with a transparent background, and the terrain still
filled every icon. **A clear colour cannot remove geometry**, and the terrain is geometry sitting between the
camera and the subject - so the fix is not a background, it is isolation.

`InventoryIconRenderPipelineTool` now puts the subject on the **`CharacterPreview`** layer and points the
camera's `cullingMask` at only that layer, so the backdrop means something in any scene. If the layer is
missing from a project the tool says so once rather than silently rendering the scene behind every icon.

### Backdrops carry the category

`IconBackgroundFor(category)` maps a category NAME - which every caller already has, whether it is a UMA
wardrobe slot, a weapon category or a future inventory category - to a light, low-saturation backdrop.
Deliberately light: the item is the subject, and a saturated backdrop competes with it and tints its edges by
bounce.

```
Chest / Legs / Helmet / Hands / ...   #E5E2DD   warm off-white (clothing)
Rifle / Melee / Pistol / Shotgun      #DBDDE5   light steel
Food / Drink / Consumable             #D6E8D1   light green
Healing / Medical                     #D8EAE5   light teal
Building / Structure / Prop           #E3DED4   light sand
anything unrecognised                 #E0E0E0   neutral grey
```

An unrecognised category gets grey rather than a guess, so a new item type is visibly UNSTYLED instead of
silently borrowing the wrong colour. Adding a type is one case label, not a new asset.

Verified by sampling a corner of each rendered icon, where no geometry draws, and comparing against the map:
`backdrop=#E5E3DE  Chest maps to #E5E2DD  MATCHES`.


## 25. Re-running now overwrites, and icons can be regenerated on their own

### The pipeline only ever added

`UmaItemPrune.PruneItem` runs before an item's stages on every live run, so the declared inputs are
authoritative and the outputs are rebuilt from scratch. Before it existed, renaming a variant left the old
recipe, item, armour and icon behind, and dropping one left its `ItemDefinition` in the inventory and in the
save registry - where an orphaned entry resolves as NULL rather than erroring.

**What it deletes is the whole design, and it is deliberately small.** Four known places, all generated:

| | |
|---|---|
| `UMA_<Item>/` | slot, overlay, every recipe |
| `Data/` | ItemDefinition and ArmorData |
| `Icons/` | rendered icons |
| `Material/Generated/` | generated masks - and ONLY that subfolder |

**What it must never touch:**

- **`Material/*.png` directly.** That is where the artist puts authored textures (§18). An authored albedo,
  normal or emission map is unrecoverable if deleted, and nothing distinguishes it from a generated one
  except its folder - which is exactly why generated textures live in `Generated/`.
- **`Model/*.fbx`** - re-copied by Ingest anyway, but never pruned.
- **The inbox source**, and anything outside the item folder.

Ownership is decided by NAME: an asset belongs to an item if it is named exactly that, or the item plus an
underscore. That rule is narrow on purpose - `T-Shirt1` does NOT match `T-shirt`, so a neighbouring item
with a longer name can never be swallowed.

Items about to disappear are also **deregistered from `ItemSaveRegistry`**, because the whole failure mode
this class exists to prevent is an entry that resolves to null.

Measured on a re-run: `replaced 26 asset(s) from the previous run` for the T-shirt and `11` for the
TestShirt, leaving exactly 4 items, 4 armours, 4 icons, 3 generated masks, 1 model and 5 UMA assets.

### Icons can be re-rendered without rebuilding content

`UmaIconRegenerator.RegenerateAll(itemFolder)` re-renders the icons of the items already in a folder, and
menu item **Tools > Items > Inventory Icons > Regenerate UMA Clothing Icons** does it across the whole
clothing tree.

Icons are the one output that depends on something OUTSIDE the content: the render rig, the backdrop palette
and the dressing path. When those change, every recipe, slot and item is still perfectly good and the PNGs
are simply stale - so re-running the pipeline to fix a picture would rebuild meshes and re-align bindposes
for nothing.

It walks ITEMS rather than recipes on purpose: a colour lives in the recipe's shared colours, and only the
item knows which recipe is its own, so walking items is what makes each icon render its own colour.

Verified after a full regenerate:

```
T-shirt          chest=#FEEFC1  backdrop=#E5E3DE  backdrop ok
T-shirt_Blue     chest=#446EF1  backdrop=#E5E3DE  backdrop ok
T-shirt_Green    chest=#4D9F55  backdrop=#E5E3DE  backdrop ok
T-shirt_Red      chest=#E93E3C  backdrop=#E5E3DE  backdrop ok
```

The untinted shape reads as a warm cream rather than pure white because its white mask is lit by the rig's
warm key light - that is the light, not the albedo.


## 26. What broke, and the rule it produced

### The stale sweep must run AFTER the build

§25's prune ran BEFORE the stages and deleted everything so the run could rebuild from scratch. That changes
the GUID of every asset it deletes, and it broke the item itself: **measured**, `Data/T-shirt.asset` came back
with an empty `itemId`, a null `appearanceWardrobeRecipe` and default field values, so equipping silently did
nothing. Overwriting in place is correct; only assets the current inputs no longer want may be deleted, so the
sweep now runs after the build and keeps everything the run produced.

### NOT UMA'S WORKING FILES

Deleting those was not the end of it. `UMASlotProcessingUtil.CreateSlotData` builds
`<Item>_TempSkinned.prefab` inside the item's UMA folder and reads the slot's bones back out of it. It looks
exactly like an output - named after the item, in a folder the pipeline owns - but it is an INTERMEDIATE.

Measured: with it swept, the NEXT run's `BuildSlot` died with
`NullReferenceException at UMAMeshData.FindRoot` (UMAMeshData.cs:975, `while (rootBone.parent != null)`),
because the prefab UMA re-saved at that path came back with an all-null bone array. The model itself was
fine throughout - `ValidateRig` passed in the same run, 158 bones, 0 nulls, `rootBone=Uma_HumanMale` - which
is what made it confusing.

`IsUmaWorkingFile` now excludes anything ending `_TempSkinned`. **The general rule: before a sweep deletes
something in a folder a third-party tool also writes to, prove the tool does not need it between runs.**

### State after the fix

```
items=2 ok=2 failed=0 refused=0 variants=3 variantFailures=0

Data/T-shirt.asset:
  itemId: clothes_chest_t_shirt           enforceSpecificEquipSlot: 1
  appearanceWardrobeRecipe: <valid guid>  forcedEquipSlot: 3 (Chest)
  appearanceWardrobeRecipeName: T-shirt_Recipe
  appearanceWardrobeSlotOverride: Chest   stackable: 0, maxStack: 1
```

### OPEN: the icon still shows a body

`UmaDressedAvatar.Build` takes a `garmentOnly` slot and sets `isDisabled` on every other slot before
`GenerateSingleUMA`, so the merged mesh should contain the garment alone. **It does not work** - the icon
still renders the full avatar. The likely cause is that `DynamicCharacterAvatar.BuildCharacter()` rebuilds or
queues the recipe such that the flags do not survive to the generation step, but that is NOT confirmed.

Not attempted: filtering `umaData.umaRecipe.slotDataList` to the garment slot before generating, and
rendering the slot's mesh standalone. Both are the next things to try.


### RESOLVED: the icon shows the garment alone

§26 recorded this as open. The `isDisabled` approach could never have worked:
`DynamicCharacterAvatar.cs:5359` consults that flag while BUILDING the recipe, moving flagged slots into
`HiddenSlots` - and `BuildCharacter()` has already run by the time an icon wants to change its mind.

The fix is to replace what the GENERATOR reads. `UmaDressedAvatar.Build` now filters
`umaData.umaRecipe.slotDataList` down to the garment slot immediately before `GenerateSingleUMA`, so the
merged mesh contains the garment alone while the avatar's skeleton still exists to skin it against.

Verified by regenerating all four icons and looking at them: a red t-shirt and a white one, each floating on
the flat backdrop with no body.

### `MarkSceneDirty` throws in play mode

`EnsureRenderRigInActiveScene` called `EditorSceneManager.MarkSceneDirty` unconditionally, and in play mode
that throws `This cannot be used during play mode` - taking out the whole capture rather than just the dirty
flag. The flag only tells the editor the rig was added; it is not worth failing a render over, so it is now
skipped while playing. Icons can be regenerated during a play session, which is how this was verified.

Worth knowing generally: **while the editor is in play mode, any tool that touches scene dirtiness or the
scene hierarchy will throw.** Several unrelated NullReferenceExceptions in the log during this work were
play-mode noise from the UI, not pipeline faults.


## 27. Inventory tiles, item names, and a play-mode trap

### Tiles now fit the icon exactly

`EnsureSlotIcon` inset the icon by 3 px on every side, so a strip of the tile's own background showed around
every icon. Icons are rendered square at 512 and the tiles are square, so with the inset gone the sprite
covers the cell edge to edge.

### The item name is a LABEL, not baked into the PNG

Each tile now carries an `ItemName` label over the bottom third of the icon.

It is overlaid rather than placed beside the icon because the tile has to fit the icon exactly, so there is no
room to give it - and it is a UI label rather than text burned into the PNG because baked text is wrong the
moment an item is renamed, and the icon is drawn at other sizes too. A dark plate sits behind it, since the
text lands on artwork whose colour it cannot know: white text on a white shirt would vanish. **That plate was
built wrong and never drew - see §28.**

Variants are now named `"<Colour> <Shape>"` - `Blue T-shirt` - rather than just `Blue`, which does not say
what of. `UmaVariantFactory.ShapeDisplayName` reads the shape's own display name so the label follows it.

### OPEN: THE PIPELINE CANNOT RUN IN PLAY MODE

Measured twice: with the editor in play mode, `BuildSlot` dies with `CreateSlotData returned null`. The cause
is that UMA's slot builder saves a temporary skinned prefab via `PrefabUtility.SaveAsPrefabAsset`, and play
mode blocks that. UMA reports it as "CreateSlotData returned null", which names neither play mode nor the
asset operation and reads like a broken model.

`ItemPipelineBatch.RunBatch` now refuses up front with an explanation instead of failing inside UMA, and
writes that explanation to the run report. **Exit play mode to run the pipeline.**

Note this is the SECOND play-mode trap in this file: `EditorSceneManager.MarkSceneDirty` also throws there
(§26). Treat "the editor is playing" as a precondition to check before blaming the content.

### Also corrected

§26 credited the `_TempSkinned` exclusion with fixing the `FindRoot` NullReferenceException. That file does
not survive a run at all - UMA cleans it up itself - so the exclusion is defensive, and the real fix was the
ORDER change: sweeping stale output BEFORE the build deletes assets the build is about to recreate, which
changes their GUIDs and breaks every reference to them, including the item's own fields.

## 28. The white square, and a plate that ate its own label

Two independent bugs, both first seen as "the inventory is broken".

### An untinted icon is a WHITE garment on a LIGHT backdrop

Reported as *"it broke them all for now with just this white square"*. Nothing was broken: every PNG on disk
was a correct render, and the coloured variants were fine. The failing item was the **base `T-shirt`** - the
untinted shape - and an untinted shape is a **white mask tinted white**, i.e. a white garment.

The clothing backdrop was `#E5E2DD`, a near-white. White garment on near-white backdrop is a **~7% luminance
difference**, so at tile size the icon is a blank light square inside a dark tile frame. That is exactly what
was reported, and it is a contrast bug, not a render bug.

The lesson generalises past this palette: **an icon backdrop cannot be chosen against the average item, it has
to be chosen against the LIGHTEST item the category can produce.** Clothing's lightest is white, so clothing
needs a mid-tone. All six backdrops are now mid-tone and still type-tinted (clothing warm grey `0.62`, sage
for consumables, muted teal for medical, steel for weapons, sand for buildings, neutral grey otherwise). They
are darker than the "light tint" originally asked for - that is the cost of a white garment being legible, and
the values are one line each in `InventoryIconRenderPipelineTool`.

`IconBackgroundFor` is the single owner of those colours, and both the pipeline's icon stage and
`UmaIconRegenerator` reach it, so a palette change is applied by regenerating icons and rebuilding nothing:

```
UmaIconRegenerator.QueueAllClothingIcons()   // queued; 5 icons in ~9 s
```

Icons are the ONLY asset affected by a backdrop or rig change, which is why regenerating them is a separate
entry point from the pipeline (§25).

### Two `Graphic`s on one GameObject silently eat each other

§27 says "a dark plate sits behind it". It did not. `EnsureSlotName` created the `ItemName` label as a
`TextMeshProUGUI` and then called `AddComponent<Image>()` **on the same GameObject** for the plate.

A `Graphic` requires a `CanvasRenderer`, and both components resolve to the SAME one. Each writes the whole
mesh during its own rebuild, so the plate and the text overwrite one another and one of them never draws. The
label is the thing that disappears, which is the worst version of this bug: the feature looks unimplemented
rather than broken.

The plate is now its own GameObject (`ItemNamePlate`) and a **sibling** of `ItemName`. UGUI draws later
siblings on top, so the plate is created first and `EnsureSlotName` also asserts the order with
`SetSiblingIndex` in case one of the two already existed.

The general rule: **one `Graphic` per GameObject.** A background behind text is a sibling or a parent, never a
second component.

Because the plate is a sibling rather than part of the label, `SlotView` tracks it separately (`NamePlate`).
Clearing the label's text does not hide a sibling, so without that field every EMPTY slot kept a stray dark
stripe across its bottom third. `ApplyFilledSlot` enables the plate and `ApplyEmptySlot` disables it.

**Superseded the same day.** The plate was then removed outright along with the dark band, the name went to
black and the "E" became a top-right corner badge. The tile is now just the icon, its name and the badge - no
overlay. The two-`Graphic` trap above still stands as the reason a background behind text must be a sibling or
a parent and never a second component, but nothing in the tile uses it any more.

### The tile was never square, which is what put a green strip on equipped items

Worth recording because it looked like a styling bug and was a layout bug. `InventoryGridViewportFitter`
sized the grid cells as `cellWidth = usableWidth / columns` and `cellHeight = usableHeight / visibleRows` -
two INDEPENDENT numbers, so a cell was essentially never square. The icons are square (512x512) and the slot
icon has `preserveAspect = true`, so a square sprite in a non-square rect is letterboxed, and the gap shows
the SLOT'S OWN background - the `Image` on the slot object, which `ApplyFilledSlot` tints green when the item
is equipped. That was the "area that lights up green when equipped".

The fitter now derives ONE size for both axes. Sizing from the width keeps the columns filling the viewport
exactly, and `heightCap` stops a tile growing so tall that fewer than `visibleRows` rows fit; taller content
is what the ScrollRect is for.

### The files this touched

`InventoryPanelController.Rendering.cs` was 505 lines, over the 500-line cap in `AGENTS.md` §2, so the
slot-child construction moved to a new partial rather than growing it:

| File | Holds |
|---|---|
| `InventoryPanelController.SlotViews.cs` | what a slot **is** - icon, name, plate, initial, quantity |
| `InventoryPanelController.Rendering.cs` | what a slot **shows** - filled vs empty, colour, text |

Both are now well under the cap (313 and 250 lines).

## 29. The equipment screen, and three traps that cost a play session each

The world-HUD equipment panel is now two columns of icon slots either side of a LIVE full-body render of the
edited unit. Getting there produced three reusable lessons, and one of them was a long-standing bug that had
silently disabled the whole feature.

### `??=` CANNOT rescue a destroyed UnityEngine.Object - use `== null`

**This is the one worth remembering.** `ResolveEquipmentSlotViews` contained:

```csharp
_equipmentPanel ??= transform.Find("EquipmentPanel");
if (_equipmentPanel == null) return;
```

Null-coalescing assignment tests **real** null. A destroyed `UnityEngine.Object` is only null through Unity's
**overloaded `==`**. So once that field held a dead reference, `??=` could never replace it - and the very next
line, which DOES use Unity's operator, saw the dead reference and returned early **on every call, forever**.
`_equipmentSlotViews` stayed empty, so **no equipped item ever drew an icon in the equipment panel**. Not a
regression, and not specific to this screen: any `??=` / `??` / `?.` on a `UnityEngine.Object` field can fail
this way. Write `if (x == null) x = ...;` instead.

How it was found, because the symptom pointed nowhere near the cause:

| Probe | Result | Reading |
|---|---|---|
| reflect `_equipmentSlotViews` | `count=0` | the views were never built |
| invoke `ResolveEquipmentSlotViews` directly | no exception, `count` still 0 | it returns early, it does not fail |
| `GetComponentsInChildren<Button>(true)` by hand | 9 buttons, all parse | the resolution logic is fine |
| reflect `_equipmentPanel` | real-null `False`, **Unity-null `True`** | a dead reference, and `??=` cannot see it |
| `transform.Find("EquipmentPanel")` | found, 1 child | a live panel exists right now |

The tell is a field that passes one null check and fails the other. Print BOTH.

### A null-texture `RawImage` is a WHITE BLOCK, not nothing

`RawImage.mainTexture` falls back to `Texture2D.whiteTexture` when `texture` is null, so a RawImage with no
texture draws a solid white quad. This was "fixed" by setting `texture = null` and a comment claimed that made
it invisible - it does not. The display must be `enabled = false` in the artifact, with the runtime enabling it
only when it has a frame. The same is true of `Image` with a null sprite, which is why both the slot icons and
the preview ship disabled.

**Do not trust a structural check on a UI change.** The layout was verified by dumping exact anchors and sizes
out of the prefab and it read perfectly - and still shipped a white rectangle over the panel, because nothing
had *rendered* it. Anchors and sizes are necessary and not sufficient.

### The prefab was moved and two hardcoded paths were left behind

`WorldHUDCanvas.prefab` moved from `Assets/02_Shared/Prefabs/UI/HUD/` to
`Assets/02_Shared/Prefabs/Systems/UI/HUD/` on 2026-07-30 (git records it as a pure rename, zero content
change). **Git renames an asset but cannot rewrite a string literal.** Two tools hardcoded the old path and had
been failing ever since:

- `WorldHUDSetupTool.WorldHudCanvasPrefabPath` - so `Tools > World > Build World HUD` ALWAYS fell through to the
  legacy code builder, and the maintained prefab was never instantiated.
- `WorldHUDSetupTool.PrefabFactionsPatch` - so `Patch World HUD Factions` always failed.

There is now ONE owner for that path (`public const WorldHudCanvasPrefabPath`), referenced by the patch tools
and the audit tool. Note the sequencing trap: fixing the path while the prefab was still stale would have made
`Build World HUD` instantiate an OUT-OF-DATE HUD, so the prefab was brought up to date first.

### Panels are structure, runtime creation is for counts

`WorldHUDController` used to BUILD the Formations/Jobs/Factions panels at runtime via `EnsurePanelShell` - a
byte-for-byte duplicate of the editor's `PrefabFactionsPatch.EnsurePanelShell`. It was replaced with
`RequirePanel` / `RequireTabContentHost`, which RESOLVE and log an error when missing.

The reason is not tidiness. A HUD that repairs itself **can never report its own rot**: the prefab sat stale for
weeks precisely because the runtime healed the gap. The line to draw is:

- runtime creation is right when the **COUNT** is data-driven (N squad members, N inventory slots)
- it is wrong when the **STRUCTURE** is fixed (which panels exist, what a tile looks like)

See `AGENTS.md` section 3, "Hidden Runtime Wiring".

## 30. The equipment panel: a render target must match the rect it is drawn into

Reported as "the player image seems too narrow / squished". It was, and by a measurable factor rather than a
matter of taste. Measured live at the 1920x1080 reference resolution, canvas scale factor 1.0:

| | before | after |
|---|---|---|
| `EquipmentLayoutArea` | 714.6 x 852.0 | unchanged |
| `PreviewDisplay` rect | 343.0 x 724.2 (**aspect 0.474**) | 443.05 x 724.20 (**0.6118**) |
| preview `RenderTexture` | 512 x 512 (**aspect 1.0**) | **443 x 724** |

A square texture drawn into a 0.474-aspect rect is stretched to **2.1x its correct height**, so the character
read as thin and elongated. Two things were needed and only one of them is obvious:

- **Widen the band** (0.26..0.74 -> 0.19..0.81) by narrowing the slot cards 150 -> 132 and pushing the columns
  to 0.10/0.90. The card width costs nothing visually: the icon sprite is square and `preserveAspect`
  letterboxes it, so a 116-tall card caps the icon at 108 px either way and the removed 18 px was pure
  horizontal margin.
- **Derive the render target FROM the display rect** rather than fixing it. Widening alone would have left the
  distortion in place at a slightly larger size.

`InventoryPanelController.EnsurePreviewTexture` now reads the display's rect and takes its shape from it, with
`previewTextureSize` reinterpreted as the LONGEST edge (1024, not a 512 square). Nothing else had to change,
because `PortraitStudioManager.RenderTo` already assigns `targetTexture` before framing and
`CharacterCreatorCameraHelper.ResolveCameraAspect` already prefers `targetTexture` over `camera.aspect` - the
two halves were simply never given the same shape.

**A prefab's STORED value beats a changed code default.** `previewTextureSize` was serialized as 512 when it
meant "square", so raising the default to 1024 in code changed nothing about the artifact. The patch tool writes
the field through `SerializedObject` for that reason. This is the same class of trap as the moved-prefab path
in section 29: a code change that never reaches the thing the game actually loads.

## 31. A child with no references is not a child with no consumers

`WorldHUDSetupTool.PrefabEquipmentPatch` deleted `ItemHint` from every equipment card as "dead furniture",
because a grep under `Assets/01_Game` found no field pointing at it. The grep was right and the conclusion was
wrong: `InventoryPanelController.BuildEquipmentSlotView` binds it by NAME -

```csharp
var hintTransform = button.transform.Find("ItemHint");
```

- and a `transform.Find` string never shows up in a reference grep. Deleting it left nine identical dark
rectangles with nothing to say which slot was which, which is exactly how the loss was eventually noticed.

The `ItemHint` field is old; its job is new. It is now authored as the empty-slot placeholder - centred,
`fontSize` 15, drawn from the slot's own GameObject name (`LeftHand` -> `LEFT HAND`, so there is no second list
to keep in step) - and it is the RUNTIME that hides it once there is an icon to draw:

- empty slot -> the slot's name
- equipped with an icon -> hidden, because the cards are deliberately icon-only when filled
- equipped with no icon -> the item's name, which beats a blank card

Two smaller rules fall out of the same work:

- **`Enum.GetName` cannot label an enum that has aliases.** `EquipmentSlot` declares canonical silhouette names
  over legacy values (`LeftHand = PrimaryWeapon`, `Chest = Body`, `Belt = Utility`), and `Enum.GetName` answers
  with the FIRST declared name for a value - so slot 0 prints "PrimaryWeapon" and slot 4 "Utility". Hence the
  explicit switch in `ResolveSlotDisplayName`.
- **The authored string wins, the enum is the net.** `DefaultHint` takes the prefab's own text when it is
  non-blank and falls back to `ResolveSlotDisplayName` only when it is empty, so the placeholder can be reworded
  in the prefab without a code change and still cannot end up blank.
