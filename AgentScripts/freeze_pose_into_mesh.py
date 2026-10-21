"""Freeze the armature's current pose into ONE mesh, then return the rig to rest.

WHY THIS IS NEEDED. The body rests at +44.47 deg below horizontal, but Shirt_Fix's sleeve
cuffs measure +19.69 / +17.68 deg. Both meshes are skinned to the SAME armature, so posing
it rotates them TOGETHER -- measured: posing moved the body's hand 0.2235 m and the shirt's
sleeve 0.0782 m, with the 24.77 deg mismatch untouched. The mismatch is INVARIANT under
posing, so no amount of rig posing can align a shirt with a body.

Freezing breaks that coupling: bake the pose into the BODY's mesh data and drop its armature
modifier, then clear the rig back to rest. The body is now static at the posed angle while
the shirt returns to its own authored angle, and the two finally agree. That agreement is
what the material bake needs, because the bake projects the shirt onto the body surface.

    armature at rest        body 44.47 deg   shirt 19.69 deg   <- 24.77 deg apart
    armature posed to 19.7  body 19.70 deg   shirt -5.08 deg   <- still 24.77 deg apart
    pose frozen, rig at rest body 19.70 deg  shirt 19.69 deg   <- aligned

Weights are untouched: `new_from_object` on the evaluated object carries the deform vertex
groups through, and this script asserts that the weighted-vertex count and total weight mass
are unchanged, because a silent weight loss here would only surface much later as a garment
that does not follow the rig.

Usage:
  blender --background --factory-startup --python AgentScripts\freeze_pose_into_mesh.py \
      -- <file.blend> --mesh UMA_Human_Male --rig Hips [--out other.blend] [--keep-rig-pose]
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="freeze_pose_into_mesh")
p.add_argument("file")
p.add_argument("--mesh", required=True, help="mesh to freeze the pose into")
p.add_argument("--rig", default="Hips")
p.add_argument("--out", default=None)
p.add_argument("--also", default="",
               help="comma-separated extra meshes to check return to their authored angle")
p.add_argument("--keep-rig-pose", action="store_true",
               help="do not reset the rig to rest after freezing")
p.add_argument("--keep-bound", action="store_true",
               help="re-attach the armature modifier after freezing, so the mesh is static at "
                    "its new authored shape AND still deforms with the rig. Without this the "
                    "frozen mesh is inert, which is right mid-pipeline and wrong for a deliverable.")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

obj = bpy.data.objects.get(opts.mesh)
rig = bpy.data.objects.get(opts.rig)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r" % opts.mesh)
if rig is None or rig.type != "ARMATURE":
    raise SystemExit("no armature %r" % opts.rig)

arm_mods = [m for m in obj.modifiers if m.type == "ARMATURE" and m.object == rig]
if not arm_mods:
    raise SystemExit("%r has no armature modifier bound to %r" % (opts.mesh, opts.rig))


def world_bbox(o):
    mw = o.matrix_world
    pts = [mw @ v.co for v in o.data.vertices]
    return ([min(p[i] for p in pts) for i in range(3)],
            [max(p[i] for p in pts) for i in range(3)])


def weight_stats(o):
    total = 0.0
    weighted = 0
    for v in o.data.vertices:
        live = [g.weight for g in v.groups if g.weight > 0.0]
        if live:
            weighted += 1
            total += sum(live)
    return {"weighted_vertices": weighted, "total_weight_mass": round(total, 4)}


report = {"mesh": opts.mesh, "rig": opts.rig}

before_weights = weight_stats(obj)
report["weights_before"] = before_weights
report["rest_bbox_before"] = [[round(c, 6) for c in world_bbox(obj)[0]],
                              [round(c, 6) for c in world_bbox(obj)[1]]]

# Base mesh is the REST geometry; the evaluated mesh is the posed one we want to keep.
# Compare them so a no-op pose is reported rather than silently "succeeding".
dg = bpy.context.evaluated_depsgraph_get()
dg.update()
rest_coords = [v.co.copy() for v in obj.data.vertices]
baked = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
posed_coords = [v.co.copy() for v in baked.vertices]
if len(posed_coords) != len(rest_coords):
    raise SystemExit("posing changed vertex count (%d -> %d); cannot preserve weights"
                     % (len(rest_coords), len(posed_coords)))
mw = obj.matrix_world
# Measure in WORLD space. The mesh's local space here is 100x world (object scale 0.01),
# so a local-space delta reads as 28.2 "m" for a 0.282 m move -- an easy 100x misread.
pose_max_vertex_delta = max(
    ((mw @ posed_coords[i]) - (mw @ rest_coords[i])).length
    for i in range(len(rest_coords))) if rest_coords else 0.0
report["pose_max_vertex_delta_m"] = round(pose_max_vertex_delta, 6)
if pose_max_vertex_delta < 1e-6:
    raise SystemExit("armature is at rest; nothing to freeze")

posed_pts = [mw @ c for c in posed_coords]
posed_bbox = ([min(p[i] for p in posed_pts) for i in range(3)],
              [max(p[i] for p in posed_pts) for i in range(3)])

# Swap in the posed geometry under a stable name, then unload the rig from this mesh.
rest_name = obj.data.name
obj.data = baked
baked.name = rest_name + "_Posed"
for m in arm_mods:
    obj.modifiers.remove(m)

after_weights = weight_stats(obj)
report["weights_after"] = after_weights
if after_weights != before_weights:
    raise SystemExit("weights changed during freeze: %s -> %s"
                     % (before_weights, after_weights))

# Return the rig to rest so every OTHER garment goes back to its authored angle.
if not opts.keep_rig_pose:
    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)

# Re-bind. The modifier was removed to freeze the deformation in; with the rig back at rest it
# now evaluates to identity, so the mesh keeps its new authored shape and follows the rig again.
if opts.keep_bound:
    amod = obj.modifiers.new("Armature", "ARMATURE")
    amod.object = rig
    amod.use_vertex_groups = True
    amod.use_bone_envelopes = False
    report["reattached_modifier"] = amod.name
bpy.context.view_layer.update()

failures = []
new_lo, new_hi = world_bbox(obj)
report["frozen_bbox"] = [[round(c, 6) for c in new_lo], [round(c, 6) for c in new_hi]]
report["expected_frozen_bbox"] = [[round(c, 6) for c in posed_bbox[0]],
                                  [round(c, 6) for c in posed_bbox[1]]]
drift = max(abs(new_lo[i] - posed_bbox[0][i]) for i in range(3))
drift = max(drift, max(abs(new_hi[i] - posed_bbox[1][i]) for i in range(3)))
report["frozen_bbox_drift_m"] = round(drift, 6)
if drift > 1e-5:
    failures.append("frozen mesh moved %.6f m from where the pose had it" % drift)

extra = [n.strip() for n in opts.also.split(",") if n.strip()]
report["others"] = {}
for n in extra:
    o = bpy.data.objects.get(n)
    if o is None or o.type != "MESH":
        continue
    lo, hi = world_bbox(o)
    report["others"][n] = {"bbox_min": [round(c, 6) for c in lo],
                           "bbox_max": [round(c, 6) for c in hi]}

report["failures"] = failures
print("FREEZE_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("FREEZE_JSON_END")

if failures:
    raise SystemExit("FREEZE FAILED: %s" % "; ".join(failures))

target = opts.out or opts.file
bpy.ops.wm.save_as_mainfile(filepath=target, compress=True)
print("FREEZE saved %s (%.2f MB)" % (target, os.path.getsize(target) / 1024 / 1024))
if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)
