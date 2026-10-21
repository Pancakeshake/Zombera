# UMA shirt shell export — `Shirt_Shell` → body-ready garment

**Status: working end to end** (verified 2026-10-18). Source: `Master_with_UMA.blend`. Result:
**4,794 verts / 9,600 tris, 158-bone rig, 4,794/4,794 weighted, new `UVMap`, 0.66 MB FBX**, and a
garment that re-imports onto the body at an **identical median 18.3 mm** stand-off.

This is the runbook for lifting a garment out of the master `.blend` so it can be **placed directly
on a UMA body** with no alignment transform. Background on why UMA needs particular bone names and
mesh space lives in [`uma-garment-fitting.md`](uma-garment-fitting.md) and
[`uma-clothing-pipeline.md`](uma-clothing-pipeline.md) — this document is **the order and the traps**.

Related: the Unity-side importer contract is `Assets/Editor/UmaContent/Stages/UmaSharedStages.cs`
(`UmaValidateRigStage`).

---

## TL;DR

```powershell
# 1. look at what is in the master
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" --background `
    "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend" `
    --python AgentScripts\inspect_master_uma.py

# 2. export the shell as a body-ready garment (opens the master read-only, never saves it)
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" --background --factory-startup `
    --python scripts\blender\ExportShirtShellToBody.py -- `
    --blend "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend" `
    --mesh Shirt_Shell --outdir A:\Zombera\master-shirt-export --render

# 3. clean isolated proof renders + a UV-checker pass
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" --background --factory-startup `
    --python AgentScripts\render_export_worn.py -- `
    --blend "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend" `
    --fbx A:\Zombera\master-shirt-export\Shirt_Shell.fbx `
    --outdir A:\Zombera\master-shirt-export\worn
```

| Script | Role |
|---|---|
| `AgentScripts/inspect_master_uma.py` | Inventory collections / meshes / armatures. Read-only. |
| `AgentScripts/probe_master_shirt.py` | Deep probe of one mesh + its rig (weights, UVs, pose, wrappers). |
| `scripts/blender/ExportShirtShellToBody.py` | The export. The reusable piece. |
| `AgentScripts/render_export_worn.py` | Isolated worn renders + UV-checker pass. |

`--` separates Blender's own args from the script's; everything after it arrives via `sys.argv`.
**Blender is not on PATH** — use the full 5.1 path.

---

## The source asset

Measured in `Master_with_UMA.blend` (287.5 MB, 153 images / 151 packed):

| Item | Value |
|---|---|
| Object | `Shirt_Shell` |
| Collection | `Weighted_Optimised_Clothes` |
| Geometry | 4,794 verts / 4,800 polys / 9,600 tris |
| Material | `Shirt_White` |
| **UV layers** | **`[]` — none.** The only garment in the file without one. |
| Parent | armature object `Hips` (OBJECT parenting) |
| Modifier | `ARMATURE` → `Hips` |
| Armature | 153 bones, object scale **0.01**, loc `(-0.0161, -0.0539, 1.0197)`, rot euler `(0.00, -1.67, 1.57)` |
| Weights | **4,794/4,794**, `{1: 28, 2: 788, 3: 2502, 4: 1476}`, across 102 vertex groups |
| World bounds | x −0.333..0.301, y −0.233..0.146, **z 0.971..1.744** → 0.6346 × 0.3793 × 0.7729 m |
| Pose | REST bbox == POSED bbox — nothing posed, nothing to un-bake |

Sibling garments for reference: `Pants_Shell` (8,182 v, has UVs), `Camo_Hat_Retopo` (950 v),
`BackPack_Retopo` (766 v), `T-shirt` (15,717 v), `Boots` (3,463 v). Body: `UMA_Human_Male`,
3,328 verts, 0..1.991 m tall.

**The shell was already correctly fitted.** That single measurement decides the whole recipe — see
finding 3.

---

## The recipe, in order

`scripts/blender/ExportShirtShellToBody.py` runs these in this order. **The order is not cosmetic;
step 3 before step 4 is load-bearing.**

1. **Open the master read-only.** Never save it.
2. **Measure the fit** — nearest-body-vertex distance for every garment vertex, kept as a kd-tree
   query. This is the claim the export exists to support, recorded *before* anything changes.
3. **Bake the MESH world transform into its vertices** (`mesh.data.transform(matrix_world)`), while
   its parent chain is still intact. Object ends at identity.
4. **Bake the ARMATURE transform into its bone data** (`armature.data.transform(matrix_world)`),
   then set `matrix_world = Identity`. Bone world positions unchanged.
5. **Re-parent the mesh** to the armature with `matrix_parent_inverse = Identity`.
6. **Project a UV set** if and only if the mesh has none (`smart_project`, 2% island margin).
7. **Synthesise the UMA wrapper chain**, then reduce the scene to armature + mesh.
8. **Export** with `use_selection=True`, `axis_forward="-Z"`, `axis_up="Y"` — no rotation, no offset.
9. **Re-import cold** into an empty scene and assert eight things.
10. **Render** the export re-imported onto the master body, isolated, plus a UV-checker pass.

### The eight checks (all must pass)

| Check | Expected | Actual |
|---|---|---|
| `has_uv` | UV present | `UVMap` |
| `all_verts_weighted` | == vertex count | 4,794 / 4,794 |
| `wrapper_chain` | all 5 present | `Uma_HumanMale → Root → Global → Position → Hips` |
| `required_bones` | 12/12 | 12/12 |
| `armature_present` | yes | 158 bones |
| `size_preserved` | ≤ 5 mm drift | delta `0.0, 0.0, 0.0` |
| `max_four_influences` | ≤ 4 | 4 |
| `sits_on_body` | median ≤ 50 mm | **18.3 mm** |

---

## The findings that make this work

### 1. Bake the mesh BEFORE the armature — 100× explosion otherwise

**The mesh's world matrix is inherited from the armature.** Bake the armature to identity first and
the mesh's captured world matrix silently collapses to identity too, so the raw 0.01-scaled local
coordinates go straight out.

Measured on the first run — everything "succeeded" and the numbers told the story:

```
bounds after bake: [[-5.538, -31.7391, -25.39], [71.0886, 31.7297, 16.0706]]
source was        [[-0.3334, -0.2332, 0.9711], [0.3012, 0.1461, 1.744]]
fit AFTER (garment -> body surface): median 41.1666 m
world_size_m: [76.6266, 63.4688, 41.4606]   delta = [75.99, 63.09, 40.69]
```

A 0.63 m shirt exported as a 76.6 m one. Baking the mesh first, then the armature, gives
`worst drift 0.000000` and bounds identical to the source.

### 2. `verify_fbx` invalidates every object reference

The cold re-import does `bpy.ops.wm.read_homefile(use_empty=True)`, which **frees the old data
blocks**. Reading `len(mesh_obj.data.vertices)` afterwards raises
`ReferenceError: StructRNA of type Object has been removed` — and because it happened while building
the check dict, the report JSON was never written and the run's evidence was lost. Capture plain
ints (`vertex_count = len(mesh_obj.data.vertices)`) before verifying, and write the report in a
`finally:` block.

### 3. Do NOT reuse the `ExportShirtToInbox.py` rotation or offset

That script applies a **180° rotation about Z** and a **`0.0000, 0.0305, 0.0000` m translation**.
Both were measured corrections for a *different* reference body in `uma_work.blend`, where the body
sat **31 mm forward** of UMA's own race body in depth, so a garment fitted to it landed 31 mm behind
the race torso — chest inside the body, back poking out.

In the master, `Shirt_Shell` and `UMA_Human_Male` **share the same armature and world matrix and are
already correct**: the shell sits a median 18.3 mm off the body surface, 6.5 mm at p05, 44.8 mm at
worst. Applying those corrections here would take a correct shell and push it off the body.

> **Rule:** a correction is a property of the *reference body*, not of the garment. Re-measure the
> fit in the file you are exporting from before reusing someone else's offset.

### 4. The 0.01 armature scale is what breaks mesh space

Blender exports a **skinned** mesh's vertices in **ARMATURE** space, then compensates on the mesh
node. At armature scale 0.01 that means vertices divided by 100 with ×100 hanging on the node. UMA
pairs mesh-local numbers with **race bindposes authored at unit scale, in metres** — 100× apart, the
garment smears.

Fix: bake the transform into the **bone data** and leave the object at identity, so armature space
becomes metres and the exporter stops compensating. Verified by asserting bone world positions do
not move: `worst bone world shift 0.000000 m`.

Use `armature.data.transform(matrix)` — **not** a loop assigning `edit_bone.head`. This rig has long
*connected* chains, and setting a connected child's head also moves its parent's tail, so a naive
loop scales every connected child twice. Measured: **0.350 m** drift on a toy rig, **1.047 m** on
this one. `Armature.transform()` respects the hierarchy and measures `0.000000`.

### 5. `Hips` is the armature OBJECT, not a bone — and UMA needs `Root`

Two separate lookups fail without this:

- `UmaValidateRigStage.RequiredBones[0]` is `"Hips"`.
- `UMAMeshData.FindRoot` walks up from `rootBone` then `RecursiveFindBone(top, RootBoneName)`, called
  from `CreateSlotData`. **With no bone named `Root` it returns null and the slot build throws.**

Blender turned both into non-bone nodes, so they are synthesised:

```
Uma_HumanMale → Root → Global → Position → Hips → { LeftUpLeg, LowerBack, RightUpLeg }
```

158 bones = 153 skeleton + 5 wrappers. Only the three existing roots are **reparented, never moved**.

### 6. Where the wrappers sit decides the rest space

`Global` is the bone whose rest space the slot's vertices are expressed in (every UMA base slot
reports `RootBoneName='Global'`). Place all five at the pelvis and `Global` sits ~1.02 m up, so the
garment declares its vertices in a space offset by the pelvis height. Measured consequence:
`UmaAlignBindPosesStage` logged `worstPositionDeltaBefore=1.046715 m` — the pelvis height to the
millimetre — and reconciling it applied a **non-uniform scale** (1.17× taller, 0.82× narrower) to the
garment while the body stayed 1:1.

So: **only `Hips` sits at the pelvis; the bones above it sit at the armature origin.**

### 7. The mesh had no UV layer at all

`uv_layers=[]` — the only garment in the file without one. `smart_project` on the **export copy**
only (the master is never saved). Result: `u 0.0082..0.9678`, `v 0.0082..0.9918`, **100% of loops
inside [0,1]**.

Numerics alone do not prove an unwrap is not folded or overlapping, so the render pass re-maps it
with a checker. A folded island is obvious under a checker and invisible in a UV-range statistic.

### 8. Two export flags that are not defaults

- **`use_armature_deform_only=False` must stay False.** On this rig `Hips` / `Spine` / `Spine1` /
  `Neck` / `Head` / `LeftArm` / `RightArm` are **non-deforming** — the `*Adjust` children carry the
  weights — and `RequiredBones` checks for exactly those names.
- **A hidden object cannot be selected.** `select_set()` fails *silently* on a hidden object, and
  `use_visible` skips it, so a filtered export yields a static mesh with no skin (1 Model,
  0 Deformers). Unhide (`hide_set(False)`, `hide_viewport=False`, `hide_select=False`) before
  selecting, or reduce the scene to exactly the armature + mesh and export unfiltered.

### 9. Why the render needs its own pass

The master holds a dozen garments and props. A plain scene render shows backpack straps, weapons and
a hat on top of the shirt, and it is **impossible to tell whether the shirt is on the body or merely
in front of it**. `render_export_worn.py` hides every mesh except the body and the import, so the fit
is the only thing in frame.

---

## Verification

The export is verified **three independent ways**, because each alone has a blind spot:

1. **Cold re-import** into an empty scene — bones, wrapper chain, required bones, weights, influences,
   UVs, world size delta. Catches structural loss.
2. **Fit measurement, before vs after** — nearest-body-vertex distance must be *unchanged*:
   `median 0.0183 / p05 0.0065 / p95 0.031 / max 0.0448` both times. Catches silent displacement
   that bounds alone cannot see (a 180° turn or a mirror preserves bounds — see finding 3).
3. **Visual** — the export re-imported onto the master body, isolated, plus a UV-checker pass.
   Catches inverted winding, which renders as a *missing front* rather than a reversed model.

> Bounds cannot catch a front-for-back rotation: a torso is roughly elliptical, so a garment turned
> front-for-back has near-identical extents and still "roughly covers" the torso.

### Final measurements

| Metric | Value |
|---|---|
| File | `master-shirt-export/Shirt_Shell.fbx`, 0.66 MB (0.655 MB) |
| Bones | 158 (153 + 5 wrapper) |
| Required UMA bones | 12/12 |
| Weights | 4,794/4,794, max 4 influences |
| UV | `UVMap`, 100% loops in [0,1] |
| World size | 0.6346 × 0.3793 × 0.7729 m — delta `0.0, 0.0, 0.0` |
| Fit (original) | median 18.3 mm, p95 31.0 mm, max 44.8 mm |
| Fit (exported, re-imported) | **median 18.3 mm, p95 31.0 mm, max 44.8 mm** |
| Checks | 8/8 pass, `ok=True` |

---

## Reusing this for another garment

The recipe is generic; only the measurements are per-asset:

```powershell
& $blender --background --factory-startup `
    --python scripts\blender\ExportShirtShellToBody.py -- `
    --blend <master.blend> --mesh Pants_Shell --outdir <dir> --render
```

`--armature` defaults to the mesh's armature-modifier target, and `--body` to `UMA_Human_Male`, so a
sibling garment needs no new flags. `Pants_Shell` (8,182 v, already UV'd) goes through unchanged —
step 6 detects the existing UV set and leaves it alone.

**Check these per asset**, because each one silently changes the answer:

- `uv_layers` — empty means a projection is needed; non-empty is never overwritten.
- Fit median — **if it is already 5–50 mm, do not apply any rotation or offset** (finding 3).
- REST vs POSED bbox — if they differ, the rig is posed and `use_mesh_modifiers=True` would bake the
  pose into the export.
- Whether the wrappers already exist — step 7 no-ops when `Uma_HumanMale` is already a bone.

---

## Outputs

All under `A:\Zombera\master-shirt-export\`:

| Path | What |
|---|---|
| `Shirt_Shell.fbx` | **The deliverable** — the body-ready garment |
| `shirt-shell-export.json` | Full measurement record (source, fit before/after, checks) |
| `export-log.txt` | Stage-by-stage log |
| `master-inventory.txt` | Whole-master inventory |
| `shirt-probe.txt` | Deep per-object probe |
| `worn/Shirt_Shell-clean-*.png` | Isolated worn proof (front/side/¾) |
| `worn/Shirt_Shell-uvcheck-*.png` | UV-checker pass |
| `worn/Shirt_Shell-*.png` | Worn renders with the master's other gear visible |

> **Why not `artifacts/`?** The repo convention puts pipeline output there. On this machine the
> sandboxed **shell** cannot write `A:\Zombera\artifacts` (or `Assets/`, `Packages/`, `scripts/`) —
> the sandbox cannot provision against those directories' ACEs — and Blender runs as a shell
> subprocess, so its output inherits that denial. The workspace root, `AgentScripts/` and the file
> tools remain writable, which is why the output sits beside the repo root. This is an environment
> constraint, not a design choice: move it to `artifacts/uma-export/` once shell writes land there
> again.

---

## Known limitations

- **The UV is a Smart-UV projection, not a hand-authored atlas.** Fine for texturing; if the shirt is
  to be painted on a tidy layout, unwrap deliberately and re-export — step 6 will preserve it.
- **Not yet imported into Unity.** Everything above is verified in Blender. The remaining gate is the
  Unity importer (`UmaValidateRigStage` requires `isReadable`, one `SkinnedMeshRenderer`, all
  `RequiredBones`, and every vertex weighted — all of which this export satisfies on paper).
- **`Shirt_White` carries no texture mapping** because there was never a UV set to map against; the
  new `UVMap` is an empty canvas waiting for one.
