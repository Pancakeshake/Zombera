# Quad Remesher — reproducible CLI

Two scripts, in `scripts/blender/`. Read this before changing either: most of it records things that
were **measured**, several of which are counter-intuitive and cost real time to establish.

| Script | Purpose |
|---|---|
| `quad_remesh_gui_cli.py` | Retopologise a mesh. One command, one report. |
| `qr_uv_project.py` | Re-project UVs onto a remeshed mesh and adopt the original material. |
| `qr_bake_textures.py` | **Bake** the pre-remesh look onto the remeshed mesh. The better material fix. |
| `qr_material_probe.py` | Inspect UV/material/texture state. Read-only. |
| `qr_uv_fragmentation.py` | Count UV islands in a source atlas. Read-only. |
| `qr_verify_output.py` | Quad ratio, UVs, materials. Read-only. |
| `qr_render_views.py` | Render from world axes, neutral grey. |
| `qr_render_textured.py` | Render with real textures, to check UV landing. |
| `qr_compare.py` | Before/after plus wireframe. |
| `arp_rig_remeshed.py` | Rig a retopologised character with Auto-Rig Pro. |
| `arp_verify_deform.py` | Pose bones and render, to prove the bind actually deforms. |
| `arp_bind_diagnose.py` | Measure rest-pose displacement, by height band. Read-only. |
| `arp_weight_audit.py` | Find body vertices wrongly carrying limb weights. Read-only. |
| `arp_fix_clothing_weights.py` | Remove limb influence from clothing. The step that makes the rig usable. |

## Rigging the retopologised mesh — step 3

```powershell
& $blender --factory-startup <rigged-input>.blend --python scripts\blender\arp_rig_remeshed.py -- `
    --object Nurse --output <out>.blend
```

**The `.blend` is a LAUNCH ARGUMENT, not a flag.** ARP needs GUI mode, so the script runs from a timer,
and `bpy.ops.wm.open_mainfile` inside a timer callback is unsafe — measured twice: it stalled the bake
script for nine minutes, and in the ARP script it produced `EXCEPTION_ACCESS_VIOLATION` in `blender.exe`.
Handing the file to Blender on the command line loads it before any script runs. The script asserts it
was given the expected file rather than opening it.

**ARP works on retopologised topology.** Measured on this asset at both budgets:

| | 1,000-quad (1,108 polys) | 5,000-quad (5,176 polys) |
|---|---|---|
| bones / deform | 344 / 68 | 344 / 68 |
| vertices weighted | 1111/1111 | 5170/5170 |
| UVs + baked material | survived | survived |

A lower-poly mesh rigs **more** accurately, not less — 63.1% vs 76.5% of vertices bind with zero rest
deviation. Sparse geometry gives the heat-map solver far fewer ambiguous candidates, which is a real
argument for rigging a retopo'd character rather than the dense original.

### The one thing ARP gets wrong, and it is geometric

At the rest pose the dress tore into stretched panels. The cause was measured, not guessed:

```
v430  z=0.033 (52% of height)  x=-0.201  groups=[('hand.l', 0.81)]
v431  z=0.033 (52% of height)  x=-0.197  groups=[('hand.l', 0.92)]   <- dress vertices
```

This model is **A-posed**: the hands hang at roughly the same place the flared skirt reaches, so the
skirt surface is physically near the hand and the heat-map bind weights it to `hand`/`forearm`. The fix
is `arp_fix_clothing_weights.py`, which drops limb influence from vertices that are inside the arm's
reach but are not limb geometry, and moves that weight to the torso bones that surround them.

Measured effect on the 1,000-quad rig:

| metric | before | after |
|---|---|---|
| vertices with zero rest deviation | 63.1% | **71.4%** |
| vertices deviating > 20 cm | 1.8% | **0%** |
| worst deviation, 0.5–0.6 of height | 0.847 | **0.0000** |
| rest-pose arm-span ratio (Y) | 2.56 | **1.005** |

Default band is `z_lo=0.42 z_hi=0.72 max_x=0.30`; the parameters are positional and tunable:
`-- <in.blend> <out.blend> <object> [z_lo] [z_hi] [max_x] [--dry-run]`.

**A wider band is worse.** `z 0.45..0.82` also stripped arm weight from the chest, where the sleeve
legitimately needs it, making the 0.7–0.8 band go from 0.055 to 0.151. Tune the band to the garment, not
to "the whole torso".

**Residual, honestly:** the 0.7–0.8 band still shows ~0.15 worst-case deviation from the armpit/sleeve
area. It is not visible at the rest pose or in a normal pose, but it is not zero and a sleeve-heavy
animation may show it.

## Step 4 — animation: what works and what does not

**Use ARP's own retargeting, not hand-rolled constraints.** The first attempt copied world rotations onto
the DEFORM bones with constraints and produced a rig where every watched bone travelled exactly
`0.0000`. An ARP armature carries **262 constraints** (IK: 8, COPY_ROTATION: 83, COPY_LOCATION: 39,
COPY_TRANSFORMS: 10, STRETCH_TO: 24, DAMPED_TRACK: 6, plus tracks and limits) that *drive* the deform
bones from the controller bones — so keys placed on a driven bone are overwritten on every evaluation.

`arp.retarget` writes to the **controller** bones (`c_leg_fk.l`), which is what the rig expects, and its
`_retarget` calls `set_ik_fk_switch_remap()` to force the limbs to FK so retargeted FK rotations take
effect. Work with the rig, not against it.

### Driving it from a script — three things that each cost a run

- **`_build_bones_list` fills `bones_map_V2`.** Reading `scene.bones_map` (the legacy collection) makes a
  fully-populated map look *empty* — measured `bones_map` 0 entries while `bones_map_v2` held 149.
- **`arp.retarget` is `invoke`-driven** (it opens `wm.invoke_props_dialog`), but its `execute` calls
  `_retarget(self)` directly, so setting `scene.source_rig` / `target_rig` / `source_action` and calling
  `bpy.ops.arp.retarget(frame_start=…, frame_end=…)` works headlessly.
- The source rig must be imported and its action assigned first, and an active object must exist or the
  operator polls fail.

### ARP's automatic bone matching is unreliable — override it

`_build_bones_list` is name-based with a **fuzzy fallback**, and the fallback mis-assigns core bones.
Measured on two different source skeletons (UE4 Mannequin and the ZombieFemale set), the same bones went
wrong both times:

```
calf_l        -> c_arms_pole.l    (a shin driving an ARM pole)
calf_r        -> c_arms_pole.r
lowerarm_bck  -> c_forearm_fk     (a helper taking the real forearm)
thigh_bck_l   -> c_thigh_fk.l
calf_knee_l   -> c_spine_01.x
```

So `arp_retarget_native.py` applies an explicit `CORE_MAP` (22 source bones → 22 ARP controllers) AFTER
ARP builds its own map, and clears the conflicting fuzzy entries. Measured effect: the character stopped
sinking — root Z went from drifting 0.071..0.158 to a steady 0.146..0.154, against a rest pose that puts
the feet at lowest Z -0.9538.

### Map ONLY the core bones — the single biggest fix

Matching all 65 source bones (including **27 finger bones** and dozens of twist/corrective helpers)
produced a mesh of the right *size* but grossly deformed — a mangled ball, spans of 2.17–2.47 m against a
1.9 m character. ARP's finger controllers expect their own base/tip convention, so Mixamo/UE-style finger
keys drive them wrongly.

| | 65 bones mapped | **22 core bones only** |
|---|---|---|
| span, frame 1 | (2.17, 2.02, 1.76) | **(1.63, 1.94, 1.71)** |
| span, frame 6 | (2.11, 2.08, 2.24) | **(1.93, 1.66, 2.18)** |
| lowest Z | -0.99 .. -0.90 | **-0.858 .. -0.895** (rest -0.954) |

A rigid hand is the right trade for a zombie regardless.

### Still not right

The core-only retarget gives a coherent, grounded body, but **the arms swing wider than the source clip**
and the dress still spikes. Two causes remain and are **not yet separated**:

1. **Dress weights.** Step 3 established ARP binds skirt vertices to `hand`/`forearm` because this model
   is A-posed and the skirt touches the hands. The weight fix removed that at REST; a large arm swing can
   bring it back.
2. **Arm rotation excess in the retarget.**

Do not trust `arp_verify_deform.py`'s `REST_SPAN` on an animated file — it measures with the action still
applied, so with an action present that is not a rest measurement. Clear the action first.

## Should zombies get finger bones?

Short answer: **no, not for performance.**

- The frame is **GPU-bound, not main-thread bound** — this project's playtest notes state the CPU work
  that removed 400 ms hitches "can[not] raise the frame rate".
- `Nurse_Zombie.fbx` already imports as **Humanoid** (`animationType: 2`), so finger bones would be driven
  automatically — it is opt-in by skeleton, not by code.
- Going from the current **24-bone** zombie rig to a fingered one (~50-55) roughly doubles the skinning
  matrix palette for every zombie, permanently, to buy articulation a shambling zombie does not need.
- ARP's 344 bones is the **control** rig; only **68** are deform. That is the number that ships.

Fingers are worth it for the player character if it visibly grips weapons.

## The one hard constraint

**Quad Remesher's engine will not run without a live GUI host application.**

This kills the obvious design (launch `xremesh.exe` directly and wait for `retopo.fbx`). Measured five
ways — same input mesh, same settings file:

| How the engine was launched | Result |
|---|---|
| plain PowerShell, settings from the add-on | exit 0, **no mesh** |
| the same, parent actively polling `progress.txt` | exit 0, **no mesh** |
| from `blender --background` | exit 0, **no mesh** |
| hosted by a GUI Blender | **"2.153s: Remeshing succeeded."**, 389 KB `retopo.fbx` |

The engine's own log says why:

```
0.085s: ERR:FERRCNT0/3wc1=0;wc2=0;wc3=0
0.085s: HostApp com failed. (FERRCNT0/3;ErrNMW)
```

`ErrNMW` reads as *No Main Window*. The error code **changes between runs** (`bdfps;bdfpi;bdfpo` on one
attempt, `FERRCNT0/3` on another), so it is a live handshake, not a static failure. `progress.txt` is an
**output** channel — the add-on only ever reads it — so reading it back does not satisfy the engine.

Consequences, all deliberate:

- The CLI **must not** be run with `--background`. Pass it and the script exits with an explanation
  rather than degrading quietly.
- Blender's window is opened and closed automatically. You will see it flash.
- The add-on ships `g_useDLL = False` hard-coded (`qr_operators.py:33`), so the DLL route through
  `xremeshlib.dll`'s `QRLib_*` API is present in the engine but **unexercised by this version**. It is
  a possible future escape from the GUI requirement; it is not used here, and its ABI is undocumented.

## Usage

```powershell
$blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
& $blender --factory-startup --python scripts\blender\quad_remesh_gui_cli.py -- `
    --input  C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend `
    --object Nurse `
    --output artifacts\qr-cli\nurse-retopo.blend `
    --quads  8000 --symmetry X
```

Options: `--object NAME`, `--quads N`, `--exact`, `--adaptive 0..100`, `--symmetry X|Y|Z|none|<combo>`,
`--timeout SECONDS`, `--keep-source`, `--keep-open`, `--report PATH`.

`--keep-open` leaves the Blender window up when the run finishes so the result can be inspected or
re-saved by hand. The run is already written to `--output` either way; this only skips the quit. Selects
the result before returning, so the window opens on something useful.

## `--quads` is a hint unless you pass `--exact`

Measured, all at `--quads 5000`, on the same mesh:

| mode | polys produced |
|---|---|
| `--adaptive 50` (default) | 12,480 |
| **`--exact`** | **5,176** |
| `--adaptive 0` | 4,604 |
| `--adaptive 100` | 36,788 |

`--exact` maps to the engine's `ExactQuadCount=1` and is the only mode that honours the number. Without
it, curvature adaptivity dominates and you get roughly 2.5x what you asked for on this model
(`--quads 8000` returned 16,774). **Pass `--exact` whenever the count matters.**

Output format follows the extension: `.blend` or `.fbx`. A `<output>.qr.json` report is always written.

### Verify it

```powershell
& $blender --background --factory-startup --python scripts\blender\qr_verify_output.py -- `
    artifacts\qr-cli\nurse-retopo.blend Nurse
```

## Two traps that were hit, and why the code looks the way it does

**1. Never block Blender's main thread.** The engine's handshake is serviced by a Blender timer on the
main thread. A `time.sleep()` or a blocking `subprocess.wait()` occupies that same thread. Measured: a
240 s sleep-loop added to poll progress **stalled the remesh indefinitely** while the engine had already
finished. Every wait in the script happens between timer ticks. This is the same rule the repo's Unity
docs state for `mcp__unity__*`: queue work, wait on the filesystem, never block the main thread.

**2. Do not depend on the add-on's modal finishing.** `bpy.ops.qremesher.remesh()` returns
`{'RUNNING_MODAL'}`; the add-on's own modal is what imports the result when `progress.txt` reads `2`
(`qr_operators.py:788`). Measured: even with the engine reporting success and `retopo.fbx` on disk, that
modal **did not complete** under scripted control. The CLI therefore polls `progress.txt` itself and
imports `retopo.fbx` directly. `progress_value` on the scene stays at 0.0 and must not be polled — the
real status is the file.

Also worth knowing: the add-on is a **legacy add-on** (`scripts/addons/quad_remesher_1_4`), not an
extension, and `--factory-startup` loads no user add-ons — so the script enables it explicitly, or every
settings assignment fails with `'Scene' object has no attribute 'qremesher'`. Timer callbacks also have
no window context, so the operator needs `temp_override` with the window's `VIEW_3D` area and `WINDOW`
region, or it dies on `'Context' object has no attribute 'selected_objects'`.

**3. The add-on imports its own copy of the result, late.** Measured: a run produced **two** identical
16,755-vertex objects at identical bounds — `Nurse` (the CLI's import) and `Retopo_Nurse` (the add-on's
modal finally firing, after the CLI had already finished). It looks exactly like the remesh ran twice.
`remove_engine_duplicates()` deletes any mesh matching the result's vertex/face counts **and** world
position, so it is caught by topology rather than by that one name.

## What a remesh does and does not preserve

Measured on the Nurse (3587 verts / 7190 tris):

| | before | after |
|---|---|---|
| Verts | 3,587 | 16,755 |
| Polys | 7,190 (all tris) | 16,774 |
| Quads | — | 16,676 = **99.4%** |
| UVs | `UVMap` | **none** |
| Material | `Material_0.018` | `Material_0.019`, with its own textures |

**UVs do not survive, and this is not a bug.** Quad Remesher has no UV option — its property list is
`target_count`, `adaptive_size`, `adapt_quad_count`, `use_vertex_color`, `use_materials`, `use_normals`,
`autodetect_hard_edges`, `symmetry_x/y/z`. New topology means new loops, so the existing per-loop UV map
cannot carry over.

A material usually survives the FBX round-trip with its own texture set. When it does not, the CLI
re-attaches the pre-remesh material slots so the result is at least wired to the original textures.

To get the original texturing back onto a remeshed mesh the UVs must be **re-projected** from the
pre-remesh mesh — nearest-surface correspondence with barycentric UV interpolation. That is the natural
next step and is deliberately **not** implemented here.

## Fixing the material afterwards: project, or bake

`--fix-materials` (requires `--keep-source`) re-projects UVs from the pre-remesh copy and adopts its
material. It works, but it has a **hard ceiling set by the source atlas**. Measured on the nurse:

```
UV_ISLANDS          793
LARGEST_ISLAND      7.0% of source faces
ISLANDS_FOR_90PCT   241
```

A 5,000-quad remesh makes each face far larger than one island, so a face almost always straddles
several charts and pulls texture from islands that are not adjacent on the surface. Measured result:
93.6% of polygons projected, only **3.7%** fell wholly inside a single source chart, and the render
showed scattered speckle across the face and torso.

Lower budgets make this strictly worse, because the faces get bigger — measured at `--quads 1000`
(1,108 polys against a 5,176-poly target at 5000): the same 793-island atlas, faces roughly 5x larger,
so a higher share straddle charts. Expect more speckle, not less, and do not read a poorer projection as
a regression in the code.

That is why the recommended path is retopologise → **bake**, and `--fix-materials` exists mainly for
cases where a bake is not wanted and a slightly imperfect mapping is acceptable.

**A first attempt at projection was worse, and the reason is worth keeping.** Matching each polygon
corner independently (`find_nearest` per loop) let different corners of one face snap to different
source triangles. Across a seam those belong to different texture islands, so faces stretched between
unrelated parts of the atlas — a dense smeared "maze" over the face. Restricting each remeshed face to
ONE source polygon (`_dominant_polygon`) fixed that tearing but cannot fix the fragmentation.

**Baking is the correct tool and it is implemented**: `qr_bake_textures.py`.

```powershell
& $blender --background --factory-startup --python scripts\blender\qr_bake_textures.py -- `
    artifacts\qr-cli\Nurse_fixed_5000.blend Nurse Nurse_source artifacts\qr-cli\bake 2048 16
```

It does not move UVs at all. It Smart-UV-Projects the remeshed mesh (which has no usable layout), then
re-renders the source surface through Cycles into **new** 2048² images laid out on that new UV space —
basecolor, roughness, normal and emission. Seams stop mattering because every output texel is sampled
from wherever the geometry actually is. Result: clean, no speckle, red cross legible on the cap.

Four things this had to get right:

- **There is no `BASE_COLOR` bake type.** Blender's enum is `COMBINED, AO, SHADOW, POSITION, NORMAL, UV,
  ROUGHNESS, EMIT, ENVIRONMENT, DIFFUSE, GLOSSY, TRANSMISSION`. Albedo is `DIFFUSE` with
  `pass_filter={'COLOR'}`, which excludes direct and indirect lighting — without that you bake the
  scene's *shading* into the texture instead of its colour.
- **Both meshes must be co-located.** The script asserts the world bounding-box centres agree to within
  2% and the Z sizes to within 5%. A misaligned bake still produces a plausible-looking texture, which
  is exactly why it is checked rather than assumed.
- **The bake needs `use_selected_to_active=True`** with a cage extrusion, or Cycles bakes the target's
  own (empty) surface instead of the source.
- **Pack the baked images** into the `.blend`. They are written to disk too, but an external image that
  goes missing renders as a flat colour with no error — the same silent failure the whole exercise
  exists to prevent.

`qr_bake_textures.py` leaves the source in the file but `hide_render=True`, and saves to
`<outdir>/<Target>_baked.blend`. It prints the exact command to view the result.

### Viewing the result: hand the .blend to Blender, do not reopen it from a timer

```powershell
& $blender "artifacts\qr-cli\final\Nurse_baked.blend"
```

A `--open` flag that reopened the saved file from inside the GUI timer callback **stalled**: the window
came up on the pre-bake file and produced no output for nine minutes. `wm.open_mainfile` mid-timer is
unreliable. Passing the `.blend` as a launch argument sidesteps it entirely, because Blender loads the
file before any script runs. The flag was removed rather than left as a trap.

### Two GUI-vs-background traps in the bake script

- **GUI mode runs `--python` scripts before the window initialises.** The first context-sensitive
  operator dies with `Operator bpy.ops.object.mode_set.poll() Context missing active object`. This never
  happens under `--background`, which is exactly why background bakes kept working while the GUI one
  failed. The script defers one timer tick in GUI mode and runs directly in background.
- **Deferral must `return`, never `raise SystemExit`.** `raise SystemExit(0)` propagated out of the
  script and **quit the whole Blender process** before the timer could fire — measured, an immediate
  exit with the deferral message as the only output. The body now lives in `main()` so deferring is a
  plain return.

## `--quads` is a target, not a guarantee

8000 was requested and 16,774 polygons came back, because `adapt_quad_count` defaults to on
(`--exact` turns it off). Expect the delivered count to exceed the target on organic meshes.

## Housekeeping

The engine's scratch files live in `%TEMP%\Exoside\QuadRemesher\Blender\`
(`inputMesh.fbx`, `RetopoSettings.txt`, `progress.txt`, `retopo.fbx`). The CLI deletes stale
`progress.txt`/`retopo.fbx` before each run so a previous success cannot be mistaken for this one's.

`RetopoSettings.txt` is the authoritative record of what a run actually used — check it first when a
result surprises you.

## Rendering the result

`qr_render_views.py` renders a mesh from fixed **world** axes. This matters: `qr_render_result.py` (an
earlier attempt) framed the model from its **local** axes and put the camera above the model's head,
because FBX-sourced mesh data here is Y-up while its world bounds are Z-up. World-axis cameras plus a
world-space bounding box remove that entire class of error.

`qr_compare.py` renders before/after plus a wireframe. Two traps, both hit:

- **Hide every mesh except the one under test.** In the source scene all 17 other meshes (weapons, a
  car) sit *at the origin*, overlapping the character. A render that toggles only the two nurse
  objects shows a pile of guns with white fragments of nurse visible through them.
- **Render the wireframe at higher resolution.** `compare-03-wireframe.png` uses a Wireframe modifier
  and 1000x1400; at preview size the 1.6 mm lines alias into noise. This is the image that actually
  shows whether the quad flow is good, and it is worth the extra few seconds.

A neutral grey material is forced for both renders, because the remeshed mesh has no UVs — a textured
render of it samples the packed images at meaningless coordinates and shows a flat colour wash that
hides all surface detail.

**Hide every mesh except the subject, and explicitly UN-hide the subject.** A `--keep-source` copy is
created with `hide_render = True`; a render script that only hides *other* objects returns a completely
**empty frame** for that object (measured — one render came back as flat background).

## Reading the result: the faces are supposed to look flat

At 5,000 quads the nurse's face renders as a smooth featureless mask, which looks like detail was lost.
It was not. Rendering the **original** mesh the same way gives the same flat face — this model carries
its detail in a 2048x2048 texture, and the source geometry genuinely has no sculpted nose or eye
sockets. Compare against the source before concluding a remesh destroyed something.

The same caution applies to the torso: at lower budgets the dress and the body beneath it can intersect,
and extra shells become visible through the surface. That is a property of layered source geometry, not
of the remesher.
