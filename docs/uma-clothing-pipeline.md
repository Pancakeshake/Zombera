# UMA Base Body → Blender → Clothing

How to get the game's UMA bodies into Blender so garments can be modelled against them, and how
to bring a garment back as an equippable UMA item.

Verified end-to-end on 2026-10-02 for both playable races: the exported FBX imports into Blender
5.1 as **one armature and one fully-weighted skinned mesh**.

## 1. The races

The game spawns the **standard-poly** pair, not the HighPoly variants — `CharacterAppearanceProfile`
defaults to `HumanFemale`, `CharacterCreatorProfileSyncHelper` offers exactly `HumanFemale` /
`HumanMale`, and `SpawnAppearanceStylingService` randomises NPCs with `HumanMale`. Author garments
against these or they will not fit the bodies actually in the world.

| Race name | RaceData asset |
|---|---|
| `HumanMale` | `Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset` |
| `HumanFemale` | `Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset` |

## 2. Regenerating the export

The bodies are generated, not stored — UMA merges slots and applies DNA at build time, so the mesh
only exists once an avatar has been built. `UmaRaceBodyExporter` builds a throwaway avatar per race
at **neutral DNA (0.5) with no wardrobe** and exports it.

```
Unity menu:  Tools ▸ UMA ▸ Export Base Body (male + female) to FBX
```

Writes to `artifacts/uma-export/` (outside `Assets/`, so Unity never imports it and no multi-MB FBX
lands in version control). The job is synchronous and takes ~3 s for both races. Read
`artifacts/jobs/last-job.txt` and `artifacts/uma-export/report.txt` for the outcome.

## 3. What you get

| File | What it is |
|---|---|
| `HumanMale.fbx`, `HumanFemale.fbx` | Skinned body: mesh + UMA skeleton + weights + bindposes |
| `<race>_atlas_N.png` | The generated body atlas. UMA builds this in memory, so it is saved here or lost |
| `report.txt` | Per-race vertex/bone/weight counts — check this first if something looks wrong |

Roughly 5.7k verts, 11k tris and a 158-bone skeleton per body.

## 4. Blender

Import the FBX. You should see **one armature** and one `UMARenderer` mesh bound to it.

- **Fit the garment to the body you imported.** UMA applies DNA to the body *and* the garment
  through the same skeleton, so a garment fitted to the neutral body deforms with it.
- **Skin to the imported UMA bones. Never invent a rig.** Garments bind to UMA's bone names; a
  Blender-generated armature produces a slot that will not follow the character.
- Transfer weights from the body (`Weight Transfer`, or copy the body and shrinkwrap) rather than
  auto-weighting from scratch — auto-weights do not know UMA's `*Adjust` bones.
- The body carries **UVSet0** (base) and, on male, **UVSet1**. Check which set your garment should
  use before texturing.

Export the garment FBX from Blender. **The static-prop settings in
`docs/shop-glass-kit-uv-matching.md` §5 are for meshes, not armatures** — `bake_space_transform`
bakes the axis conversion into the vertices, which desynchronises them from the skeleton's bind.
For a skinned garment use these, which are **validated end to end** (see §7):

```python
bpy.ops.export_scene.fbx(
    filepath=path,
    use_selection=True,
    object_types={"MESH", "ARMATURE"},
    apply_unit_scale=True,
    apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=False,   # <- the one that matters for skinned meshes
    add_leaf_bones=False,
)
```

Import the result into Unity with **`animationType = Generic`, never Humanoid**. Humanoid import
builds an Avatar and remaps the skeleton; UMA resolves a slot's bones by name, so a remapped bone
silently yields a slot that will not deform.

## 5. Returning the garment to Unity

UMA clothing is not a normal skinned-mesh import. Three assets make it equippable:

1. **`SlotDataAsset`** — the mesh + weights. Create it with `UMA ▸ Slot Builder`
   (`UmaSlotBuilderWindow`) from the imported garment, picking the `UMAMaterial` and the UMA
   `rootBone`. Programmatic equivalent: `UMASlotProcessingUtil.CreateSlotData(SlotBuilderParameters)`.
2. **`OverlayDataAsset`** — the texture, plus which `UMAMaterial` channels it occupies. UMA packs
   overlays into an atlas at runtime, so an overlay that ignores the material's channel rules will
   not appear.
3. **`WardrobeRecipe`** — ties slot + overlay together and makes it equippable.

Gameplay already consumes recipes: `EquipmentSystem` maps equipment slots to UMA wardrobe slots
(`EquipmentSlot.Head → "Helmet"`, `.Chest → "Chest"`, …) in `EquipmentSystem.AppearanceUma.cs`, so
a recipe placed in the right wardrobe slot becomes equippable with no code change.

## 6. Three traps that cost real time

**UMA frees the mesh it generates, and that silently empties the export.** `DynamicCharacterAvatar
.markNotReadable` defaults to `true`, and `UMADefaultMeshCombiner` calls
`sharedMesh.UploadMeshData(markNotReadable)`, which discards the CPU-side copy. Every vertex and
weight read afterwards throws. The exporter sets `markNotReadable = false` before building. Nothing
in UMA reports this — you just get an empty or geometry-less FBX.

**A generated avatar is POSED away from its bind, and exporting it as-is writes a broken rig.**
This is the one that produced a spiked head and a collapsed arm, and it is invisible to counting.
UMA applies DNA by *rotating bones*, so the skeleton does not sit in its bind pose while the mesh
keeps its T-pose bindposes. Measured on the generated male body:

```
bindpose-vs-current: mismatched=111/167  worstDelta=2.8129  worstBone='LeftGluteus'
```

Unity renders that correctly, but an FBX carrying "skeleton as currently posed" **plus** "mesh with
T-pose bindposes" is self-inconsistent: Blender adopts the incoming pose as the REST pose, the
stored bindposes then describe a different configuration, and the mesh imports distorted.
`UmaRaceBodyExporter.ResetSkeletonToBindPose` restores the bind pose and recomputes every bindpose,
taking that to `mismatched=2/167 worstDelta=0.0498`. It is also the right reference for authoring —
a garment wants the canonical T-pose body.

**Do not use `UMA ▸ Export OBJ` for this.** `UMAObjExporter` calls `BakeMesh` and writes a *static*
mesh: no armature, no bone weights, no bindposes, and only the first renderer. A garment fitted to
that cannot be skinned to UMA's rig, which is the entire point. It is a dead end for clothing.

**And a fourth, fixed here:** a raw FBX export of a UMA body arrives in Blender as **three
armatures** (`LowerBack`, `LeftUpLeg`, `RightUpLeg`) with three armature modifiers, because
`SkinnedMeshRenderer.bones` holds only the *deforming* bones — the non-deforming spine above them
(`Root`, `Global`, `Hips`) is absent, so Unity's FBX Exporter promotes each orphan to a root.
`EnsureSingleSkeletonRoot` appends those missing ancestors (appends, never inserts —
`BoneWeight.boneIndexN` indexes into `bones`, so inserting would corrupt every weight). A/B in
Blender: the three-armature version rendered as shredded, stretched triangles.

## 7. Verifying an export

Counting bones and weighted vertices is **not** sufficient — the broken rig above passed both. Render
it. `artifacts/uma-export/import_and_render.py` (driven by `_target.txt`) imports a candidate FBX
into the **running** Blender over the BlenderMCP socket, reports armature/bone/weight counts, renders
a Workbench image, and removes only what it added; `verify_via_mcp.py` does the same without
rendering. Neither saves, so both are safe against an unsaved scene.

```powershell
powershell -File scripts\BlenderMcp.ps1 -CodeFile artifacts\uma-export\render_view.py
```

Expect, in the render: an undistorted figure. Expect, in the console: `armature_count : 1`, a single
`('ARMATURE', 'Armature')` modifier, and `weighted` equal to the vertex count. And expect the
export's own report to print `bindpose-vs-current: mismatched=0` (a couple of sub-0.05 stragglers on
face-adjust bones are harmless).

On the Unity side, `UmaGarmentImportProbe.ImportAndProbe(path)` imports a garment FBX with
`animationType = Generic` and reports whether its rig is usable. A garment that round-tripped
correctly reports `requiredBones present=12/12` and `usable=True`.

`scripts/BlenderMcp.ps1` talks to the addon directly (`localhost:9876`, raw JSON, one object per
request). Blender must be open **with a GUI** — the addon refuses to serve under
`blender --background`.

## 8. The validated round trip

A torso shell cut from the male body by bone weight (torso bones only, so the cut is independent of
axis convention and every vertex keeps the body's exact weights), solidified and exported from
Blender, imported into Unity:

```
verts=933 polys=1548 subMeshes=1 bones=158 bindposes=158 weighted=933 readable=True
bounds(centre=(0.000, -1.269, 135.976) size=(46.618, 39.718, 71.382))
requiredBones present=12/12 missing=0
usable=True
```

Z≈136 cm and a 46×39×71 cm footprint is a torso at the right place on a ~2 m body — so the garment
returns aligned and correctly scaled, with the full 158-bone UMA skeleton and no dropped weights.
