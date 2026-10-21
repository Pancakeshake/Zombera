# Equipping the `Clothes Source` garments onto both UMA bodies

**Status: working end to end** (verified 2026-10-19). The five garments in the master's
`Clothes Source` collection are now placed on, skinned to, and stand off both UMA bodies, in two
collections the user asked for:

| Collection | Objects | Bound to |
|---|---|---|
| `Weighted_Optimised_Clothes_Male` | `White_Shirt_M`, `Camo_Pants_M`, `Camo_Hat_M`, `Camo_boots_M`, `Backpack_M` | `Hips` / `UMA_Human_Male` |
| `Weighted_Optimised_Clothes_Female` | `White_Shirt_F`, `Camo_Pants_F`, `Camo_Hat_F`, `Camo_boots_F`, `Backpack_F` | `Hips_Female` / `UMA_Human_Female` |

**80/80** equip checks and **75/75** cold-verify checks on the installed file. `Clothes Source`
itself is untouched — it is still the source, with 5 unweighted, unparented objects.

```powershell
$blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
$master  = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"

# measure only, never saves
& $blender --background $master --python scripts\blender\EquipClothesOnUmaBody.py -- `
    --report A:\Zombera\clothes-fit\dry-run.txt --dry-run

# build + save + proof renders
& $blender --background $master --python scripts\blender\EquipClothesOnUmaBody.py -- `
    --output A:\Zombera\master-uma-export\Master_with_UMA_equipped.blend `
    --report A:\Zombera\clothes-fit\equip-report.txt --render A:\Zombera\clothes-fit\proof

# cold verify the SAVED file (reuses none of the run's in-memory state)
& $blender --background <saved blend> --python scripts\blender\VerifyEquippedInMaster.py -- `
    --report A:\Zombera\clothes-fit\verify-equipped.txt --render A:\Zombera\clothes-fit\final
```

| Script | Role |
|---|---|
| `scripts/blender/EquipClothesOnUmaBody.py` | The equip. `--dry-run` for numbers only, `--render` for proofs. |
| `scripts/blender/VerifyEquippedInMaster.py` | Cold verify + cross-rig isolation + renders. |
| `AgentScripts/probe_clothes_placement.py` | Compares the master's garments against the remesh working files. Read-only. |
| `AgentScripts/probe_body_regions.py` | Body band extents, garment dimensions, per-garment island counts. Read-only. |
| `AgentScripts/render_region.py` | Close-ups of one region (feet / head / torso), for judging fit at a readable scale. |

Outputs under `A:\Zombera\clothes-fit\`: `equip-report.txt`, `verify-installed.txt`, `proof/`,
`final/`, `installed/`, and the `state/` renders of the *before* condition.

---

## 1. The finding that explains everything: every garment was normalised to 0.95 m

| garment | longest dimension | axis |
|---|---|---|
| Backpack | 0.9494 | Z |
| Camo_boots | 0.9511 | Y |
| Camo_Hat | 0.9483 | Y |
| Camo_Pants | 0.9505 | Z |
| White_Shirt | 0.9529 | X |

Five independent assets do not agree to 3 mm by accident. Whatever produced this pack scaled each
garment so its **largest** dimension is ~0.95 m, which is why they cannot share one scale factor:

- a trouser's longest dimension genuinely *is* ~0.95 m, so the pants read correctly at 1.05×
- a cap's is ~0.30 m, so the hat needs **0.33×** — it was three times oversized
- the rucksack needs 0.52×, the boots 0.71× per boot, the T-shirt 0.82×

So the scale is solved **per garment, from a body landmark**, never from a constant. The same spec
then works on both bodies even though they differ in size (male 1.9913 m, female 1.9928 m but a 9.3 cm
narrower arm span and a 3 % smaller skull).

They are also in a **display arrangement, not a worn one**: `Camo_boots` is two boots laid out
front-to-back along local Y, and `Camo_Hat`'s long axis includes the brim.

## 2. The scale references used, per garment

Each is a body measurement, so nothing is hard-coded in metres:

| garment | scaled so that | male result | female result |
|---|---|---|---|
| `White_Shirt` | collar-to-hem = shoulder top → 3 cm under `LowerBack` | 0.822 | 0.775 |
| `Camo_Pants` | waist-to-ankle = `LowerBack` → 2 cm under the ankle | 1.052 | 1.110 |
| `Camo_Hat` | depth = skull depth + 0.065 brim | 0.327 | 0.332 |
| `Camo_boots` | each sole length = footprint × 1.06 | 0.71 | 0.67 |
| `Backpack` | height = `LowerBack`+0.05 → `Spine1` tail+0.02 | 0.520 | 0.478 |

## 3. Six traps, each of which produced a plausible wrong result

### 3.1 The boot flip was written the other way up, so both boots went on backwards

A boot's asymmetric landmark is the **heel**, which carries the tall shaft; the toe is the low, long
end. The body faces **−Y** (toes at y −0.1665), so the toe must end up at −Y.

Measured on the source pair: the tall end is at **+Y** (0.3865 m against 0.1009 m), i.e. *already*
correct. The first version of the test flipped when the tall end was at +Y and therefore turned both
boots around. The render showed it as a flat heel slab facing the camera with the ankle left bare —
while every count, weight and stand-off number still looked reasonable. Boot stand-off was **0.094 m**
with the boots backwards and **0.029 m** with them the right way round.

### 3.2 Centring a boot by its bounding box puts it behind the foot

A boot's bounding box stretches up and back over a **leaning shaft**, so its centre is not the foot's
centre. Aligning the box to the body's foot band left the heel hanging off the back and the ankle
exposed. The alignment that works is **sole to footprint**: take the boot's bottom 12 % of height as
its sole, take the body's footprint from vertices below `Foot.z − 0.015`, and match those.
Measured after the fix: sole `0.344 × 0.158 m` on a `0.325 × 0.145 m` footprint.

### 3.3 Inside-only clearance is not enough on a 438-polygon T-shirt

The first pass pushed out only vertices that were actually **inside** the body. The render then showed
pink streaks across the chest and both legs, because a garment triangle at this density spans 6–10 cm
and the body pushes through the *middle* of a triangle whose corners are all verifiably outside. This
repo already records the same defect from the Unity side, where it is handled by hiding the body.

The fix is to hold **every** vertex at a stand-off, not just the inside ones — still locally, so a hat
brim or a rucksack's far side is never touched. A second pass is needed because moving a vertex clear
of one face can leave it inside a neighbouring one in a crease.

### 3.4 A `LeftArm`-only pose test is a false negative for four of the five garments

The first pose test rotated `LeftArm` and reported **0.0000 m** for trousers, cap, boots and pack. That
reads as "the skinning is broken" and is not: none of those garments should be driven by an arm bone.
The test now poses `LeftArm`, `LeftUpLeg`, `LowerBack` and `Head` one at a time and credits each garment
with the bone that moves it most. The same mistake reappeared in the cold verifier and had to be fixed
twice — worth checking in both places.

The cross-rig half of that test is the valuable one: posing the male rig must move the male garments
and move the female ones by **< 1e-6 m**, which is what makes "a modifier wired to the wrong armature"
impossible to pass.

### 3.5 One stand-off threshold cannot serve a T-shirt and a rucksack

`median ≤ 0.05 m` failed the backpack at 0.18 m — correctly, because a rucksack *does* stand a hand's
width off the back. Each garment now declares its own budget, plus a shared rule that *some* part of it
must come within 45 mm of the body:

| garment | allowed median stand-off | measured (male) |
|---|---|---|
| `White_Shirt`, `Camo_Pants`, `Camo_Hat` | 0.050 m | 0.0150 m |
| `Camo_boots` | 0.075 m | 0.0288 m |
| `Backpack` | 0.320 m | 0.1818 m |

### 3.6 Saving after rendering put the camera and lights in the delivered blend

The render pass adds a camera and two suns to the scene. Saving *after* it produced **68 objects**
where 65 were expected, and the cold verifier caught it only because it asserted the count. The script
now saves first and renders second.

## 4. How the weights are made

Not bone heat, and not `DataTransfer`. This repo already records that Blender's auto-weighting fails
one-sided on garments (left/right mass ratio 34.95, envelope assigning nothing). Instead, for each
garment vertex:

1. find the nearest point on the **evaluated body** through a world-space `BVHTree`;
2. blend the owning face's three corners' weights by inverse squared distance to that point;
3. prune to the strongest **4** influences and renormalise.

Every garment ends with **0 unweighted vertices** and every vertex group names a real bone of its own
rig (6–20 groups per garment). The body stores 102 groups; only the ones the surface actually carries
are created.

**Geometry is stored in the body's own object space** (`inverse @ world`) and the garment gets the
body's `matrix_world`, so the two objects share one transform. The UMA rigs carry an object scale of
**0.0100**, and a garment left in world metres at identity beside them is the classic 100× blow-up.

## 5. Adjusting size and shape by hand

The placements are deliberately rigid (scale + rotate + translate) and then held at a stand-off, so
manual adjustment is normal editing, not a re-derive:

- **Move/resize**: each garment is an ordinary skinned object with its own `Armature` modifier. Edit
  its vertices, or scale the object and apply. The weights are per-vertex indices and survive anything
  that does not change the vertex count — dynotopo, remesh, decimate and subdivide **destroy** them.
- **Re-fit after an edit**: re-run with `--standoff <m>` to change the shell, or edit the placer for
  that garment. The placers are one function each (`place_shirt`, `place_pants`, `place_hat`,
  `place_boots`, `place_backpack`), not one generic solver.
- **The stand-off is the main comfort knob.** Raising it gives coarse facets more room; measured at
  0.015 m the shirt/pants read clean.
- **Known cosmetic residue** at this budget: a fold artifact on the shirt's chest, a small gap at the
  waist between shirt hem and trouser waistband, and the boots' shaft openings sit slightly proud.

## 6. Environment notes that cost time here

- **`scripts/` and the master's own directory are not writable from the sandboxed shell.** File edits
  under `scripts/` must go through the file tools, and writing the master needs an escalated copy.
  Blender render output cannot go to `A:\Zombera\artifacts` either — the workspace root works, which is
  why `clothes-fit\` sits beside the repo root.
- **The master is read while it may be in use.** It was re-saved at 11:30 mid-session, so an equipped
  file built earlier would have silently dropped that change. The delivered file was built afterwards,
  and `Master_with_UMA.pre-equip.blend` is the exact pre-install state.
