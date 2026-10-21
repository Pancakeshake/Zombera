# Sharing the male rig's animation with the female body

**Status: working, verified 2026-10-19.** `Hips_Female` now drives the same clip the male rig does.

| Rig | `animation_data.action` | Slot | Clip |
|---|---|---|---|
| `Hips` (male) | `HipsAction` | `Hips` | 459 curves, frames 1–80 |
| `Hips_Female` | `HipsAction_Hips_Female` | `Hips` | byte-identical copy of the above |

**12/12** attach checks and **75/75** clothes cold-verify checks on the installed file, plus
`materials 50 → 50`, `images 163 → 163`, `objects 55 → 65` — nothing lost.

```powershell
$blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"

# inspect what animation the file actually holds (read-only)
& $blender --background <master.blend> --python AgentScripts\probe_animation.py

# attach: copies the source rig's action onto the target rig
& $blender --background <master.blend> --python scripts\blender\AttachAnimationToBody.py -- `
    --output A:\Zombera\master-uma-export\Master_with_UMA_animated.blend `
    --report A:\Zombera\clothes-fit\animate-report.txt --render A:\Zombera\clothes-fit\anim
```

`--source-rig` / `--target-rig` default to `Hips` / `Hips_Female`. `--share` binds the **same**
datablock instead of a copy. `--dry-run` reports what would change without writing.

---

## 1. Why a copy, not the same datablock

Both work, and the difference is only who owns the clip. The default is a standalone
`HipsAction_Hips_Female` so the female's walk can be retimed without silently changing the male's —
which matters more here than usual, because the two rigs have **different proportions** (her arm span
measured 9.3 cm narrower, her skull 3 % smaller), so a clip tuned on one will almost certainly be
tweaked for the other. `--share` exists for when a single source of truth is wanted instead.

## 2. The trap that would have made this fail silently

`HipsAction` keys **`pose.bones[...].rotation_euler`** — measured: `rotation_euler` is the *only* keyed
property, across all 153 bones.

> An euler F-curve is only evaluated when that pose bone's `rotation_mode` is an Euler mode. A pose
> bone left in `QUATERNION` ignores every rotation curve in the action: the action assigns, the curves
> exist, the timeline plays, and **the rig does not move**.

So the script copies `rotation_mode` bone-by-bone from the source rig before binding the action, and
then proves the pose actually changed. Measured in this file: **no mismatches** — every pose bone on
both rigs was already Euler — so the guard is insurance rather than a repair. It costs nothing and the
failure it prevents looks like a broken import rather than a mode mismatch.

## 3. Blender 5.1 slotted actions broke the obvious probe

`action.fcurves` **no longer exists** for a layered action in 5.1; the curves live under
`action.layers → strips → channelbags → fcurves`, with one slot per ID. The first version of
`probe_animation.py` died on `action.fcurves` before printing anything. Both `probe_animation.py` and
`AttachAnimationToBody.py` now read the legacy accessor if it exists and fall back to walking the
layers, so they work on either API.

Binding also needs the **slot**, not just the action: the script assigns `animation_data.action` and
then sets `action_slot` if it did not bind on its own.

## 4. Verification: the pose is compared, not assumed

An action can be assigned and still drive nothing, so assigning is not evidence. The run steps the
timeline to **frames 1, 20, 40, 60 and 80** and compares every pose bone's `matrix_basis` between the
two rigs:

| check | result |
|---|---|
| pose matches the male rig frame by frame | worst difference **0.000e+00** |
| the female BODY deforms across the clip | **0.6584 m** largest vertex displacement |
| `White_Shirt_F` animates | 0.2399 m |
| `Camo_Pants_F` animates | 0.4890 m |
| `Camo_Hat_F` animates | 0.3514 m |
| `Camo_boots_F` animates | 0.5376 m |
| `Backpack_F` animates | 0.2992 m |
| male rig still owns its own action | yes |

Zero difference is the right answer *because the animation is FK local rotations*: each bone's
rotation is expressed in its own space, so the same curves produce the same joint angles on a narrower
skeleton without any retargeting. The last two rows matter because they are the ones that catch a
binding that went to the wrong rig.

## 5. A plain save deleted 5 materials and 15 images — this is the expensive one

Bind the animation, save, and the file went **289.0 MB → 260.5 MB**. A `.blend` save writes only
datablocks that have users, and this master deliberately carries some that do not:

- the save dropped **5 orphan materials** (`Material_0.007/008/009/011/012`), 50 → 45
- that orphaned the **15 packed images** those materials pointed at, which the *next* save then dropped,
  163 → 148

None of it is visible in any weight, pose or count the task was verifying — only in the file size. Both
scripts now call `preserve_orphans()` before saving, which sets `use_fake_user` on every user-less
datablock and logs what it kept; `MergeFemaleUmaBody.py` already did the same for this file, for
exactly this reason.

> **Rule: any tool that saves this master must mark orphans first.** Verified after the fix:
> `materials 50 → 50`, `images 163 → 163`, `armatures 13 → 13`, `objects 55 → 65` (the 10 garments),
> `actions 3 → 4` (the one copy). Nothing lost.

The five garments were re-generated from `Master_with_UMA.pre-equip.blend` after the fix, so the
installed master carries the restored materials and images.

## 6. Seeing it

The clip runs **frames 1–80**. The scene timeline is 1–300 with the current frame at **101**, and the
curves extrapolate constant, so the file opens on the last frame — which is the rest pose, for both
rigs, because the clip returns to rest at frame 80. Scrub 1–80 to see it move. Left as-is on purpose:
the male rig had exactly this arrangement before, and matching it was the request.

Proof frames: `A:\Zombera\clothes-fit\anim\frame-{001,020,040,060,080}.png`.
