# UMA animation — the rig test in the master, and why the Unity retarget is parked

## What is in the master right now

`master-uma-export/Master_with_UMA_animated.blend` carries **`RigTest_male`** on `Hips` and
**`RigTest_female`** on `Hips_Female`, both spanning **frames 1–1273 at 30 fps** (42 s), with **65 pose
markers** naming every section. Press play; the scene range loops, and it starts and ends at rest.

It is authored **directly on the master's own bones** as local rotations. No retarget, no axis
conversion, no bind-pose question — so what you see is exactly what the rig and weights do.

## What it tests

- **Every joint, every axis.** 20 bones × X/Y/Z, each swept out to a limit and back: lower back, spine,
  spine1, neck, head, mandible, both shoulders/arms/forearms/hands, both upper legs/legs/feet.
  Axes are swept rather than labelled "bend"/"twist" because the bone roll varies across this rig.
- **Finger curl** on both hands, one section each.
- **A full-body pose** (arms up, elbows bent, knees bent, spine twist, head turn) to see joints work
  together rather than one at a time.
- Rest at both ends, so it loops without a pop.

## Verified, per section

Sampling each section's **peak** (not its boundaries — every section starts and ends at rest, so
boundary sampling measured 0.036 m and said nothing):

| | male | female |
|---|---|---|
| sections measured | 63 | 63 |
| strongest section | full body pose **1.156 m** | full body pose **1.141 m** |
| weakest section | 0.023 m | 0.016 m |
| dead sections (< 5 mm) | **0** | **0** |
| lowest Z across the reel | −0.006 m | −0.006 m |

Datablocks after the save: materials **50**, images **163**, objects **65** — unchanged from the
pre-edit snapshot. Nothing lost.

## Re-running it

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b `
  master-uma-export\Master_with_UMA_animated.blend `
  --python scripts\blender\BuildUmaRigTest.py -- `
  --out master-uma-export\Master_with_UMA_animated.blend `
  --report artifacts\anim\uma-loop\rigtest-report.json
```

`--out` is **required** — it is never defaulted to the master the script was opened on, so a run made
"just to look at the motion" cannot rewrite the authored master by accident. Naming the master is a
deliberate choice, and a `.pre-rigtest.blend` copy is written next to it first (once; an existing backup
is left alone). Point `--out` at another file to leave the master untouched entirely.

Edit `BONES`, `AXES`, `SECTION` or the `combined` pose in
[BuildUmaRigTest.py](scripts/blender/BuildUmaRigTest.py) to widen the range or add joints. The build is
idempotent — it removes any `RigTest_*` action before writing.

## Why the Unity retarget is parked (not deleted)

The earlier work sampled the Unity Humanoid clips on a UMA avatar and rebuilt them here. It produced a
working 12-clip loop, but bone deformation did not match Unity. Two attempts bracket the cause:

| approach | measured bone-direction error | visual |
|---|---|---|
| one posture rotation per limb | 10–15° median on non-arm bones | clean idle, distorted extremes |
| per-bone direction alignment | **0.0°** on all 43 measurable bones | shirt shoulders **tore open at idle** |

The blocker is a **bind-pose mismatch**: the master's rigs are bound in an **A-pose** (arm span
1.241 m) while Unity's avatar is a true **T-pose** (1.624 m). That is a 42° gap at the shoulder, and it
is a content difference, not a maths bug — swing-twist decomposition reduces to the per-bone alignment
already tried, because the delta being transferred is a full rotation.

To finish the retarget, the rest poses must agree first:

1. rebuild the master's rig/mesh in the standard UMA T-pose and re-bind, after which plain rigid deltas
   are exact; or
2. take the rest from the Unity mesh's **bindposes** instead of the avatar's T-pose.

The retarget loop and its scripts are kept:
- `artifacts/anim/Master_with_UMA_animated.retarget-loop.blend` — the 12-clip loop build
- `Assets/Editor/Anim/UmaClipSampler.cs` — Unity sampler
- `scripts/blender/BuildUmaAnimationLoop.py` — Blender rebuild
- `AgentScripts/probe_loop_accuracy.py` — the direction-error probe above
- `artifacts/anim/Master_with_UMA_animated.pre-loop.backup.blend` — the master before any of this work
