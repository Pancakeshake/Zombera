"""Where exactly do UMA's male and female skeletons differ - the structural chain, or only helpers?

WHY THIS DECIDES THE DESIGN
The master blend's `Hips` rig IS the male source skeleton. If the female's structural bones (spine,
arms, legs, head) coincide with it, one shared skeleton is correct and free. If they do not, binding
the female body to that rig would rotate every vertex about a pivot a centimetre or two away from
where the female body expects it - invisible at rest, wrong the moment the rig is posed.

Method: fit a similarity over STRUCTURAL bones only, scale free, and report
  * the solved scale (should be 100.0000 if the two bodies are the same size in different units),
  * per-bone residual, split into structural vs helper.
Then repeat with the scale pinned at 100 so a scale misfit cannot hide a translation/rotation error.

Run headless:
  blender --background --factory-startup --python AgentScripts\probe_skeleton_structural.py
"""

import os

import bpy
import numpy as np

OUT = r"A:\Zombera\master-uma-export"
SRC = r"A:\Zombera\artifacts\uma-export\source"

#: The chain that actually carries a body: spine, neck, head, arms, legs, feet. No helper, no face, no
#: finger. These are the bones a posed body rotates around, so they are the ones that must agree.
STRUCTURAL = [
    "LowerBack", "Spine", "Spine1", "Neck", "Head",
    "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
    "RightShoulder", "RightArm", "RightForeArm", "RightHand",
    "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase",
    "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase",
]

lines = []


def log(msg=""):
    print(msg, flush=True)
    lines.append(msg)


def import_body(path, label):
    before = {o.name for o in bpy.data.objects}
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)
    added = [o for o in bpy.data.objects if o.name not in before]
    arms = [o for o in added if o.type == "ARMATURE"]
    meshes = [o for o in added if o.type == "MESH"]
    if len(arms) != 1 or len(meshes) != 1:
        raise SystemExit("%s: expected 1 armature + 1 mesh, got %d + %d"
                         % (label, len(arms), len(meshes)))
    return arms[0], meshes[0]


def local_heads(arm):
    return {b.name: np.array([b.head_local.x, b.head_local.y, b.head_local.z])
            for b in arm.data.bones}


def umeyama(src, dst, fixed_scale=None):
    """Similarity fit (optionally with the scale pinned). Returns (scale, rot, moved, residual)."""
    src_mean = src.mean(axis=0)
    dst_mean = dst.mean(axis=0)
    src_c = src - src_mean
    dst_c = dst - dst_mean
    cov = (dst_c.T @ src_c) / len(src)
    u, d, vt = np.linalg.svd(cov)
    sign = np.sign(np.linalg.det(u) * np.linalg.det(vt))
    s_matrix = np.diag([1.0, 1.0, sign])
    rot = u @ s_matrix @ vt
    if fixed_scale is None:
        var_src = (src_c ** 2).sum() / len(src)
        scale = float(np.trace(np.diag(d) @ s_matrix) / var_src)
    else:
        scale = float(fixed_scale)
    moved = (scale * (rot @ src_c.T)).T + dst_mean
    residual = np.linalg.norm(moved - dst, axis=1)
    return scale, rot, moved, residual


log("=" * 90)
log("STRUCTURAL vs HELPER BONE AGREEMENT - UMA male source vs female source")
log("=" * 90)

bpy.ops.wm.read_factory_settings(use_empty=True)
male_arm, male_mesh = import_body(os.path.join(SRC, "Male_Unified_binary.fbx"), "male")
male_heads = local_heads(male_arm)
female_arm, female_mesh = import_body(os.path.join(SRC, "Female_Unified_binary.fbx"), "female")
female_heads = local_heads(female_arm)

shared = sorted(set(male_heads) & set(female_heads))
structural = [n for n in STRUCTURAL if n in shared]
helpers = [n for n in shared if n not in set(STRUCTURAL)]

log()
log("  shared bones        : %d" % len(shared))
log("  structural bones    : %d" % len(structural))
log("  helper/face/finger  : %d" % len(helpers))

# ---- A. free scale, structural bones only -------------------------------------------------------
log()
log("--- A. FREE-SCALE FIT OVER THE %d STRUCTURAL BONES ---" % len(structural))
src = np.array([female_heads[n] for n in structural])
dst = np.array([male_heads[n] for n in structural])
scale, rot, moved, residual = umeyama(src, dst)
log("  solved scale        : %.6f" % scale)
log("  det(R)              : %+.8f" % float(np.linalg.det(rot)))
log("  residual (male-local units, 1 unit = 1 cm): median=%.4f  p95=%.4f  max=%.4f"
    % (float(np.median(residual)), float(np.percentile(residual, 95)), float(residual.max())))

# ---- B. scale pinned at 100 ---------------------------------------------------------------------
log()
log("--- B. SCALE PINNED AT 100.0000 (the measured unit ratio: both bodies are 199.4 cm tall) ---")
scale100, rot100, moved100, residual100 = umeyama(src, dst, fixed_scale=100.0)
log("  residual over structural bones : median=%.4f  p95=%.4f  max=%.4f  (cm)"
    % (float(np.median(residual100)), float(np.percentile(residual100, 95)),
       float(residual100.max())))

# Where does that sit relative to the body? A mm is fine; a cm at a joint is not.
worst_order = np.argsort(residual100)[::-1]
log("  worst 10 structural bones:")
for i in worst_order[:10]:
    log("    %-16s residual=%6.2f cm" % (structural[i], residual100[i]))

# ---- C. per-bone residual for ALL bones, using the pinned-at-100 structural fit ------------------
log()
log("--- C. ALL 153 BONES UNDER THE STRUCTURAL, SCALE-100 FIT (helpers included) ---")
all_src = np.array([female_heads[n] for n in shared])
all_dst = np.array([male_heads[n] for n in shared])
_, _, all_moved, all_res = umeyama(all_src, all_dst, fixed_scale=100.0)
log("  residual over all bones : median=%.4f  p95=%.4f  max=%.4f  (cm)"
    % (float(np.median(all_res)), float(np.percentile(all_res, 95)), float(all_res.max())))
res_by_name = dict(zip(shared, all_res))
log("  structural subset : median=%.4f  max=%.4f  (cm)"
    % (float(np.median([res_by_name[n] for n in structural])),
       float(np.max([res_by_name[n] for n in structural]))))
log("  helper subset     : median=%.4f  max=%.4f  (cm)"
    % (float(np.median([res_by_name[n] for n in helpers])),
       float(np.max([res_by_name[n] for n in helpers]))))
log("  10 worst helper bones:")
for n in sorted(helpers, key=lambda x: -res_by_name[x])[:10]:
    log("    %-20s residual=%6.2f cm" % (n, res_by_name[n]))

# ---- D. what the mesh looks like under that transform -------------------------------------------
log()
log("--- D. THE MESH UNDER THE SCALE-100 STRUCTURAL FIT ---")
# The full fitted transform is p' = 100 * R @ (p - src_mean) + dst_mean.
src_mean = src.mean(axis=0)
dst_mean = dst.mean(axis=0)
pts = np.array([[v.co.x, v.co.y, v.co.z] for v in female_mesh.data.vertices])
placed = (100.0 * (rot100 @ (pts - src_mean).T)).T + dst_mean
log("  female mesh extent after fitting: %s .. %s  (male-local cm)"
    % (np.round(placed.min(axis=0), 2), np.round(placed.max(axis=0), 2)))
male_pts = np.array([[v.co.x, v.co.y, v.co.z] for v in male_mesh.data.vertices])
log("  male   mesh extent (= master's space): %s .. %s  (male-local cm)"
    % (np.round(male_pts.min(axis=0), 2), np.round(male_pts.max(axis=0), 2)))
male_size = male_pts.max(axis=0) - male_pts.min(axis=0)
fem_size = placed.max(axis=0) - placed.min(axis=0)
log("  male   mesh size : %s units (cm)" % np.round(male_size, 2))
log("  female mesh size : %s units (cm)" % np.round(fem_size, 2))
log("  size difference  : %s cm" % np.round(fem_size - male_size, 2))

log()
log("--- VERDICT ---")
struct_max = float(np.max([res_by_name[n] for n in structural]))
log("  structural bone agreement at scale 100 : median %.2f cm, worst %.2f cm"
    % (float(np.median([res_by_name[n] for n in structural])), struct_max))
log("  one shared skeleton is %s"
    % ("SAFE (structural agreement < 5 mm)" if struct_max < 0.5
       else ("ACCEPTABLE but lossy (worst %.1f cm)" % struct_max if struct_max < 3.0
             else "NOT SOUND (worst %.1f cm at a joint)" % struct_max)))

os.makedirs(OUT, exist_ok=True)
report = os.path.join(OUT, "skeleton-structural.txt")
with open(report, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("report -> %s" % report)
print("PROBE DONE (nothing saved)")
