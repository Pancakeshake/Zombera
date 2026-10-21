# UMA female body into the master blend

**Status: working end to end** (verified 2026-10-19). Adds UMA's female base body to
`Master_with_UMA.blend`, in the `UMA` collection beside the male body, skinned and ready to author
against. **13/13 merge checks, 18/18 cold-verify checks.**

| | Before | After |
|---|---|---|
| `UMA` collection | 5 objects | **7 objects** |
| Meshes | `UMA_Human_Male` (3,328 v) | + `UMA_Human_Female` (3,488 v) |
| Armatures | `Hips` (153 bones) | + `Hips_Female` (153 bones) |

```powershell
$blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
$master  = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"

# merge (writes a NEW file; the master is never modified unless --output names it)
& $blender --background $master --python scripts\blender\MergeFemaleUmaBody.py -- `
    --output "A:\Zombera\master-uma-export\Master_with_UMA_female.blend"

# cold-verify + render (opens the SAVED file, never reuses the merge's in-memory state)
& $blender --background "A:\Zombera\master-uma-export\Master_with_UMA_female.blend" `
    --python scripts\blender\VerifyFemaleInMaster.py -- --render

# read every number without writing anything
& $blender --background $master --python scripts\blender\MergeFemaleUmaBody.py -- --dry-run
```

Measured: the merge is **~90 s** on the 305 MB master and writes a **291 MB** output; the verify adds
**~40 s** including six EEVEE renders.

| Script | Role |
|---|---|
| `scripts/blender/MergeFemaleUmaBody.py` | The merge. The reusable piece. `--dry-run` for numbers only. |
| `scripts/blender/VerifyFemaleInMaster.py` | Cold verify + pose test + renders. |
| `scripts/blender/probe_skeleton_structural.py` | The evidence for §1. Read-only. |
| `scripts/blender/probe_uma_body_frames.py` | Per-FBX frame/unit check. Read-only. |

Source body: `artifacts/uma-export/source/Female_Unified_binary.fbx` — the sibling of the male source the
master's `UMA_Human_Male` already came from (3,488 v / 102 vgroups / 153-bone `Hips` rig vs the male's
3,328 / 102 / 153). Deliberately **not** `HumanFemale.fbx`, which is the DNA-applied generated body with a
158-bone wrapper rig.

Related: [`uma-master-merge.md`](uma-master-merge.md) (how the male and its rig got into the master),
[`uma-shirt-shell-export.md`](uma-shirt-shell-export.md) (lifting a garment back out),
[`uma-clothing-pipeline.md`](uma-clothing-pipeline.md) (the Unity side of a UMA body).

---

## 1. The one design decision: she keeps her own skeleton

UMA's male and female source rigs share **all 153 bone names**. Binding the female to the male's `Hips`
therefore looks free — and it is wrong, in a way nothing in the file will show you:

> **A body bound to a skeleton of different proportions looks PERFECT AT REST.** Blender's bind *is* the
> armature's rest pose, so rest deformation is the identity no matter where the bones are. The error
> appears only once the rig is posed.

Measured (`probe_skeleton_structural.py`), unit ratio pinned at 100: the **structural** bones disagree by a
**median 3.7 cm, worst 4.6–4.7 cm at `LeftArm`/`RightArm`**. Both bodies are the same 199.4 cm tall, but
her arm span is 9.3 cm narrower. A free-scale fit cannot reconcile them either — it wants scale 101.1 and
still leaves 3.4 cm — which is what proves this is **two skeletons**, not one skeleton in two units.

So she keeps her own 153-bone rig, renamed **`Hips_Female`** so the outliner never shows two objects called
`Hips`. A garment authored on her exports against the pivots her geometry actually has.

The pose test in the verifier holds this to account: rotate `LeftArm` 30° on one rig and that body moves
**0.40 m** while the other moves **0.000000 m**.

---

## 2. Five traps, all of which fail silently or late

### 2.1 The mesh and the skeleton arrive ninety degrees apart

`Female_Unified_binary.fbx` does not put its mesh and its skeleton in one frame — the same defect
[`PrepareUmaBody.py`](../scripts/blender/PrepareUmaBody.py) documents for UMA's male source body. The rigid
repair there (fit each bone to the weighted centroid of the vertices it drives, apply it to the
**geometry**, never to the bones) solves it here as a **90.001° rotation**.

| | median | p90 | max | % of body length |
|---|---|---|---|---|
| female before repair | 2.15 cm | 2.63 cm | 2.67 cm | **107.7%** |
| female after repair | 2.44 cm | 7.24 cm | 12.42 cm | 6.24% |
| **male control** | 2.37 cm | 8.03 cm | 13.81 cm | 6.94% |

The male body already in the master is the control: a correct rig reads **a few percent**.

### 2.2 …and the reason that went unseen is a SCALE-BLIND threshold

This is the finding worth keeping. The un-repaired gap measures **2.15 cm**, which reads as tiny — and the
probe duly reported `ALIGNED`. It is not tiny: the female FBX imports as a **1.99 cm tall figure**, so
2.15 cm is **108% of her body length**. The male source body has the *same* defect at 100× the scale, which
is why `PrepareUmaBody.py` caught it there.

> **Never threshold a bone-to-mesh gap in absolute metres. Express it as a fraction of body length.** An
> absolute limit is only meaningful once the file's unit scale is known, and when the scale is itself wrong
> the limit hides the very fault it was written to catch.

The probe is fixed and now reports **107.7% for the female and 107.4% for the male** — the same fault, which
is what makes the pair believable. Fixing it needed a second correction too: the gap is measured in world
space, so the normaliser has to be the *world* extent. Dividing a world gap by the mesh's *local* extent
gives a factor-of-100 lie on exactly this file.

### 2.3 The female imports 100× too small, and the male does not

Her mesh-local coordinates are in **metres** (1.9944 tall) under a 0.01 object scale, so she lands 2 cm
tall. The male's local coordinates are **centimetres** (199.376 tall) under the same 0.01 scale, which is why
he reads as 1.99 m. Same physical body size, different units. Bone data **and** mesh data are scaled ×100 so
both rigs share one convention; the script then re-solves the scale and reports it (the free fit reads
1.030, which is the bone-*shape* difference, not a unit error — a unit error would read 100).

### 2.4 `matrix_parent_inverse` is identity on the male and **1.088** on the female

Copying the male's arrangement blindly (`parent_inverse = basis = Identity`) moves the female body **~1 m**.
The imported pair is baked into the mesh data first. The script measures `parent_inverse @ basis` against
the transform derived from the two **world matrices** and reports both (they agree to 1.2e-7) — `matrix_world`
is what Blender resolves and cannot be stale the way the pair can.

### 2.5 A pose test built on `obj.data.vertices` always reads zero

`obj.data.vertices` is the **base** mesh and ignores the armature modifier entirely. The first pose test
therefore reported `0.0000 m` of movement for *both* bodies, which looks exactly like a completely unwired
rig. Read the evaluated mesh instead:

```python
evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
data = evaluated.to_mesh()          # free with evaluated.to_mesh_clear()
```

At rest the two readers agree, which is why this only bites the pose test — but the verifier uses the
evaluated reader everywhere, so a posed file can never be measured as if it were at rest.

---

## 3. What the merge does, in order

1. **Import** the female source FBX.
2. **Measure the control** — the master male body's bone-to-mesh gap, as a fraction of body length.
3. **Move the mesh into rig-local space** (world-matrix-derived transform, cross-checked against the
   parenting pair).
4. **Repair the frame** — rigid fit, det forced to **+1** (a reflection aborts the run: a body is near
   left/right symmetric, so a mirror fits as well as a rotation and silently reverses every triangle's
   winding). Applied to the **geometry only**; the weights are per-vertex indices and survive.
5. **Convert units** ×100 on both bone data and mesh data.
6. **Solve the placement** — rigid fit over the 153 shared bone heads, scale pinned at 1. Measured:
   rotation **0.4917°**, det **+1.00000000**, translation (4.3867, −0.0001, 0.1056) cm.
7. **Wire** — `matrix_world = offset @ Hips.matrix_world @ local_fit`; mesh OBJECT-parented with an identity
   pair (the male body's arrangement); armature modifier → `Hips_Female`.
8. **Group** into `UMA`, dropping the import's four wrapper empties — inert once the rig's world matrix is
   set explicitly, and two objects called `Global`/`Position` in one group would be ambiguous.
   `--keep-empties` retains them.
9. **Verify** 13 checks and refuse to write if any fails.
10. **Save** — never in place unless `--output` says so, and then a `.pre-female.blend` copy is taken first.

The master's `Hips` is the placement reference rather than a freshly imported rig, because it carries a
**~5.9° yaw correction** from an earlier fix that a new import would not have.

### The master carries 22 images nobody references

A plain save drops every datablock with no users. This master has **22**: the backpack, camo-hat and
camo-pants PBR sets plus a handful of unnamed images, all packed — measured 165 images in, **143 out**, 54 MB
lighter. That is a content change the task never asked for, so the merge sets `use_fake_user` on them
(Blender's only mechanism for keeping an orphan) and the output still measures **165**. `--purge-orphans`
opts in to the cleanup instead.

Nothing else is altered. Verified by diffing datablocks: materials 38 → 45, meshes 38 → 39, armatures
12 → 13, objects 53 → 55, images 165 → 165, and **nothing removed**.

---

## 4. Results

```
UMA collection            7 objects: Global, Hips, Hips_Female, Position,
                                    UMA_Human_Female, UMA_Human_Male, UMA_Male_Rig
UMA_Human_Female          3,488 verts, 6,932 polys, 102 vgroups -> 102/102 resolve, 1 UV set
Hips_Female               153 bones, matrix_world scale 0.01 (same convention as Hips)
Female height             1.9928 m   (male 1.9913 m - delta 1.5 mm)
Feet                      z_min = -0.0063 m
Bone-to-mesh gap          2.44 cm median / 12.42 cm max = 6.24% of body length
                          (male control   2.37 / 13.81 cm = 6.94%)
Facing                    toes -0.2487 m along world Y   (male -0.2428 m)
Female -> male nearest    14.7 mm median   (two different bodies, same pose)
Pose test                 LeftArm +30 deg moves its own body 0.40 m, the other 0.000000 m
Placement                 parked at x +1.8 m so both are visible; --offset 0,0,0 to sit at the origin
Datablock delta           +1 mesh, +1 armature, +7 materials, +2 objects, images unchanged at 165
Merge checks              13 / 13
Cold-verify checks        18 / 18
```

Outputs under `A:\Zombera\master-uma-export\`:

| Path | What |
|---|---|
| `Master_with_UMA_female.blend` | **The deliverable** — the master plus the female body |
| `merge-female-report.txt` | Every measurement the merge made |
| `verify-female.txt` | The cold-verify record |
| `female-pair-*.png`, `female-only-*.png` | Proof renders (both bodies / hers alone) |
| `skeleton-structural.txt` | The bone-agreement evidence behind §1 |

Also written beside the master as `Master\Master_with_UMA_female.blend`, so it can be opened directly. The
master itself is **untouched** — to adopt it:

```powershell
Copy-Item "<Master>\Master_with_UMA.blend" "<Master>\Master_with_UMA.pre-female.bak.blend"
Move-Item "<Master>\Master_with_UMA_female.blend" "<Master>\Master_with_UMA.blend" -Force
```

---

## 5. Reusing this for another body

Both scripts are generic over the FBX (`--fbx`, `--collection`, `--offset`, `--keep-empties`,
`--purge-orphans`, `--dry-run`). **Check these per asset**, because each silently changes the answer:

- **Unit ratio.** Run `--dry-run` and read the `free-scale fit` line. Far from 1.0 after the conversion
  means `UNIT_SCALE` is wrong for that file.
- **Bone-to-mesh gap as a FRACTION of body length** (§2.2), against the male control. Absolute metres mean
  nothing until the scale is known.
- **The repair's rotation.** 90.001° here. Near 0° means the file was already in one frame; anything else is
  worth understanding before trusting it.
- **`matrix_parent_inverse`** — identity or not decides whether it has to be baked.
- **Whether an object with that name already exists** — the script replaces a previous run's objects rather
  than suffixing them.
