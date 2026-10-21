# Getting the UMA character (and its weights) into Master.blend

**What this is for.** `Master.blend` is where the character work happens, but it held no UMA rig and no
usable skin at all — so anything that needed a *weighted* UMA body (a grip, a garment, a retarget) had to
be done in a second file. This is the recipe that puts the UMA character into `Master.blend` properly, and
the four measured traps that stand between "the objects are in the file" and "the weights actually work".

```powershell
# Merge (writes a NEW file; Master.blend is never modified)
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" `
  --background "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend" `
  --python scripts\blender\merge_uma_into_master.py -- `
  --output   "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend" `
  --source   "A:\Zombera\artifacts\uma-export\uma_work.blend" `
  --collection UMA `
  --report   "A:\Zombera\artifacts\merge-uma-master\merge-report.txt"

# Verify + render three views (cold-opens the saved file; exits non-zero if a check fails)
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" `
  --background "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend" `
  --python scripts\blender\verify_uma_merge.py -- `
  --rig Hips --meshes "UMA_Human_Male,Shirt_Fix" `
  --out-prefix "A:\Zombera\artifacts\merge-uma-master\uma-in-master"
```

Measured: the merge is **~2 min** on a 389 MB base and the verify adds **~30 s** including three EEVEE
renders.

## What the two files actually hold

| | `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend` | `artifacts\uma-export\uma_work.blend` |
|---|---|---|
| Armatures | **13**, all 24-bone retopo rigs | **1**, the 153-bone UMA rig (object named `Hips`) |
| Meshes | 39 sources; **every one has `vgroups=0`** | 3, **all skinned**, 102 vertex groups each |
| Weighted meshes | only `Stripper.001` / `Swat.001` (22 groups) | `UMA_Human_Male`, `Shirt_Fix`, `UMARenderer` |
| Collections | `Melee`, `Guns`, `Bows`, `Explosives`, `Vehicles`, `Zombies`, `Retopo` | `Collection`, `_Archive`, scene root |

So there is nothing in `Master.blend` to *merge weights from* — the UMA body **is** the weight source, and
this is an **append**, not a transfer. The live UMA working set is exactly three objects:

- `Hips` — the 153-bone armature (`LeftUpLeg` / `LowerBack` / `RightUpLeg` are its roots)
- `UMA_Human_Male` — the body, 3,328 verts, material `Skin_Pink`
- `Shirt_Fix` — the garment, 2,564 verts, material `Shirt_White`

`_Archive` is excluded deliberately: it holds the original 2014 UMA import (`Global`, `Male_Unified`,
`Position`, `UMA_Male_Rig`, `UMARenderer`) and appending it would add a second, stale skeleton.

## Four traps, all of which fail *silently* or *late*

### 1. Appending the three names one at a time duplicates the skeleton

`bpy.ops.wm.append` pulls a datablock's **dependencies** with it. The UMA objects hang off a four-deep
empty chain — `Male_Unified <- UMA_Male_Rig <- Global <- Position <- Hips` — so appending name by name
re-walked that chain each time. Measured: **17 new objects and three copies of `Hips`**.

The copies are the dangerous part. The first `Hips` kept the name; the second became `Hips.001`, **and the
appended meshes' armature modifiers pointed at `Hips.001`**. The outliner showed a rig called `Hips`, and
every weight in the file was bound to a duplicate. Append **all names in one call**
(`files=[{"name": n} for n in ...]`) and let Blender resolve the shared chain once — this yields 7 objects
(3 + 4 dependencies) and zero duplicates.

### 2. Blender 5.1 rejects `use_all=`, and the failure reads as success

`bpy.ops.wm.append(..., use_all=False, ...)` raises
`TypeError: Converting py args to operator properties:: keyword "use_all" unrecognized`. Use `filename=`
for one datablock or `files=[...]` for several; do not pass `use_all`.

### 3. `bpy_prop_collection` slicing is a trap in 5.1 — and it fails *after* the work

`obj.data.vertices[::step]` raised `TypeError: slice indices must be integers` **even with an `int` step**.
Iterate by index (`for i in range(0, count, step): v = obj.data.vertices[i]`) instead.

What makes this expensive is *where* it fails: at the very end, during verification, **after** the append
had already succeeded. Two runs were spent reading a correct merge as a broken one. Two guards now make
that impossible to misread:

- `log()` writes the report file **on every line**, so an uncaught exception still leaves the full APPEND
  and VERIFY output readable. A report assembled only at the end is missing exactly when it is needed.
- The script **aborts before saving** if nothing was appended, so a failed run cannot leave a plausible
  but empty output file behind.

### 4. An empty render is not evidence of a broken rig

The first verification rendered three **completely empty** frames. The cause was the camera, not the
character: the hand-rolled look-at (`atan2(hypot(dx,dy), -dz)` / `atan2(dy,dx) + pi/2`) gives **yaw = 90°**
for a camera sitting on −Y looking at the origin, i.e. aimed 90° off to the side. Use Blender's own
`direction.to_track_quat("-Z", "Y")` — a camera looks down its local **−Z** with local **+Y** up, which is
exactly what that expresses. An empty frame from a bad camera looks identical to an empty frame from
unbound geometry, so aim the camera with a primitive that is known-good rather than derived inline.

## What "verified" means here

`verify_uma_merge.py` deliberately **does not reuse the merge's in-memory state** — it cold-opens the saved
file and checks:

- the rig exists, is an `ARMATURE`, carries **153** bones, and has **no `Hips.*` duplicate**;
- every bone it asserts on is real (`LowerBack`, `Spine`, `Spine1`, `LeftShoulder`, `RightArm`,
  `RightHand`, `LeftHand`, `LeftUpLeg`, `RightUpLeg`, `Head`) plus **30 `HandFingerNN_NN` bones** — the
  grip depends on those, so they are confirmed by pattern rather than by spot-checking one name;
- each mesh's **armature modifier points at `Hips`**, every one of its **102 vertex groups names a bone
  that exists**, and a **sample of vertices has no unweighted entries** (0/303 and 0/321 measured);
- mesh and rig world scale agree (**both 0.0100**) — a skinned mesh whose armature is at a different scale
  is the classic 100× blow-up;
- the character is **human-sized and on the floor** (1.993 m, `z_min = 0.014`).

**The armature OBJECT is named `Hips` but UMA's skeleton has no bone of that name.** The first version of
the verification asserted `bone 'Hips' present` and failed against a rig that was completely correct — its
roots are `LeftUpLeg` / `LowerBack` / `RightUpLeg`. Check a skeleton against the skeleton, not against the
name of the object that holds it.

## Result

```
BASE   C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend          52 objects  39 meshes  13 armatures  140 images
OUTPUT C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend 59 objects  41 meshes  14 armatures  140 images
binding_ok = True
```

New in the output: the `UMA` collection holding `Hips`, `UMA_Human_Male`, `Shirt_Fix`, with the four
dependency empties above the rig. `Master.blend` is **untouched** — `merge_uma_into_master.py` only writes
a second file to its own path, and takes a `<output>.pre-uma.blend` copy if asked to overwrite its input.

Renders (front / side / three-quarter) land next to the report as
`artifacts\merge-uma-master\uma-in-master-{front,side,three_quarter}.png`.

## Placement caveat

Everything already in `Master.blend` sits **at the origin** — `Nurse`, `Sedan` and `Uzi` all report the
same `-0.956..0.956` bounds — so the appended UMA character lands on top of that pile. That is correct if
each source is used by moving it into position on demand, and wrong for a file meant to be *looked at*.
The merge takes an `--offset X,Y,Z` (applied to unparented objects only, so a parented mesh is not moved
twice) if the UMA set should be parked somewhere clear instead.
