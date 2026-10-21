# Zombie retopo pipeline — retopo → UV/bake → rig → export

**Status: working end to end** (verified 2026-10-15). Character used to establish it: the `Nurse` from
`Zombies` / `Master.blend`. Result: **1,814 verts / 1,108 polys (98.7% quads), UV'd, 24-bone Humanoid rig,
1,111/1,111 weighted, exported to a 0.21 MB FBX.**

Verified in the Unity Editor, not just in Blender: the shipped `Nurse_Retopo.fbx` imports as
`animationType=Human` with `avatar 'Nurse_RetopoAvatar' isValid=True isHuman=True`, 22/22 Humanoid bones
mapped and **0 required bones unmapped**, standing upright with `head y=1.4909` above `foot y=0.1202`
(the original nurse measures `head y=1.5093` / `foot y=0.2053`). See "Which rig ships?".

This is the runbook for turning an existing character mesh into a game-ready asset. Background on the
remesher itself, its flags and its engine contract lives in
[`quad-remesher-cli.md`](quad-remesher-cli.md) — this document is the **pipeline order and the traps**.

---

## TL;DR — the stages

| # | Stage | Command | Produces |
|---|---|---|---|
| 1 | Retopologise | `quad_remesh_gui_cli.py` | `Nurse_1000.blend` — 1108 polys, no UVs |
| 2 | UV + bake | `qr_bake_textures.py` | `Nurse_baked.blend` — `UVMap` + 4 baked 2048² maps |
| 2b | **Pad the atlas + correct the bake's brightness** | `measure_albedo_gain.py`, `pad_baked_textures.py` | `padded_textures/` — **not optional, see findings 5, 5b and 5c** |
| 3 | Rig | `rig_transfer_weights.py` | `Nurse_rigged.blend` — 24 bones, all verts weighted |
| 4 | Textures + export | `rig_with_padded.py` | `Nurse_rigged.fbx` + padded textures |
| 5 | **Fix the normal map's import type in Unity** | `AgentScripts/FixRetopoTextureImport.cs` | `NormalMap`/`DXT5` instead of `Default`/`DXT1_SRGB` — see finding 5d |

Run it in one go: `powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse`
(measured **68 s**, all stages verified). It publishes to
`Assets/00_Inbox/Models/Nurse_Retopo.fbx` plus a `Nurse_Retopo.fbm/` folder of padded PNGs; pass
`-Inbox ""` to skip that step.

**Overwriting that same path is what keeps the scene object alive.** `ZombieTest.unity` already contains a
`Nurse_Retopo` object referencing this FBX's mesh and avatar, sitting beside the original `Nurse_Zombie`, so
**each pipeline run updates it in place** with no re-wiring — Unity matches the `.meta`, and therefore the
GUID, by filepath.

**Stage 2 is the UV fix.** The retopo output has **no UV layer at all** (`uv_layers=[]`); `smart_project`
plus the texture bake is what creates the usable layout. "Fix the UV" and "bake" are one operation here.

---

## The findings that make this work

Every one of these broke the pipeline silently until it was found. They are the reason the scripts look
the way they do.

### 1. Auto-Rig Pro mis-detects the limbs on this mesh — do not trust its auto-bind

ARP's Smart detection placed limb chains wrongly. Measured on the `Nurse`:

```
c_index3.l   head z = -0.923     <- a FINGER controller at the FOOT
forearm.l    head (-0.195, 0.114, 0.313) tail (0.165, 0.008, -0.127)   <- arm runs through the body
```

Animated vertices then stretched up to **122x**. Root cause: hand markers were seeded from an assumed
pose. This character is near **T-pose** (hand at z=1.290 against a hip at 0.988), and every attempt to
derive the hand from silhouette geometry landed on the **skirt**.

**The fix is to not re-detect at all** — see finding 4. If ARP is genuinely needed, the hand seed must come
from the **outermost 5% of vertices by |X|**, which are the hand whatever the pose (measured on this mesh:
a tight blob at X 0.759..0.884, Z 0.462..0.525, span 0.063 — no garment reaches it).

### 2. The FBX armature imports at object scale 0.01

```
armature before: loc=(0.0, 0.0, 0.0) scale=(0.01, 0.01, 0.01)
```

The skeleton lives in armature-local space 100× larger than the mesh. The armature modifier evaluates
bones in **armature space**, so mesh and bones were 100× apart — every bind displaced everything.

**Fix:** apply the armature's transform to its bone data so its world matrix is identity, then scale the
mesh data into those same units. Both objects at identity ⇒ the modifier is a pure skin deformation.

### 3. The armature imports POSED, not at rest — this was the real killer

```
BONE Hips  pose matrix_basis translation=(-0.3043, 1.8453, 0.2496)
           pose matrix translation=(-0.2203, -0.9521, 2.6279)
           rest matrix translation=( 0.0037, -0.0463, 0.9879)
```

An armature modifier evaluates **pose minus rest**, so a non-identity rest pose displaces the whole mesh —
measured **rest deviation 2.07 m on a 1.9 m character**. No object-transform correction can fix it.

**Fix:** before binding, detach animation data and clear every pose bone:

```python
for pb in arm.pose.bones:
    pb.matrix_basis = Matrix.Identity(4)
    pb.rotation_mode = "QUATERNION"
    pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
    pb.location = (0.0, 0.0, 0.0)
    pb.scale = (1.0, 1.0, 1.0)
```

That single change produced `rest deviation 0.000000`.

### 4. Blender's auto-weighting fails one-sided on this mesh — transfer the authored weights instead

```
bone heat  -> left-mass=901.1  right-mass=25.8  ratio=34.95      <- LeftUpLeg 268.4, RightUpLeg 0.0
envelope   -> weighted=0/1111                                     <- assigned nothing at all
```

Heat weighting needs a clean volumetric interior and degrades silently on a shell-like garment mesh.

**Fix:** the original asset already has correct weights. Keep the FBX's own mesh as the weight source and
copy its vertex groups onto the retopo mesh with a **Data Transfer** modifier
(`VGROUP_WEIGHTS`, `POLYINTERP_NEAREST`). Result: `weighted=1111/1111, ratio=0.94`.

The same trap in ARP terms: matching all 65 source bones (including 27 finger bones and dozens of
twist/corrective helpers) turned the mesh into a ball — spans 2.17–2.47 m on a 1.9 m character. ARP's
finger controllers expect their own base/tip convention. **Map only core bones.**

### 5. A coarse retopo mesh covers only ~28% of its texture atlas — pad it, or it renders dark

This one only shows up when you *look* at the result, and it is the difference between "the material
survived" and "the material is right".

A 1,000-quad mesh has few, small UV islands, so most of the atlas is empty, and the bake leaves that empty
space **black**:

```
atlas coverage: 72671 / 262144 texels = 27.7%      <- 72.3% is background
baked  basecolor  lum p05=0.000  p50=0.000  p95=0.424
source basecolor  lum p05=0.184  p50=0.510  p95=0.843
```

A 2048² texture imports with **12 mip levels**, and each level is the average of the one above. With 72%
of the atlas black, every coarse mip is dragged toward black, so the model darkens and mottles the moment
it is not right in front of the camera — worst at the island borders. That is the "weird dark patches".

**Fix — `pad_baked_textures.py` (stage 2b).** Flood each island's edge colour outward into the empty
texels so the filter has plausible colour to sample instead of black. Measured on the mip pyramid:

| mip level | before | padded | change |
|---|---|---|---|
| 0 | 0.1146 | 0.2267 | **+97.8%** |
| 1–5 | 0.1146 | 0.2267 | **+97.8%** |

Every level, including the coarse ones a distant model converges to, comes out 97.8% brighter.

Two implementation details that each cost a run:

- **Nearest-colour flood fill, not repeated averaging.** Averaging takes the mean of already-averaged
  neighbours, so brightness decays with distance: after 24 passes the padded atlas still measured
  `p05=0.000` and only reached `p50=0.078`. A multi-source BFS that copies the nearest filled texel's
  colour keeps the island's own brightness at any distance — `p50=0.233`.
- **"Empty" includes the flat normal.** The first attempt detected only transparent/black texels, so it
  padded basecolor, emission and roughness by ~360k texels each and the **normal map by exactly zero**
  (its empty areas are flat `(0.5, 0.5, 1.0)`, not black).
- **Padded pixels must be written out.** Modifying `img.pixels` alone changes nothing on disk, and
  `pack_all()` cannot be relied on here: the bake leaves some images pointing at source paths that no
  longer exist, so it aborts. The script saves each padded image to its own file and repoints the image
  at it.

Because the padding pass runs on the baked (unrigged) mesh while the armature lives in a different file,
`rig_with_padded.py` swaps the padded images into the rigged file at export time. That is valid because
the UV layout is identical between the two files.

**But the swap needs `unpack()` first, and without it the whole of finding 5 is silently undone.** Repointing
an image's filepath and calling `img.reload()` on an image that is already **packed** keeps the *existing*
packed buffer — the pixel data does not change at all. Measured on this asset:

```
swap without unpack:   "swapped 4 channels"   Nurse_final.blend basecolor p50=0.0000 black=0.580
swap with unpack:                             basecolor p50=0.2340 black=0.110
padded file on disk:                          basecolor p50=0.2340 black=0.110
```

So the export logged success and shipped the **unpadded** atlas anyway — the exact defect finding 5 exists
to prevent. The fix is one line before `reload()`:

```python
img.unpack(method="REMOVE")   # drop the packed buffer so reload() actually re-reads from disk
img.reload()
img.pack()
```

`pad_baked_textures.py` itself is **not** affected: it writes padded pixels out with `img.save()` and reads
them back for verification, so the files on disk are genuinely padded (`VERIFY ... p05=0.000 p50=0.233`).
The failure is confined to the *swap*, which is why it went unnoticed — the padding step passes its own
check while the export quietly ignores its output. **After fixing this, re-run stage 4 (and 3-4 on the ARP
route) or the shipped FBX keeps the unpadded atlas.**

Fixed and re-verified end to end: `diag-padded-swap.py` on the rebuilt `Nurse_final.blend` reports the
in-blend image at `packed=True p50=0.2340 black=0.110` — the padded values, not the unpadded
`p50=0.0000 black=0.580`.

### 5b. The padding's REACH was a guess, and it was too small — 9.8% of the atlas stayed black

Finding 5 fixed the *algorithm* (nearest-colour flood fill, not repeated averaging) but not the
*distance*. The fill was capped at `passes * 8` texels with nothing checking that against the atlas, and
the pipeline ran `--passes 24` → **192 texels of reach**. Measured on this atlas, the empty texels sit
much further out than that:

```
empty texels   2,423,762 / 4,194,304  (57.8% of the atlas)
distance to nearest island, in texels:  p50=82  p90=230  p95=270  p100=405
```

| reach | residual black |
|---|---|
| 128 (`--passes 16`) | 19.4% |
| **192 (`--passes 24`, what shipped)** | **9.8%** |
| 512 (`--reach 512`) | **0.0%** |

The step reported success throughout, because "the padding ran" was never the same claim as "nothing is
left black" — and the residual black sat exactly where bilinear filtering and mipmapping blend it into
the islands, producing dark spikes and a model that reads as ~2× dark. A cap that is not checked against
the data is a silent failure, not a budget.

**The fix: the reach is now MEASURED (`required_reach`) and a too-small value is refused** unless
`--allow-partial-pad` is passed. The budget is taken from the **basecolour** atlas, deliberately not the
max across channels: the emission map is black over 99% of the sheet by design (its islands are 0.7%),
so it demanded a 614-texel reach — 50% more work to make an already-black texture blacker, on a map whose
`_EMISSION` keyword is off in the material anyway.

Verify with `scripts/measure_atlas_gaps.py <unpadded basecolor.png>`, which prints the distance
distribution and what each reach would leave behind. A correct pad leaves **0** black texels; anything
else is a bug, not a tradeoff.

### 5c. A textured bake comes out at ~half the source's brightness, and the gain is now measured

With the padding fixed the model was *still* dark, and the cause was upstream of it: the baked albedo
itself lands at about half the source texture's brightness. Measured on island texels only (the
background is black by construction, so a whole-image mean measures coverage, not colour):

```
baked atlas, island texels   p05=0.0627 p50=0.2627 p95=0.4719 mean=0.2716
source texture (Image_0.jpg) p05=0.1817 p50=0.5098 p95=0.8443 mean=0.5229
ratio  p50=0.515  mean=0.519        ->  gain 1.93
```

It is a real render difference, not a measurement artifact. Two copies of the *same* mesh, side by side,
one light, one camera, differing only in material:

| | source material | baked material |
|---|---|---|
| mean | 69.4 | **45.8** |
| p50 | 62.2 | **40.8** |
| p95 | 158.8 | **102.1** |

**Every mechanism was tested and eliminated**, so do not re-derive these:

- **the projection is not missing** — a cage sweep from 0.001 to 0.4 × max-dimension moved p50 only
  0.174 → 0.197, and the black fraction stayed at 37.1% throughout;
- **the bake harness is faithful** — a constant Base Color of 0.8 bakes back as 0.8902, which is exactly
  sRGB(0.8), so the transfer and the save round-trip preserve what they are given;
- **the target's sRGB colour space is the right one** — `Non-Color` is 4× worse (ratio 0.115 vs 0.510);
- **the source material is innocent** — `Material_0.018`'s Base Color is a single image texture
  (`Image_0.018`, linear mean 0.5237) with nothing multiplying it, no vertex colours, object colour 1.0.
  Note the datablock names do not match their files: `Image_3.017` is the black emission map and
  `Image_0.018` is the bright albedo, so never pick a texture by filename here.

What remains is simply that a *textured* bake lands at ~51% while a *constant* one does not. So the gain
is **measured per asset** by `scripts/blender/measure_albedo_gain.py` and applied by the pad stage
(`--gain`), **before** the flood fill so the padding inherits the corrected brightness instead of leaving
a dark halo around every island. The normal map is excluded: it stores a direction, not a colour, and
scaling it would tilt every normal.

Result on the Nurse: atlas mean luma **57.8 → 120.5**, against the source's 133.3, with black texels
**9.8% → 0.0%**, and island interiors p50 **59.5 → 120.5**.

### 5d. The normal map must be imported AS a normal map, or Unity decodes it as colour

Blender writes the four channels without knowing how Unity will read them, so a baked normal map arrives
as a plain colour texture. Measured on the shipped asset against the original:

| | retopo (before) | original |
|---|---|---|
| `textureType` | `Default` | `NormalMap` |
| `sRGBTexture` | `True` | `False` |
| imported format | `DXT1_SRGB` | `DXT5_UNorm` |

Two separate faults in one: tangent-space normals decoded through sRGB have every normal skewed, which
flattens shading into a "dark on one side, light on the other" look; and DXT1 is the wrong block format
for a vector map (5 bits per channel, no alpha) — `NormalMap` type is what selects the correct one.

The `.meta` does not fix itself, and re-importing the FBX does not either. After publishing the FBX,
correct it in the Editor — `AgentScripts/FixRetopoTextureImport.cs` runs via
`unity command eval_file --file AgentScripts\FixRetopoTextureImport.cs` and both fixes and reports:

```
normal before: type=Default sRGB=True
normal after : type=NormalMap sRGB=False
Nurse_basecolor_2048.png  type=Default sRGB=True format=DXT1 mips=12
Nurse_normal_2048.png     type=NormalMap sRGB=False format=DXT5 mips=12
```

That is also the moment to confirm the basecolour really is `Default` + sRGB, since a future change to
the import defaults could silently flip it.

### 6. Do not pre-rotate the geometry for Y-up — and never judge an FBX by its raw vertex array

This one shipped an **upside-down character** while every check on the Blender side said the export was
fine, so it is worth more than the other five.

Stage 4 used to bake `Matrix.Rotation(radians(-90), "X")` into the mesh and armature and then call
`export_scene.fbx` with **no** `axis_up`/`axis_forward`. Decoding the resulting node tree showed what that
produced:

```
MODEL Armature   Lcl Rotation = -180.0000
MODEL Nurse      Lcl Rotation = -180.0000
declared UpAxis  = 1 (Y)      raw geometry tall along Y, head at +Y
```

The file is Y-up *and* the geometry is already Y-up, so Unity applies no axis correction — and then honours
the baked **−180**, which maps the head from +Y to −Y. The character rendered upside down in Unity while
looking correct when re-imported into Blender.

**The fix: let the exporter do the conversion.** Do not touch the geometry; pass the axis flags instead.
That is what every other exporter here that lands correctly does (`ExportWeaponsToInbox.py`,
`ExportShirtToInbox.py`, the `build_*_kit.py` kits):

```python
bpy.ops.export_scene.fbx(..., apply_scale_options="FBX_SCALE_NONE", global_scale=1.0,
                         axis_forward="-Z", axis_up="Y")
```

**The measurement trap — this is the part that cost the most time.** `fbx-geometry-axis.py` decodes the raw
`Geometry/Vertices` array and compares which axis it is tall along against the file's declared `UpAxis`. It
called a correct ARP export a MISMATCH and an incorrect one CONSISTENT, because **the raw vertex array is
not world space** — a `Model` node may carry an `Lcl Rotation` that re-orients the geometry on the way to
the scene root, and the declaration plus that rotation are *two halves of one conversion*. Measured on
`nurse_axis0_x1000_NONE.fbx`: raw geometry tall along Z, `UpAxis = 1 (Y)`, but `MODEL Nurse Lcl Rotation =
-90` maps Blender +Z onto +Y, so the world-space result is Y-up and correct-looking — and it measured
**upside down in Blender anyway**, because `Lcl Rotation` also carries a `RotationOrder` and an optional
`PreRotation` that reading a single angle cannot account for.

**Use `fbx-upright-check.py` instead.** It imports the file into a clean scene and reports world-space
bounds, the head/foot bone heights, and the height in metres — i.e. the geometry *after* the file's own
transforms and unit scale are applied. Blender's importer converts a file's declared `UpAxis` into Z-up and
Unity's converts the same declaration into Y-up, so orientation parity holds: **upright in Blender after
import means upright in Unity.** Its verdicts, measured:

| file | world Z range | head vs feet | verdict |
|---|---|---|---|
| `Nurse_Zombie.fbx` (reference, known good) | 0.0000 .. 1.7000 | head 1.51 above foot 0.21 | OK, 1.70 m |
| `Nurse_Retopo.fbx` **before** the fix | **−1.7000 .. 0.0000** | landmarks not found | flipped about the origin |
| `Nurse_Retopo.fbx` **after** the fix | 0.0000 .. 1.7000 | head 1.51 above foot 0.08 | OK, 1.70 m |

The pre-fix range is the exact mirror of the reference's, which is the signature of a baked 180 about X.
The script flags `max z <= 0.01` explicitly for this reason — the height check (1.70 in range) and the
tall-axis check both passed on the broken file, so without that test the report still said OK.

Confirmed in the Editor as well, on the `Nurse_Retopo` object in `ZombieTest`: world y `−0.2039 .. 1.8360`,
`head y=1.4909` above `foot y=0.1202` — against the original nurse's `head y=1.5093` / `foot y=0.2053`.

### 7. Stage 2b identified its inputs by packed state — which stage 2 had just set

`pad_baked_textures.py` selected the images to pad as *"what the target's material samples, and not packed"*,
on the reasoning that a packed image is an input from the source asset and every bake is saved to its own
file. The second half of that is what was wrong: **stage 2 packs its own outputs.** Measured in `2-bake.log`:

```
PACKED 'Nurse_basecolor_2048.png'
PACKED 'Nurse_emission_2048.png'
PACKED 'Nurse_normal_2048.png'
PACKED 'Nurse_roughness_2048.png'
```

So by the time stage 2b opens the file every bake is packed, and the filter rejects all of them. The Nurse
survived only because the name-matching fallback (`startswith(("Nurse_", "Material_"))`) happened to find
them first. The **Fire_Axe failed outright**:

```
[pad] no unpacked images on 'Axe' material - falling back to name matching
no baked images found to pad
```

The rule is now **"what the target's material samples, minus what the source's material samples"** — the
actual definition of a bake result, independent of how a downstream stage stores it:

```
[pad] source object 'Axe_source' contributes 3 texture(s) to exclude
[pad] padding targets: [('Axe_basecolor_1024.png', 'packed'), ...]
```

**That failure would have been silent in the pipeline.** `run_retopo_pipeline.ps1` guards stage 2b with
`Test-Path $paddedDir`, but `artifacts/pipeline/padded_textures/` **accumulates PNGs from every previous
character** — it still held `char1_*` and `Nurse_*` files — so the guard passes on a stale directory however
badly the stage failed. Clear that directory, or check for `<object>_*` files specifically.

**The write-out had the packed-buffer trap too.** It set `filepath_raw`, called `save()`, then `reload()` —
and on a **packed** image `reload()` keeps the existing packed buffer rather than re-reading the file, so the
`pack_all()` at the end re-packs the stale pre-padding pixels. Identical defect to the one already fixed in
`rig_with_padded.py`, arriving by a different route. Both now `unpack(method="REMOVE")` first. Verified after
the fix: `VERIFY Axe_basecolor_1024.png on disk: lum p05=0.056` — a `p05` above zero is the padding present.

### 8. Quad Remesher: `--keep-source`'s copy arrives SELECTED, and that fails the operator

Every weapon retopo died with `RuntimeError: Error: You must select one and only one object.` from
`bpy.ops.qremesher.remesh()`, on a file whose single object was demonstrably selectable — verified
separately with `select_set(True)` / `select_get()` returning `True`.

The operator's guard is one line, in `qr_operators.py:485`:

```python
sel_objects = context.selected_objects
if len(sel_objects) != 1:
    self.report({'ERROR'}, "You must select one and only one object.")
```

Instrumenting the selection at the moment of the call gave the whole answer:

```
[qr-cli] selected inside override: ['Frying_Pan', 'Frying_Pan_source'] (active=Frying_Pan)
```

**`--keep-source` creates its pre-remesh copy already selected.** `select_only()` cleared the selection by
walking `bpy.context.view_layer.objects`, and in a timer callback that enumeration misses the copy — so two
objects were selected and the guard refused. It now walks **`bpy.data.objects`**, which is complete.
Verified: `selected inside override: ['Frying_Pan']` → `DONE phase=done ok=True elapsed=1.1s`.

Two things made this expensive to find, and both are worth keeping:

- **The selection has to be made INSIDE the override.** `begin()` runs from a timer callback where
  `bpy.context.selected_objects` raises `AttributeError: 'Context' object has no attribute
  'selected_objects'` outright, and `bpy.context.view_layer` resolves to a *different* view layer than the
  one `ui_context()`'s `temp_override(window=...)` gives the operator. Selecting outside and being checked
  inside looks at two different things. `select_only(target)` is now called within the `with ui_context()`
  block.
- **A failed remesh used to hang for the full `--timeout`.** The exception escaped `begin`, so the poll
  timer was never registered and the GUI Blender sat there with no further output — which reads as a slow
  engine rather than an immediate failure. It is wrapped now and reports `DONE phase=error ok=False` at once.

The same reasoning applies to `--keep-source` in any other stage: **it leaves a second object in the scene,
and "one object" is an assumption several operators make.**

### 9. `DIFFUSE|COLOR` bakes `base x (1 - metallic)`, so a metal asset bakes dark

Stage 2 bakes albedo as `DIFFUSE` with `pass_filter={"COLOR"}`. That pass returns the **diffuse colour**,
which for a Principled BSDF is `base_color * (1 - metallic)` — a metal has no diffuse component, so what
comes back is not the albedo. On an organic character `metallic = 0` and the distinction never appears,
which is why it survived every character run and appeared on the first weapon.

Measured on the melee weapons in `Weapons.blend`, whose `Metallic` is **texture-driven** (from the metallic
map's red channel, mean ~0.49): the bake would have returned `base * 0.51` — the asset about half as bright
as it should be, varying with the metallic map, and logged as `BAKED basecolor -> ...`. At the limit the same
bug is total: the sibling script `reunwrap_rebake.py` records a `Metallic = 1.0` constant producing
`lum mean=0.0000 over 60,788 samples` — a fully black albedo, reported as a successful bake.

Stage 2 now zeroes `Metallic` on the source materials **for the albedo pass only**, and restores it after.
Two details that are easy to get wrong:

- **The link has to be removed, not the value set.** A linked socket ignores `default_value`. `Metallic` here
  is linked to a `SEPARATE_COLOR` node.
- **Capture the upstream SOCKET, not the `NodeLink`.** Holding the link and calling
  `links.new(saved_link.from_socket, socket)` afterwards raises
  `ReferenceError: StructRNA of type NodeLink has been removed` — Blender invalidates the link's RNA the
  moment it is unlinked. Measured: `Baking map saved to internal image`, then the ReferenceError, then the
  stage exited **without saving its output**, so the failure reads as "stage 2 produced no output" with a
  bake log that says the bake worked.

Baking from the master also yields **four** channels where the FBX source yielded three — the master's
materials wire `Roughness` as well, so the roughness pass is no longer skipped.

### 10. `Emission Strength = 0` makes the metallic EMIT reroute bake pure black

Finding 9's counterpart, and it defeats the escape hatch that finding 9's fix depends on. Blender has no
METALLIC bake type, so metallic is rerouted into the source's `Emission Color` and read back with an `EMIT`
bake. But emission is `Emission Color x Emission Strength`, and **Blender 4.x defaults `Emission Strength`
to 0.0**. The reroute therefore emitted nothing, and the whole channel baked black:

```
Sedan_metallic_2048.png    min=0.0000  max=0.0000  mean=0.0000  nonzero=0/79138   EMPTY
```

Every log line still read as success — `REROUTE metallic: 'Metallic' -> 'Emission Color' (linked)`,
`BAKED metallic -> ...png`, `BAKED_CHANNELS ['basecolor', 'roughness', 'normal', 'metallic']` — and the
material was rebuilt with a black map wired into `Metallic`. The only trace was one easily-missed line from
stage 3: `Sedan_metallic_2048.png  NO ISLANDS (fully empty) - nothing to pad, skipping`, which reads as a
note about the asset rather than a failure of the stage.

**The measurement that proved it was a bug and not a dielectric car:** the source ORM map's blue channel
measures `mean=0.0623 max=0.6353` with 44% of texels non-zero. There was metal to bake. After forcing
`Emission Strength` to 1.0 for the duration of the pass (and restoring it), the same channel bakes
`max=0.5961`, matching the source.

Two notes on scope. The **melee and ranged weapons were never affected** — measured, their metallic maps
are full of real content (`Fire_Axe` max 0.9647 mean 0.1424, `Pistol` mean 0.4602). Their materials carry a
non-zero strength; the Sedan's came from Meshy AI with the 4.x default. And a legitimately dielectric
material also bakes near-zero, so **`max` alone cannot distinguish "no metal here" from "the bake captured
nothing"** — compare against the source map.

`measure-baked-channels.py` exists for exactly this: it classifies each channel `EMPTY` / `PARTIAL` /
`FULL` and lists the empty ones, so "the bake wrote a file" stops being the same thing as "the bake worked".

### 11. A prop is not a character — measure the symmetry axis, and do not trust the shape-based upright test

**The symmetry axis is a property of how the asset was modelled, not of what it is.** Quad Remesher's
symmetry is a hard prior: it will fold a non-symmetric model onto itself. Characters here are left-right
symmetric about X, which is the script default — and the Sedan is not. It runs its **length along X**
(0.9546 x 0.3882 x 0.2915, so X is length, Y width, Z height), the opposite of the usual DCC car
convention, so `--symmetry X` would have mirrored the front onto the back.

`check-mesh-symmetry.py` settles it by measurement — a KD-tree nearest-neighbour of each vertex against its
own mirror image, per axis, about the bounding-box centre:

```
SYM axis=X  within= 16.44%  mean=0.01620 (5.557%)  -> not symmetric
SYM axis=Y  within= 96.86%  mean=0.00240 (0.822%)  -> PARTIAL      <- the real axis
SYM axis=Z  within=  3.67%  mean=0.03708 (12.719%) -> not symmetric
```

96.9% within tolerance with a mean error of 0.8% is what a Meshy-AI car looks like: symmetric in intent,
noisy in execution. Forced symmetry then snaps the retopo to the mirrored half, which is what makes the
panel lines and the wheel arches even.

**And `fbx-upright-check.py` cried wolf on it.** Its verdict asserted `tall != "Z" -> arrives rotated`,
which is a humanoid assertion — a character is taller than it is wide, so a wrong up axis shows up as "tall
along X". A car is longest along its LENGTH, so correct looked like this:

```
world spans   X=0.9512  Y=0.3663  Z=0.2871     (tall along X)
-> PROBLEM: not Z-up after import (tall along X) -> arrives rotated
```

while the file was exactly right — X=0.9512 Y=0.3663 Z=0.2871 against the source's 0.9546 0.3882 0.2915,
same axis assignment, same Z range (-0.1419..0.1452 vs -0.1453..0.1462). The assertion is now gated on the
humanoid band, the same gate the floor check already used, and a prop reports its spans with an explicit
"no shape-based assertion" instead. **For a prop the real test is comparing the exported spans against the
source that produced the file** — there is no expected aspect ratio to check a prop against.

### 12. `--exact` shatters a vehicle's wheels — adaptive mode is what a car needs

The same root cause as the firearms finding above (a uniform quad size cannot describe a small feature),
arriving on a much larger asset. The Sedan's wheels are spoked, and at a quad size tuned to tile the body
they come back as loose angular shards — while the body itself is clean, so the damage is easy to miss in a
three-quarter view and obvious in a side view.

```
--exact --quads 3000   -> 5658 polys   wheels SHATTERED into triangles/diamonds
--adaptive 11          -> 3124 polys   wheels read correctly, with hubs
```

Two things worth knowing about the budget on a car. **Quad Remesher has a floor well above the target**:
measured, `--quads 300 -> 2856 polys` while `--quads 3000 -> 5658`, i.e. roughly `polys ~ 2700 + 0.98 x
target`. The floor is feature-driven, so **asking for fewer polys than the floor gets you the floor**, not
the number. The whole measured curve:

```
target   300   400   600   800  1000  1200  2000  3000
polys   2856  2950  3134  3412  3540  3786  4700  5658      (--exact)
```

**So "3000 polys" on this car means `--quads 500` in exact mode, or `--adaptive 11`** — the number in the
flag is a request, and the only way to know the result is to measure it.

```
adaptive   2     5    10    12    20    35    50
polys    1804  2110  2814  3216  4672  8318 13390          (--adaptive)
```

### 13. A Meshy-AI asset arrives at ~23% of true size, and no stage in the pipeline fixes it

Not a bug in any stage — an input property that every stage faithfully preserves, which is why it survives
to the end looking correct. **Meshy normalises each export into a unit cube**, so a car arrives 0.9546 m
long and stays that way: stage 1 preserves the source transform, the bake is UV-space, and stage 4 exports
at `global_scale=1.0`. A retopo of a toy-sized car is a toy-sized car with better topology.

The ratio is the tell, and it is worth checking before shipping rather than after:

```
Sedan source     0.9546 x 0.3882 x 0.2915     (W/L 0.4066, H/L 0.3054)
Nissan Almera    4.1850 x 1.7050 x 1.4450     (W/L 0.4074, H/L 0.3453)
```

The **width** ratio agrees to 0.2%, which is what confirms the model's proportions are a real car's and the
4.2 m target is right. The **height** ratio is 12% short — so after scaling to length the car is 1.258 m
tall against a real 1.445 m. That flatness is in the source mesh; uniform scaling cannot fix a proportion,
and forcing it would distort the length.

`scale-prop.py` applies the correction as an explicit, recorded step (measured factor 4.417233), scaling in
world space so the asset stays where it sits. **It must not be followed by a re-bake** — uniform scale
changes vertex positions only, so the UV layout and every baked texel remain valid; the step is a pure
geometry transform and is safe to re-run. The pivot is deliberately NOT moved to the ground plane: that is
a separate decision, and doing both at once would make it impossible to tell which one changed the asset's
placement.

### 14. "Holes in the model" are almost always holes in the SOURCE, and a bigger budget never closes them

The Sedan came back with "a few holes in the dash and wheels", which reads like a remesher artifact and
invites the obvious wrong fix: raise the poly budget. Measured first, and the source was the problem:

```
source  (Meshy, 10135 tris)   boundary_edges=315   over 21 loops
retopo  (3124 polys)          boundary_edges=326   over 24 loops
```

Quad Remesher reproduces an open boundary faithfully. It does not close one, and no budget makes it — the
retopo's extra 11 edges are just the remesh re-cutting the same openings into more segments. **So the fix
belongs on the source, before remeshing**, and on the finished retopo as well, because open boundaries
survive into the shipped asset even when the remesh looks clean.

`check-mesh-holes.py` reports each loop's **size and world-space centre**, not just a count, and that is what
made the report actionable. The 8 loops of 20 edges sitting at the four wheel positions are the tyres being
**open-ended tubes**; the rest were thin slits along the front and rear valance and two small panel holes.
Measured, the wheel openings are also the likely reason the wheels came back as shards under `--exact`: an
open boundary is exactly where a uniform-quad remesher has least information about the intended surface.

`fill-mesh-holes.py` runs three strategies in order and stops when one works:

```
holes_fill         21 loops -> 3   (an n-gon per loop; right for a wheel's flat open rim)
triangle_fill       3 loops -> 3   (non-planar boundaries; closed 0 here)
result            315 boundary edges -> 16, and all 8 wheel loops closed
```

**A third strategy was tried and refuted — do not add it back.** `contextual_create` (Blender's F key) was
the natural next step, since the 3 surviving loops sit at non-manifold vertices where two shells meet and so
never form a cycle either filler accepts. Measured:

```
before contextual_create   16 boundary edges over 3 loops
after                      22 boundary edges over 2 loops     <- WORSE
```

It built one face from all 16 edges and 19 verts and left a single 21-edge boundary loop. Two of the three
loops were only 2 edges long — two edges sharing both endpoints, i.e. a doubled edge, which is not a hole
and which no face can close. Treating them as fillable geometry turned a small defect into a larger one.
**16 edges out of 15,424 (0.1%) is the honest end state**; the survivors are reported, not forced.

Applied to the retopo as well, the whole chain measures:

```
retopo from unfilled source    326 boundary edges over 24 loops
retopo from filled source       42 boundary edges over  4 loops
retopo after its own fill       12 boundary edges over  3 loops
```

The raised budget does help independently, for the reasons in finding 12 — `--adaptive 38` gives **9877
polys** against the 3124 of `--adaptive 11`, and the body panels and panel lines are visibly smoother.

### 15. Before "fixing" a hole in an interior, check that the interior exists

The same report said the holes were "in the dash". `check-mesh-holes.py` found **no boundary loop anywhere
in the cabin** — all 21 were at the wheels, the nose, the tail or the side skin. That rules out a mesh
defect from the data but is weaker than seeing it, and the two possible causes need opposite work: a dash
that is modelled-but-open needs filling, a dash that was never modelled needs modelling.

`render-interior-view.py` settles it, and it needed two cameras because the Sedan's length runs along X with
no marker for which end is the front. Rendered from the driver's position looking forward, you see **straight
through to the car's own front end** — headlights, grille, bumper, number plate — with no dashboard, no
steering wheel and no seats. The cabin-region vertex count agrees: **64 of 5311 source vertices (1.21%)** are
inside the cabin box, which is the inside of the shell and nothing more.

**The Sedan is an exterior-only model.** There was never a dashboard; looking through the windscreen shows
the world behind the car. That is not a hole and cannot be filled — it is missing geometry, and the fix is to
model an interior, which is a different job with a different cost.

---

## The weapon run — a hard-surface prop through the same pipeline

**Source is the MASTER blend, not the project FBX.** `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend` holds the raw models at
**1.91 m**, while `Assets/01_Game/05_Combat/Weapons/Melee/<W>/Model/*.fbx` are normalised by
`ExportWeaponsToInbox.py` to true metres — and they are not uniformly scaled copies either (`Fire_Axe` is
0.7733 x 0.1395 x 1.9107 in the master against 0.2913 x 0.0365 x 0.7500 in the FBX, so the thickness ratio
alone differs by 3.8x). Retopoing the FBX and appending it would put a differently-proportioned,
2.5x-smaller axe beside the original. The master is also self-contained: **all 77 images are packed**, so
nothing needs relinking, unlike the FBX whose textures import unloaded at 0x0.

**Pipeline:** `extract-weapon-source.py` pulls one object into a ~10 MB working file, then stages 1-4 run
unchanged, then `assemble-retopo-melee.py` appends the results back as a `Retopo_Melee` collection.
Driver: `run_weapon_retopo.ps1`. **All seven** at 500 quads, `--symmetry none`, baked at 1024 with five
channels.

**The set is the master's `Melee` collection, not `Assets/01_Game/05_Combat/Weapons/Melee/`.** Those two do
not agree: the master holds **seven** objects, and `Hunting_Knife` and `Kitchen_Knife` have no matching
folder under `Assets`, so reading the set off the project tree silently loses two of them. Read it off the
blend.

| weapon | source tris | retopo | quads | atlas coverage | pad reach needed |
|---|---|---|---|---|---|
| Fire_Axe | 3080 | **547 polys** | 547 | 24.5% | 334 |
| Frying_Pan | 3134 | **409 polys** | 409 | 58.3% | 273 |
| Katana | 3053 | **616 polys** | 616 | 25.1% | — |
| Pool_Cue | 3338 | **497 polys** | 497 | **5.8%** | **924** |
| Sledge_Hammer | 3048 | **483 polys** | 483 | 49.4% | — |
| Hunting_Knife | 6156 | **540 polys** | 528 | 25.7% | — |
| Kitchen_Knife | 5486 | **594 polys** | 594 | 28.1% | — |
| Sledge_Hammer | 3048 | **483 polys** | 483 | 49.4% | — |

Result: `Retopo_Melee` in the master with five objects — `Fire_Axe_Retopo`, `Frying_Pan_Retopo`,
`Katana_Retopo`, `Pool_Cue_Retopo`, `Sledge_Hammer_Retopo` — each with 4 packed 1024 bakes, adding **0.8 MB**
to a 164.9 MB file. Backup written to `Weapons.backup-pre-retopo-melee.blend`.

**Why append rather than delete-and-replace in the extractor.** The first version opened the master and
deleted the other 17 objects. The file it produced contained an object that **could not be selected** —
`select_set(True)` returned without raising, `select_get()` stayed False, `selected_objects` stayed empty —
in a file where the same calls on a fresh object work. That is what made stage 1 fail (finding 8).
Appending into an empty scene never removes an object, so the state is unreachable. Verified:
`EXTRACT selectable=True selected=1`.

**Weapons differ from characters in five ways:**

- **`--symmetry none`.** The default is `X`; an axe has a blade on one side and a katana an edge on one side.
- **The pad reach must be a cap, not a budget.** `pad_baked_textures.py` uses
  `max(requested, needed)`, so a generous `--reach` cannot under-fill — it only stops the stage refusing.
  512 is enough for a character (the Nurse needed 405) and **not** for a weapon: `Pool_Cue` covers 5.8% of
  its atlas and needed **924**, and the stage refused, costing the batch. The driver now passes 1600.
- **A fully black emission map is normal, not an error.** `Frying_Pan` and `Kitchen_Knife` do not glow, so
  their emission bake has **no islands** and the flood fill has nothing to grow from. That used to abort the
  whole stage for one channel on an asset whose other three were fine. Empty channels are now skipped with
  `NO ISLANDS (fully empty) - nothing to pad`, and the export reports them as `missing` — which reads like a
  failure and is not.
- **Metallic must be zeroed for the albedo pass, and baked as its own channel** (finding 9).
- **`roughness` and `metallic` bake too.** The master's materials wire `Roughness` and `Metallic` through
  `SEPARATE_COLOR` nodes, so weapons get **five** channels where the FBX-sourced axe got three.

### The metallic channel, and why it needed an escape hatch

Blender has no `METALLIC` bake type, and `DIFFUSE` cannot stand in for one — its `COLOR` pass returns
`base * (1 - metallic)`, the complement of what is wanted, which is the same identity that made the albedo
pass bake dark (finding 9). `EMIT` reads the emission input alone and passes it through untouched, so
`qr_bake_textures.py` **reroutes the source's `Metallic` into its `Emission Color` for that one bake** and
restores the original emission link afterwards. The channel is declared as a fifth field on the `CHANNELS`
tuple:

```python
# label, bake type, socket read from the source, colorspace, socket to reroute through
("metallic", "EMIT", "Metallic", "Non-Color", "Emission Color"),
```

`CHANNELS` order matters: `emission` bakes **before** `metallic`, so the emission map is already captured
when its link is temporarily stolen. The rebuild then wires the result into `Metallic`, overriding the
`Metallic = 0.0` default — without that branch the bake would produce a perfectly good metallic map and then
not use it, and the only symptom would be a metal asset that looks like painted plastic.

Verified end to end. Every `*_Retopo` object reports all five sockets wired:

```
Fire_Axe_Retopo     verts=547 polys=547 quads=547 src=3080  wired=Base Color,Roughness,Normal,Emission Color,Metallic
Katana_Retopo       verts=620 polys=616 quads=616 src=3053  wired=Base Color,Roughness,Normal,Emission Color,Metallic
...
```

and the rendered Katana blade reads as polished steel rather than painted plastic —
`artifacts/melee-retopo-check/metallic/katana-metallic.png`.

**The append drags in orphans.** `dst.images = list(src.images)` brings the whole final blend, including the
dense source's four 2048 atlases beside the five 1024 bakes. Only the bakes are sampled by the retopo
material. Measured: 20 unreferenced 2048 atlases and **+38 MB** (164.9 → 203.1 MB). Dropping every image the
appended material does not sample brings it to **+5.7 MB** for all seven. The same "what the material
samples is what it needs" rule as the pad and export stages.

### DESTINATION FILES, and a removal that must be scoped to one collection

The retopo set goes into **two** masters, and they use different conventions:

| file | collection | naming | contents |
|---|---|---|---|
| `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend` | `Retopo_Melee` | `<Name>_Retopo` | weapons only |
| `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend` | `Retopo_Melee` (beside `Retopo`) | `<Name>_Retopo` | adds to a file whose `Retopo` holds **11 characters** as `<Name>_Retopo` mesh + `<Name>_RetopoRig` armature |

`Master_with_UMA` is the one to be careful with. It is a 389 MB hand-organised master whose `Retopo`
collection contains `Nurse_Retopo`, `Soldier_Retopo`, `Patient_Retopo` and eight more — and
`assemble-retopo-melee.py`'s idempotence step **used to remove every object in the file whose name ends in
`_Retopo`**. That is harmless in `Weapons.blend`, where the only such objects are the ones the script made,
and catastrophic here: re-running would have deleted all eleven characters and their rigs, and reported
success.

Removal is now scoped to **the objects inside the collection this script owns**, and the follow-up purge
only touches images, materials and meshes that our own removal orphaned — collected by name first, because
`bpy.data.images.remove()` invalidates the datablocks still in the list
(`ReferenceError: StructRNA of type Image has been removed`). Verified after the append: `Retopo` still
holds 22 objects — 11 meshes, 11 armatures — across all eleven characters.

**Both files take the same seven objects and the same five channels.** `Master_with_UMA`'s `Melee` objects
are byte-identical to `Weapons.blend`'s (Fire_Axe 1540/3080 at 0.773 x 0.139 x 1.911, and so on), so the
retopo set lines up with its originals exactly.

```
Weapons.blend           164.9 -> 170.6 MB   Retopo_Melee: 7 objects, 35 packed images
Master_with_UMA.blend   389.0 -> 405.0 MB   Retopo_Melee: 7 objects; Retopo untouched at 22
```

## The car pipeline — decimation, not retopology

**Cars do not belong in the retopo pipeline, and the Sedan is the measurement that proves it.** That
pipeline's stage 1 is Quad Remesher, a curvature-following field remesher. It rebuilt a zombie beautifully
because a torso is an organic form where a uniform quad flow is exactly right. A car is the opposite kind of
object: its read comes from long straight creases and precise radii, and a curvature field has no concept of
a crease. Measured on the Sedan:

```
source                        10135 tris (already inside the 3k-8k static-prop band, with a usable 0-1 UV)
retopo at --quads 3000         6150 tris   wheels SHATTERED into loose triangles and diamonds
retopo at --adaptive 11        6150 tris   wheels recovered, body softened
retopo at --adaptive 38       12000 tris   finally smooth
```

The first pass removed detail and the last put it back. Nothing in that sequence fixed the two things
actually wrong with the car - it was **23% of true size** and had **315 open boundary edges** - and both are
fixed in one pass each by `scale-prop.py` and `fill-mesh-holes.py`.

So `run_car_pipeline.ps1` never remeshes. Five stages:

```
0. extract    pull the car out of the master .blend
1. fill       close the generator's open boundaries
2. scale      Meshy unit-cube exports arrive at ~23% of true size
3. split      body + four wheels, from connected components
4. decimate   planar dissolve for the flats (free), then collapse for the curves
5. export     one FBX with all five objects, textures written beside it
```

**Order matters once:** scale runs BEFORE the split, because `scale-prop.py` takes a single object.

### Measured result

```
Sedan   10408 -> 3997 tris (38.4%)   body 7805 -> 2798, wheels 676/690/614/623 -> 300 each
        bbox drift under 0.55% on every axis
        5 objects in the FBX, re-imported at 4.19 x 1.70 x 1.28 m with the correct axes
```

**Planar dissolve first, collapse second, and the order is the whole point.** A dissolve merges coplanar
regions into large n-gons, which is the only reduction that is genuinely free - dissolving a flat panel
changes the silhouette by nothing. Collapse then handles what is left, and only what is left. Collapse
alone spends its budget evenly, rounding off the crisp panel edges while leaving flat door skins at full
density; dissolve alone barely moves the number on a smooth body.

`delimit={'UV','NORMAL','MATERIAL','SHARP'}` is **not optional**. A dissolve across a UV seam merges two
islands into one face, which can only carry one set of UVs, so the texture breaks along that seam. It costs
reduction - on the Sedan the dissolve pass only moved 7805 -> 7419, most of the win came from collapse - and
the alternative is a broken texture.

**Collapse preserves the UVs**, so the car keeps the texture it already had and nothing is re-baked. That is
the standard LOD approach and it is why this pipeline is fast.

### Splitting the wheels: the axle trap

Wheels are found by classifying **connected components**, not by cutting a cylinder around each axle. A
geometric cut slices whatever else lies inside the cylinder - arch liner, brake lines - and on a fused mesh
it cuts a clean circle out of the fender. The Sedan has 53 components with the four tyres, four hubs and two
axle assemblies each cleanly separate, which is the common shape for an AI-generated car.

Two traps, both measured:

- **The axle assemblies sit 7 mm from a tyre's centre in the wheel plane**, because they run across the car.
  Any proximity test therefore swallows both axles into the wheels, and the car falls apart the moment a
  wheel turns. The gate that excludes them is the part's extent **along the axle axis**: a wheel is thin
  along its axle, an axle assembly spans the vehicle.
- **The highest "disc score" belongs to the HUB, not the tyre** (0.86 against 0.66) because a hub is thinner
  and rounder. Taking both centre and radius from the winner gave a radius of 0.024 against the tyre's
  0.065 - less than half - and it still looked like it worked, because hub and tyre are concentric. Centre
  comes from the disc score; **radius comes from the most-tessellated part in the quadrant**, which
  separates tyre from hub by 7x (544-556 tris against 66-74).

**Front/rear is a heuristic and is logged as one.** Front wheels are the steered ones, so a swapped pair
breaks steering and fails silently. The test is overhang - a car's front axle sits closer to its nose than
its rear axle sits to its tail (measured 0.173 against 0.197 on the Sedan, so the front is the -X end,
confirmed independently by rendering the cabin). It is not universal, so the resolved answer and its numbers
are printed and `--front-sign` overrides it.

### A spanning part must be CUT, not kept or discarded — and every count will still look right

The third and worst trap, because **it survived every measurement and was only visible by rendering one
object on its own.** The Sedan's axle assembly is ONE connected component running the full 1.5 m width, and
its two ENDS are the hub and spoke assemblies. A gate that excluded anything wider than a quarter of the
vehicle therefore put the **rims on the body**, and the split produced four **bare tyres with a hole
straight through each one** while the car kept its spokes.

Nothing in the numbers said so. Every check passed:

```
4 of 4 wheels found        each with a consistent, plausible radius
690 tris per wheel         tyre 556 + hub 72 + bracket
axles correctly on body    the gate did exactly what it was written to do
```

The counts never asked **what** was in the wheel. `--only Sedan_Wheel_FL` on the renderer did, instantly.
**When a split's output is meant to be a recognisable object, render that object alone** - a per-part
triangle count cannot distinguish a complete wheel from a tyre with the middle missing.

The fix is a geometric cut of spanning parts. Two details, each of which produced a visibly wrong result on
its own:

- **The along-axle window is what separates hub from beam.** Cutting on perpendicular distance alone takes
  the ENTIRE axle, because the beam's cross-section is small and sits right on the axle line. The window is
  sized from the tyre's own width - a hub and its spokes sit inside the tyre, a beam runs past it.
- **The cut radius is the TYRE radius, not the capture radius.** `capture` is deliberately 15% larger so
  loose parts near a wheel are picked up whole; reusing it to cut reaches past the tyre's silhouette and
  drags slices of beam out with the wheel. Measured: a correct tyre and rim wearing four flat shards of beam
  past the tread, wheel 0.65 m tall against the tyre's 0.55.
- **Every vertex of a face must be inside, not the centroid.** The axle is chunky, so its faces are large,
  and a big triangle whose middle lands inside the wheel while its corners are outside passes a centroid
  test. Measured after switching to a per-vertex test: the wheel's bounding box closed from
  0.5715 x 0.2707 x **0.6509** to 0.5715 x 0.2492 x **0.5521**, matching the tyre's own 0.5529 exactly. A
  ragged seam inside the wheel arch is invisible; a protruding shard is not.

### The LOD chain, and the part count that sets its floor

The tiers are derived from **one** source, never generated separately. Two separately generated models are
two different vehicles - different rack detail, different panels, different texture - and the distance at
which the swap happens shows it. Decimating one source gives identical geometry at every tier, which is what
makes a transition invisible, and the "hero" costs nothing extra because the generator's output is already
10k-30k.

```
Black_Jeep   LOD0  30302 -> 9992 tris   5 objects (wheels separate, own pivots)
             LOD1  30302 -> 3995 tris   1 object  (joined)
             LOD2  30302 -> 2208 tris   1 object  (joined)
```

**Below LOD0 the wheels are joined back into the body.** Five objects is five draw calls, and fifty cars is
250 - which in a game with RTS squad mechanics bites long before triangle count does. The split exists so a
wheel can rotate and so the cut is clean; neither matters at 40 m.

**The wheel budget scales with the tier** (`-WheelShare`, default 7% each). A fixed count is wrong at both
ends: at a hero budget the wheels are the most eye-catching part of a vehicle, and at a background budget
they would be most of the car. **200 per wheel is a hard floor**: measured at an 80-tri target the Jeep's
wheels came back with **19%, 25%, 29% and 37% bounding-box drift** - shredded, not simplified - while every
log line still read `collapse ... tris`. A wheel is the only true circle on a car, so it breaks first, and
`decimate-car.py` now warns above 10% drift on any object.

**A tier's budget is a request; the achieved count is what ships.** Measured, the Black_Jeep's body asked for
681 triangles at ratio 0.029 and produced **1413**. That is not the ratio being ignored - it is the mesh's
**349 disconnected parts**. Blender's collapse cannot merge across separate shells, so each part needs a
minimum triangle count and the total is pinned by the part count, not by the budget. Symmetry was tested and
is not the cause (1355 without it against 1413 with).

**And the part count has to come down with the budget, or the parts become shards.** Collapse reduces every
part *proportionally*, so N parts sharing B triangles get B/N each however large they started. At 349 parts
the Jeep's far tier came back as loose shards and floating triangles - not a simplified vehicle, a wreck -
and the bounding-box drift was under 1%, so nothing in the numbers said so. `--max-parts` now keeps only the
largest N components, with N derived from the **body's** budget (not the tier's, which would count the
wheels four times over) at a measured **~40 faces per surviving part**. In two steps: `Black_Jeep_Body`
24051 tris and 349 parts -> 20 parts and 898 tris, which renders as a recognisable Jeep.

**THE ALLOCATION MATTERS MORE THAN EITHER.** The first attempt at a 1000-tri tier still produced a wreck,
and the reason was not the part cap: a car must pay for four wheels before the body gets anything, so at a
1000 budget the 200-per-wheel floor consumed 800 and left the body **200**, which Blender floored at 552 -
below the threshold where the body is still a vehicle. Rendering the body alone at three budgets bracketed
it:

```
398 tris   shredded
898 tris   reads as a Jeep
1698 tris  reads well
```

So the far tier defaults to **2000**, and the runner now says so out loud when a tier leaves the body less
than one wheel's budget, because the failure is a shredded mesh rather than an error and the achieved
triangle count still looks like success. **The floor for a vehicle like this is the body's floor plus four
wheels' floor**, not a number that can be split arbitrarily.

### A PowerShell trap that does not look like one

Building an optional argument list the obvious way silently sends the flag one character at a time:

```powershell
$joinArg = if ($join) { @("--join") } else { @() }   # a single-element array UNROLLS to a string
& $blender ... @joinArg                               # splats "-", "-", "j", "o", "i", "n"
# -> export-car-fbx: error: unrecognized arguments: - - j o i n
```

The error names the Python argument parser, so it reads as a bug in the exporter. Build the array and append
instead - `+=` keeps it an array.

### A motorcycle is not a car with two wheels missing

`split-car-wheels.py` now takes `--layout auto|car|bike`, and `auto` is the default because **the two layouts
use opposite tests**. A car's wheels are the only low geometry far from the centreline; a bike's are *on* it.
Measured on the Harley, its two wheels are 0.25 m discs at |y| = 0.002 and 0.052 - both inside the car
layout's outboard threshold - so the car route reports **zero** candidates on a mesh whose wheels are clean
and perfectly separate.

**Four groups is not evidence of four wheels, and accepting it was worse than failing.** On the Harley the car
layout produced four plausible-looking "wheels" from panniers and fork legs, at y = +-0.27, with radii of
0.178 and 0.096. The layout is now only accepted if the **tyre radii agree** (within 25%), which is the check
that rejects it: no vehicle has front wheels nearly twice the size of its rear ones.

**And the tyre picker needed both tests, not either.** Three designs were measured:

```
most triangles only    picked a 538-tri BLOB with a Y extent of 0.18 over the real 518-tri wheel beside it
                       (Y extent 0.057). A fork or pannier mass, not a wheel.
disc score only        picked an 8-TRIANGLE scrap in two of the Black_Jeep's four quadrants, putting two
                       wheel centres at |y| = 0.42 instead of 0.73.
disc-like, then        satisfies every case measured: the Sedan's tyre over its hub (higher score, far
largest                fewer triangles), the Jeep's tyre over its scrap, and the Harley's true wheels
                       (0.746) over the blobs (0.391).
```

Two smaller things the bike exposed, both the same shape as earlier failures: the runner **hardcoded "4
wheels"** and threw away a split the bike layout had already resolved, and the success line in the layout
check named a variable that only exists in the car branch, so the first motorcycle raised
`UnboundLocalError` *after* a clean split.

### A failed stage that leaves its previous output in place reads as success

The extract stage's only test was "does `<car>_source.blend` exist", and a failed run leaves the *previous*
run's file exactly where it was - so the check passed and every later stage worked on stale geometry.
Measured: a `SyntaxError` introduced into `extract-weapon-source.py` by a blanket path replacement made the
extract fail on **every** vehicle, and two of them still reported success off files written a day earlier.
The stage now deletes its target first, which is what makes "the output exists" mean "this run produced it".

**The `SyntaxError` itself is worth knowing about.** Replacing `D:\Downloads` with
`C:\Users\...\Blender_Game_Assets` across the repo put `\U` inside Python module docstrings, and `\U` starts
an 8-hex-digit unicode escape - so seven scripts that had been fine for months became hard syntax errors. The
old path only ever produced a `SyntaxWarning`. The fix is to raw-string the docstring (`r"""`), and any
future path rewrite should be followed by a compile check of every `.py` it touched.

---

## Running it yourself

There is no weapon entry point in `run_retopo_pipeline.ps1` yet — stage 3 is
character-only — so the four stages are run individually:

```powershell
$b = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"

# 0. source .blend with the real textures wired (the FBX alone bakes black)
& $b --background --factory-startup --python scripts\blender\prepare-weapon-source.py -- `
    --fbx <Model>\Fire_Axe.fbx --texdir <Material dir> --output artifacts\pipeline\Fire_Axe_source.blend --object Axe

# 1. retopo - GUI host required, symmetry none
#    (Start-Process, not &, because Quad Remesher needs a live GUI)
& $b --factory-startup --python scripts\blender\quad_remesh_gui_cli.py -- `
    --input artifacts\pipeline\Fire_Axe_source.blend --object Axe `
    --output artifacts\pipeline\Fire_Axe_500.blend --quads 500 --exact --symmetry none --keep-source

# 2 / 2b / 4
& $b --background --factory-startup --python scripts\blender\qr_bake_textures.py -- `
    artifacts\pipeline\Fire_Axe_500.blend Axe Axe_source artifacts\pipeline 1024 16
& $b --background --factory-startup --python scripts\blender\pad_baked_textures.py -- `
    --mesh artifacts\pipeline\Axe_baked.blend --output artifacts\pipeline\Axe_padded.blend --object Axe --reach 512
& $b --background --factory-startup --python scripts\blender\rig_with_padded.py -- `
    --rigged artifacts\pipeline\Axe_padded.blend --padded artifacts\pipeline\padded_textures `
    --output artifacts\pipeline\Axe_final.blend --fbx artifacts\export\Fire_Axe_Retopo.fbx `
    --textures artifacts\export\textures --object Axe
```

Compare the result with `render-retopo-compare.py`, which renders source and retopo from an identical camera
in both textured and clay passes — the clay pass being the one that shows what the topology actually did.

---

## The ARP route — the elbow bug, and the exporter that makes it Unity-ready

**Status: working.** `scripts\blender\arp_rig_from_skeleton.py` fixes the arm chain, then
`scripts\blender\arp_export_unity.py` runs ARP's **own** exporter and self-verifies the result. Together
they produce a **52-bone Unity-Humanoid-ready FBX** with 22/22 slots resolved, 0 unweighted and 0 broken
parent links.

### 1. The elbow marker was seeded 0.33 m off the arm

`arp_rig_remeshed.py` seeded ARP's markers from silhouette geometry. Every marker it produced was correct
**except the elbow**, and that one marker rebuilt the whole arm:

```
shoulder   (0.6317, 0.0530,  0.5180)   correct
hand       (0.8320, 0.0288,  0.5096)   correct
knee       (0.0897, 0.0697, -0.4996)   correct
foot       (0.2049,-0.0252, -0.8778)   correct
elbow      (0.7318, 0.0000,  0.1864)   WRONG - 0.3303 m off the arm axis (dz = 0.3274)
```

The elbow came from a **vertical band** at 60% of height (`abs(p[H] - elbow_h) < 0.05h`) filtered to
`abs(p[W] - hand_x) < 0.18h`. This character is in T-pose, so its arms are horizontal at Z 0.51; the band
at Z 0.19 holds 15 vertices spanning x −0.166..0.164 — the torso — so the X filter matched **nothing** and
the fallback placed the elbow at the band's *height* with the hand's X. Measured against the mesh: **0
vertices within 0.09** of that point, versus **24** within 0.09 of the correct one.

ARP then built a forearm running from Z 0.34 down to Z 0.17 — about 0.35 m below the shoulder and hand —
and the bind left **62 wrist vertices displaced by up to 0.150 m (7.9% of body height) at rest**, before
any animation played.

**The fix.** The elbow is not measurable from a T-posed silhouette — it is the **midpoint of the
shoulder-to-hand segment**, so it is computed from the two markers that *are* reliable, then snapped to
the nearest vertex inside the **mid-arm window (t 0.30..0.70)**. That window is load-bearing: an
unqualified "nearest vertex to the axis" search selects a vertex at `t=1.00` — the *hand* — because that
is where the surface sits closest to the axis. The script refuses to rig when the elbow is more than
0.06 m off the arm axis.

Result: **rest deviation 0.149914 → 0.000003 m**, forearm at arm height (`delta 0.0419`), side balance
1.01, limbs separated.

```
before   arm.l      head (0.6814, 0.0626, 0.3446)  tail (0.7312, 0.0624, 0.1711)   <- 0.35 m low
after    shoulder.l head (0.0403, 0.0178, 1.3796)  tail (0.1357, 0.0152, 1.3798)   <- on the arm
         arm.l      head (0.1357, 0.0152, 1.3798)  tail (0.3547, 0.0393, 1.2945)
         forearm.l  head (0.3547, 0.0393, 1.2945)  tail (0.5738, 0.0148, 1.2107)
         hand.l     head (0.5738, 0.0148, 1.2107)  tail (0.6313, 0.0151, 1.2110)
```

### 2. Do NOT export the ARP rig with Blender's FBX exporter

**Use ARP's own exporter.** Blender's `export_scene.fbx` writes the control rig as-is, and that rig
**cannot** be a Unity Humanoid Avatar — two measured blockers:

1. **`hand.l` / `hand.r` carry ZERO weight.** The wrist weights sit on `forearm_twist.l/r` (mass 10.44),
   so Unity's LeftHand/RightHand slots would drive nothing.
2. **The arm hierarchy does not resolve.** The arm deforms through `arm_stretch.l`/`forearm_stretch.l`,
   whose parent is `c_traj`, not `shoulder.l`; `forearm_stretch.l` has **no child at all**; and `hand.l`'s
   parent is `forearm.l`, a *control* bone. There is no shoulder → upper arm → lower arm → hand chain.

ARP's `arp_export_rig_type = 'HUMANOID'` ("simple bones hierarchy to ensure animation retargetting")
builds a separate simplified skeleton and rebakes the control rig onto it, and `arp_export_twist = False`
moves the twist weights onto the main bones. Both fix the above. Measured, on the same mesh:

| | control rig (Blender export) | `HUMANOID` (ARP export) |
|---|---|---|
| bones | 344 | **52** |
| `hand.l` weight mass | **0.00** | **10.45** |
| `hand.l` parent | `forearm.l` (control) | `forearm_stretch.l` (deform) |
| `arm_stretch.l` parent | `c_traj` | `shoulder.l` |
| Humanoid slots resolved | **0/21** | **22/22** |
| unweighted slots | 2 | **0** |
| weighted verts | 1111/1111 | 1111/1111 |

**Call the panel operator, not `arp.export`.** `bpy.ops.arp.export` is a plain `Operator` with **no**
properties — calling it with `filepath=` raises *"keyword filepath unrecognized"*. The real entry point is
`bpy.ops.arp.arp_export_fbx_panel(filepath=..., quick_export=True)`; it subclasses `ExportHelper` and
forwards `execute()` to `ARP_OT_export`, and `quick_export=True` makes `invoke()` run immediately instead
of opening the file-select dialog (`auto_rig_ge.py:11174-11177`). It also restores `scene.arp_ge_fp` into
`self.filepath`, so a stale path saved in the `.blend` silently redirects the export — set it explicitly.

**All the export settings live on `scene`, not the operator** (`auto_rig_ge.py:11927+`). The ones that
matter here: `arp_export_rig_type='HUMANOID'`, `arp_engine_type='UNITY'`, `arp_export_twist=False`,
`arp_units_x100=False` (1 unit = 1 m; x100 is for Unreal retargeting), `arp_bake_anim=False` (the skeleton
alone drives the Avatar — Unity retargets through it).

**ARP keeps its own bone names** (`root.x`, `spine_01.x`, `arm_stretch.l`, …) rather than renaming to
Unity's. That is fine: Unity's Humanoid importer auto-detects from the hierarchy and offers a manual
mapping, so what matters is a clean chain with every slot weighted — not the names. A verification script
that looks for `Hips` / `LeftUpperArm` reports **0/21 on a rig that is correct**; map ARP's names instead.

**Leave `arp_export_bake_axis_convert` ON.** Swept all eight combinations of
`bake_axis_convert` × `arp_units_x100` × `{FBX_SCALE_NONE, FBX_SCALE_ALL}` with
`arp-axis-matrix-test.py`, then judged each output with `fbx-upright-check.py`:

| `bake_axis_convert` | declared `UpAxis` | node transforms | `fbx-upright-check` verdict |
|---|---|---|---|
| **True** | 2 (Z) | mesh node rotation 0 | **upright, Z-up, 1.90 m** |
| False | 1 (Y) | `MODEL Nurse Lcl Rotation = -90`, `root Lcl Scaling = 100` | **upside down** |

Both are dimensionally correct — the axis-bake-off variant compensates with a 100× node scale against
`UnitScaleFactor=1.0`, so do not read the unit factor alone as the scale being wrong. `arp_units_x100` and
the `FBX_SCALE_*` option changed nothing measurable in either branch. Note the ARP export measures **1.90 m**
against the Data Transfer rig's **1.70 m** on the same mesh, so if ARP is ever used the armature scale needs
checking before anything is attached to it.

### 3. Traps found while diagnosing this

- **The deform bones are not the driver bones.** ARP wires `root.x <- c_root.x`, `spine_02.x <-
  c_spine_02.x` with `COPY_TRANSFORMS`, so assigning a rotation to a *deform* bone is silently discarded.
  Measured: posing `root.x` moves **0** vertices, posing `c_root.x` moves **756**. A probe that poses
  `LeftArm`/`LeftUpLeg` therefore reports a working rig as broken. To test skinning, mute the constraints
  on the deform bone itself.
- **Limbs are IK by default**, so `c_thigh_fk.l`, `c_leg_fk.l`, `c_arm_fk.l` and `c_forearm_fk.l` are all
  inactive and move nothing — that is not a broken rig.
- **A "rest deviation" measurement is easy to fake.** Disabling the armature modifier and evaluating in
  the same breath reads the *previous* depsgraph state, which made the modifier look innocent of a
  0.150 m offset it was causing. One modifier was on the object, so "all modifiers off" and "armature
  only" had to differ — they did not, and that contradiction was the tell.
- **`addon_utils.enable('auto_rig_pro')` reports failure on a healthy install.** It logs
  `Add-on not loaded: "auto_rig_pro", cause: No module named 'auto_rig_pro'` (the extension is packaged as
  `bl_ext.user_default.auto_rig_pro`) and Blender also logs `Extensions: writing cache failed (Permission
  denied ... extensions\.cache\compat.dat)` under a sandboxed profile — yet `arp.export` and
  `scene.arp_export_rig_type` are both present. **Verify the add-on by capability, not by the registry**;
  treating that return value as fatal aborts a working export.
- **A skeleton-based marker fit is wrong for this mesh.** Fitting `Nurse_Zombie.fbx`'s 24-bone skeleton
  onto the retopo mesh gives scale 1.1179 (verified correct against the hand, knee and foot Z) but an
  anchor ~0.15 m high, because the two assets do not share consistent proportions — landmark-implied
  scales disagree (hand 1.1345, knee 0.9446, foot 0.6342). **No single scale+offset maps one onto the
  other**, so that route cannot place the hip or root. Geometry-derived markers are the right instrument
  here; only the elbow needed replacing.

### Which rig ships?

**The Data Transfer rig (stage 3).** Both routes produce a valid Unity Humanoid with the padded textures
applied, but the deciding constraint is that **zombies must not have finger bones**, and that removes ARP's
only advantage.

| | Data Transfer (stage 3) | ARP (`HUMANOID` export) |
|---|---|---|
| bones | 24, named in the original rig's convention | 52, ARP's names |
| finger bones | **none** | **64** |
| `ExtractedClips` finger muscles | discarded | **drive the fingers** |
| side balance | 0.94 | 1.009 |
| rest deviation | 0.000000 | 0.000005 |
| Unity importer config | none needed | one-time bone mapping |
| **Unity `Avatar.isValid` / `isHuman`** | **true / true** | not measured |
| **Unity bone mapping** | **22/22, 0 required unmapped** | not measured (Blender-side mapping only) |

The ARP rig is still the better *animation* target — the 625 Humanoid `ExtractedClips` carry 40 finger-muscle
curves each, and only the ARP rig has fingers for them to drive — so it is worth keeping for a character that
*should* have hands. For this project's zombies it is the wrong trade: 64 extra bones per character to carry
animation no zombie clip should be playing.

**Proven in the Editor, not just Blender-side.** `AgentScripts/CheckHumanoidRetopo.cs` sets the importer to
Humanoid and reports what Unity made of it. On the shipped `Nurse_Retopo.fbx`:

```
animationType=Human  avatarSetup=CreateFromThisModel
avatar 'Nurse_RetopoAvatar'  isValid=True  isHuman=True
human bones mapped: 22   skeleton entries: 27   required bones=15  unmapped required=0
```

The mapping is worth reading, because the rig's bone names are the **original** rig's, not Unity's:
`Hips<-Hips`, `LeftUpperLeg<-LeftUpLeg`, `LeftLowerLeg<-LeftLeg`, `LeftUpperArm<-LeftArm`,
`LeftLowerArm<-LeftForeArm`, `Spine<-Spine02`, `Chest<-Spine01`, `UpperChest<-Spine`. Unity auto-detected
all of it; nothing was mapped by hand.

The retopo FBX also carries the **same 27 transforms in the same order** as `Nurse_Zombie.fbx` — identical
bone names, identical `rootBone=Hips`, identical 24-bone skin. That is what makes it a drop-in replacement
rather than a re-rig: only the mesh changed, so nothing that references a bone path needs re-pointing.

**And the weights deform correctly, measured under the real clips.** `AgentScripts/AnimDeformCheck.cs`
samples all 17 clips of `Zombie_Default.controller` onto the rig in a preview scene and compares every
triangle edge against its rest length. The headline is the **median**, not the maximum:

| | result across all 17 clips |
|---|---|
| median edge length (p50) | **1.000 – 1.004** — unchanged |
| p99 | 1.32 – 2.02 |
| edges over 3x | **0.000% – 0.190%** (at most 12 of 6306) |
| verdict | **OK on every clip** |

**Do not read the max as the verdict.** The peak stretch reaches 11.1x on `Zombie_Spawn`, and an earlier
version of this script reported `FAIL` on all 17 clips because of it. Two traps produced that false alarm,
and both are worth keeping in mind for any future deformation metric here:

- **A ratio is meaningless on a hairline edge.** Every "worst edge" had a rest length around 0.22–0.28 mm,
  where a 1 mm nudge reads as 6x. The script now ignores edges under 2 mm — 288 of 6594.
- **The floor has to be in WORLD space.** `BakeMesh` returns vertices in the *SkinnedMeshRenderer's* local
  space, and this rig's armature imports at object scale **100**, so a 2 mm local floor rejected **every**
  edge and the run reported `maxStretch=0.000x` on all 17 clips — which reads as "no stretch" but actually
  means "nothing was measured". Multiply by `localToWorldMatrix` first.

A bad bind does not look like one big number. It looks like the **median leaving 1.00** and a large
*fraction* of edges over the limit — the 122x case in finding 1 moved vertices by metres and would have
shown both. The worst offenders here are consistently the same two edges (`#2563` at 28 mm, `#2992` at
22 mm), spanning a joint on a 1000-quad mesh; that is a coarse mesh doing what a coarse mesh does.

**The shipping prefab cannot be used as a control.** `Zombie_Nurse.prefab` measures `maxStretch=1.000x` and
**no movement at all** under every clip — so it does not animate through `AnimationMode`. Its mesh comes
from `Nurse_Zombie.fbx` while its avatar comes from a third-party asset, and that pairing does not sample.
Worth knowing before treating it as ground truth for deformation.

**One piece of stale state to watch.** `Nurse_Retopo.fbx.meta` pins the Humanoid skeleton with a root entry
named `Nurse_Retopo(Clone)`, which does not match the actual root `Nurse_Retopo`. Unity tolerates it and the
avatar is valid, but the mapping is **persisted in the `.meta`**, so it survives an FBX overwrite. Swapping
in a genuinely different rig (the 52-bone ARP one, say) would leave that pinned mapping stale rather than
regenerating it — clear the `.meta`'s humanoid block, or the asset, when the rig changes shape.


---

## Stage 1 — retopologise

```powershell
& $blender --factory-startup --python scripts\blender\quad_remesh_gui_cli.py -- `
    --input C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend --object Nurse `
    --output artifacts\pipeline\Nurse_1000.blend `
    --quads 1000 --exact --symmetry X --keep-source
```

- `--exact` matters: `--quads` is a **soft hint** without it. Measured at `--quads 5000`: default 12,480
  polys, `--exact` 5,176, `--adaptive 0` 4,604, `--adaptive 100` 36,788.
- `--keep-source` sets `hide_render=True` on the source. Un-hide the subject before rendering anything.
- The engine needs a **live GUI host**; `--background` alone gives `ERR:FERRCNT3` and `progress.txt = -1`.
  This script is one of the few that must launch Blender **with a GUI**.
- Output has **no UV layer**. That is expected — stage 2 creates it.

## Stage 2 — UV + bake

```powershell
& $blender --background --factory-startup --python scripts\blender\qr_bake_textures.py -- `
    artifacts\pipeline\Nurse_1000.blend Nurse Nurse_source artifacts\pipeline 2048 16
```

Bakes `basecolor` (DIFFUSE + `pass_filter={'COLOR'}`), `roughness`, `normal`, `emission`, then rebuilds the
material and packs the images. Produces `Nurse_baked.blend`.

- **Projection does not work here.** The source atlas has **793 UV islands** (largest 7.0%; 241 islands for
  90%), so `qr_uv_project.py` cannot map it — bake instead.
- `BLENDER_EEVEE_NEXT` does not exist in 5.1; use `BLENDER_EEVEE`.
- The bake asserts co-location (centre within 2%, Z within 5%) before running.

## Stage 3 — rig

```powershell
& $blender --background --factory-startup --python scripts\blender\rig_transfer_weights.py -- `
    --base Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx `
    --mesh artifacts\pipeline\Nurse_baked.blend `
    --output artifacts\pipeline\Zombie_rigged.blend
```

Order inside the script matters and is enforced:

1. Fit the retopo mesh into the **weight source's** space. The two meshes are the same character
   **0.854 apart** (merged scene has its origin at the body centre, Z −0.954..0.947; the FBX mesh at the
   feet, Z 0..1.7). Scale from **height only** — the X/Y extents are not comparable between the two builds
   (1.61 vs 1.77), and fitting all three axes stretches the character.
2. Normalise the armature transform → identity (finding 2).
3. Clear the pose (finding 3).
4. Data-Transfer the weights (finding 4).
5. Bind, then **verify**: rest deviation must be ~0, and single-bone poses must move vertices on **both**
   sides. The side-balance check exists because a one-sided bind passed silently once already.

```
transferred: groups=22  weighted=1111/1111  left=457.8 right=485.1 ratio=0.94
REST deviation = 0.000000
  LeftArm    moved=  98/1111  worst=0.3625      RightArm   moved= 101/1111  worst=0.3812
  LeftUpLeg  moved= 447/1111  worst=0.5286      RightUpLeg moved= 464/1111  worst=0.5299
```

## Stage 4 — export

```powershell
& $blender --background --factory-startup --python scripts\blender\export_retopo_fbx.py -- `
    --mesh artifacts\pipeline\Zombie_rigged.blend `
    --output artifacts\export\Nurse_rigged.fbx `
    --textures artifacts\export\rigged\textures
```

Exports `use_selection=True` with `object_types={"MESH","ARMATURE"}`, so the merged scene's other objects and
the source mesh cannot leak in, and `add_leaf_bones=False` so no phantom bones are added.

**It verifies itself by re-importing into a clean scene** and comparing — "it exported" and "it imported
correctly" are different claims:

```
check vertices_match  OK     check has_uv        OK     check has_armature  OK
check polygons_match  OK     check has_material  OK     check has_weights   OK
```

Result: **24 bones** — `Hips, Spine, Spine01, Spine02, neck, Head, Left/Right Shoulder, Arm, ForeArm,
Hand, UpLeg, Leg, Foot, ToeBase`. That is the standard Humanoid set, so it maps to a Unity **Humanoid
Avatar** and existing `ExtractedClips` retarget onto it.

---

## Do you need a Blender animation at all?

**No, if the target is Unity Humanoid.** Unity retargets through the Avatar, so one Humanoid clip drives any
Humanoid character — no per-character animation and no Blender retarget step.

But the **skeleton is not optional**: Unity builds the Avatar from bone positions, and an armature with
fingers on the feet cannot produce a valid one. Retargeting would fail regardless of where it is done.

This project is already set up for that route: `ExtractedClips` are Humanoid muscle curves and play on a
Humanoid rig with no conversion. `UAL1.fbx` / `UAL2.fbx` are **Generic** and need an importer change or
explicit retargeting — see the animation-source table in `AGENTS.md`.

**`Nurse_Zombie.fbx` itself is Generic, not Humanoid.** Measured in the Editor: `animationType=Generic`,
`avatarSetup=NoAvatar` — it has **no Avatar sub-asset at all**, and the in-scene `Nurse_Zombie` has no
`Animator` either. The `Zombie_Nurse.prefab` gets its Humanoid avatar from somewhere else entirely:
`m_Avatar` points at `ShirtlessZombie_FREEAvatar` from
`Assets/03_ThirdParty/NewPunch/ShirtlessZombieFree/Models/ShirtlessZombie_FREE.fbx`, with
`m_Controller` = `Zombie_Default.controller`. So the current nurse is a Generic mesh skinned by a
third-party Humanoid avatar — which is exactly the kind of mismatch the retopo asset, with its own valid
avatar on its own rig, removes the need for.

Avoid the detour taken here: **retargeting the run clip in Blender was unnecessary work** for a
Unity-Humanoid target, and it never became correct. The skeleton had to be fixed either way.

---

## Traps that are not about rigging

- **Stale object references.** `bpy.data.objects.remove(obj)` invalidates cached RNA for *siblings*.
  Iterating a list of live object references while removing raises
  `ReferenceError: StructRNA of type Object has been removed`, and reading `other.matrix_world` after a
  sibling removal fails the same way. Capture names and transforms **before** removing anything.
- **`Set-Content -Encoding utf8` writes a BOM** in Windows PowerShell 5.1, which Blender's Python rejects
  with `SyntaxError: invalid non-printable character U+FEFF`. Use
  `[System.IO.File]::WriteAllText($p, $t, (New-Object System.Text.UTF8Encoding($false)))`.
- **A clip name containing a space splits.** `--clip "Base Layer"` arrived as two argv entries through a
  wrapper (`unrecognized arguments: Layer`). Accept the clip via a named flag, or join the remainder.
- **`screen.animation_play()` is area-sensitive.** Passing a `VIEW_3D` area left
  `is_animation_playing == False` — the call returned without starting playback. It needs an area whose
  space owns playback (Timeline / Dopesheet). **Report the resulting state rather than assuming the
  operator worked.**
- **GUI scripts quit by default.** Every long-running script here calls `quit_blender()` unless passed
  `--keep-open`. A window that "collapsed" is usually this, not a crash — check the log's last line for
  `Blender quit`, and compare against `%LOCALAPPDATA%\Temp\*.crash.txt` timestamps before believing in a
  crash.
- **The FBX importer needs a real context.** From a bare timer callback it dies with
  `Operator bpy.ops.object.mode_set.poll() Context missing active object`, even after setting
  `view_layer.objects.active`. Wrap operator calls in `temp_override` with the window's real area **and**
  region. ARP's operators additionally read `context.active_object`, which a timer does not provide.
- **Verification tools can lie.** `arp_verify_deform.py` reports a `REST_SPAN` even when an action is
  applied, so on an animated file that number is not a rest measurement. Its `TOP_WEIGHT_MASS` is what
  exposed the one-sided bind.

---

## Script reference

| Script | Role |
|---|---|
| `quad_remesh_gui_cli.py` | Stage 1. GUI-only; drives Quad Remesher and imports `retopo.fbx` |
| `qr_bake_textures.py` | Stage 2. `smart_project` + bakes 4 channels, rebuilds material, packs images |
| `pad_baked_textures.py` | Stage 2b. Nearest-colour flood fill over each island — **not optional** (finding 5). Measures the reach it needs and refuses a smaller one (finding 5b), and applies the measured brightness gain (5c) |
| `measure_albedo_gain.py` | Stage 2b. Measures how much darker the bake is than the source texture, on island texels only, and reports the gain to correct it (finding 5c) |
| `measure_atlas_gaps.py` | How far the empty texels sit from the nearest island, and what each fill reach would leave black (finding 5b) |
| `analyze_albedo_mips.py` | Luma percentiles and the full mip pyramid of an atlas — what the GPU actually samples at distance |
| `check_atlas_padding.py` | Is an atlas padded? Splits island interior from far background, which a whole-image mean cannot show |
| `make_atlas_contact_sheet.py` | Side-by-side atlas images, so a colour difference is something you look at rather than infer |
| `rig_transfer_weights.py` | Stage 3. Fits, normalises, clears pose, Data-Transfers weights, verifies |
| `rig_with_padded.py` | Stage 4. Swaps in the padded textures, exports, reports extents. Armature **optional**, channels matched by material |
| `run_retopo_pipeline.ps1` | Runs stages 1–4 (incl. 2b) in order, then publishes to the Unity inbox |
| `prepare-weapon-source.py` | **Weapons step 0.** Imports a weapon FBX and wires its real texture files by path |
| `inspect-mesh.py` | Density, object names, UV layers and material textures before committing to a run |
| `render-retopo-compare.py` | Source vs retopo from one camera, textured **and clay** — clay shows the topology |
| `fbx-upright-check.py` | **The orientation test that counts.** Imports an FBX and reports world bounds |
| `fbx-geometry-axis.py` | Raw vertex-array axis. **Misleading on its own** — ignores `Model` node rotations |
| `fbx-read-upaxis.py`, `fbx-node-transforms.py` | Declared `UpAxis`/`UnitScaleFactor`; `Model` node transforms |
| `diag-padded-swap.py` | Reads `p50`/`black` of an image before and after the padded swap |
| `mat-texture-audit.py` | Which images each material samples, packed state and full-image `p50` |
| `qr_uv_project.py` | UV **projection** — does not work on a 793-island atlas; superseded by the bake |
| `arp_rig_remeshed.py` | Auto-Rig Pro route. Structurally works; limb detection unreliable (finding 1) |
| `arp_rig_from_skeleton.py` | ARP with the elbow **computed on the arm axis**; refuses to rig off-axis |
| `arp_export_unity.py` | **ARP's own exporter** (`arp_export_fbx_panel`, `HUMANOID`) + Unity-Humanoid self-verify |
| `arp-axis-matrix-test.py` | Sweeps `bake_axis_convert` × `arp_units_x100` × `FBX_SCALE_*` and measures each output |
| `arp-probe2.py` | Bind health for an ARP rig: rest deviation, side balance, limb layout, IK/FK pose tests |
| `arp-limb-deform-check.py` | Per-side limb deformation, driving deform bones with their constraints muted |
| `arp-humanoid-map.py` | Maps the ARP chain onto Unity Humanoid slots and flags slots with **no weight** |
| `Run-ArpProbe.ps1` | Wrapper for `arp-rig-probe.py` (writes its report beside the `.blend`) |
| `arp-twist-investigate.py` | Per-bone pose-vs-rest deltas — which bones sit off rest and why |
| `arp-constraint-bisect.py` | Single-constraint bisect over the whole rig to find causal constraints |
| `fbx-fit-measure.py` | Measures whether an FBX skeleton can be fitted onto a mesh at all |
| `arp_verify_deform.py` | Renders rest + one pose per bone. Its `REST_SPAN` lies on an animated file |
| `arp_retarget_coreonly.py` | ARP-native retarget. Superseded — see "Do you need a Blender animation" |
| `anim_play.py` | Opens a `.blend` and starts playback, verifying it actually started |
| `arp_weight_anim_diagnose.py` | Finds vertices that break **under animation** (edge-stretch ratio) |
| `arp_limb_layout.py`, `arm_axis_probe.py` | Measure where bone chains and limbs actually sit |
| `humanoid_compare.py` | Compares a rig against a known-good Humanoid skeleton |

Unity-side scripts (outside `Assets/`, run with `unity command run_script --file … --entry …`):

| Script | Role |
|---|---|
| `AgentScripts/CheckHumanoidRetopo.cs` | Sets the importer to Humanoid; reports `isValid`/`isHuman`, the bone mapping and orientation |
| `AgentScripts/AnimDeformCheck.cs` | Samples all 17 zombie clips in a preview scene; per-edge stretch percentiles per clip |
| `AgentScripts/FrameNursesInSceneView.cs` | Measures both nurses in world space and frames the Scene View on the pair |
| `AgentScripts/NurseSceneState.cs` | Open scenes, plus every `SkinnedMeshRenderer` in them and the prefab wiring |

**Probe scripts write their report next to the input by default — point them at `AgentScripts/`.**
`artifacts/` is gitignored (`.gitignore:152`), and while a sandboxed agent cannot write there at all, an
unsandboxed one can. The failure mode to recognise is `PermissionError: [Errno 13]` from Blender's Python,
which looks like a bug in the probe rather than a denied write.

## Housekeeping

- **Never modify `Master.blend`.** Work on copies; the pipeline writes to `artifacts/`.
- Retopo artifacts in `artifacts/pipeline/`, exports in `artifacts/export/`.
- The exported FBX carries `use_selection`, so only the character and its armature are in the file.
