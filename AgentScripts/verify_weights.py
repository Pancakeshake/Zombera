"""Is the garment weighted PERFECTLY? Two kinds of check, because only the second kind can fail loudly.

STATIC checks catch the mistakes that look fine in a viewport: unweighted vertices (they collapse to the
armature origin the moment anything animates), more influences than the engine budget (Unity's default is
4 and it silently DROPS the overflow, which can drop the right bones), weights that do not sum to 1 (the
mesh shrinks toward the origin), and groups naming bones the rig does not have.

DYNAMIC checks are the real proof, and they are the reason this script exists. Perfect weights mean one
thing: when the skeleton moves, the garment moves WITH THE SKIN at the same place. So for each test bone
the rig is posed, the depsgraph is evaluated, and two numbers are measured against the deformed body:

  * CLEARANCE DRIFT -- the distance from each garment vertex to the nearest body surface, compared with
    its value in the rest pose. Correct weights keep this roughly constant. If the garment sinks into the
    body when an arm bends, the drift goes negative and no static check would ever have said so.
  * DISPLACEMENT MATCH -- how far each garment vertex moves versus how far the body vertex nearest to it
    in the rest pose moved. Identical weights give ~0. This is the direct measure of "does it follow".

A rig carrying an Action overrides any pose set on it (the action re-imposes frame values on every
evaluation), so the action is unlinked first -- otherwise every pose measures as identity and the whole
test passes vacuously.

Usage:
    blender --background --factory-startup --python verify_weights.py --
        --blend <blend> --garment Shirt --body UMA_Human_Male [--rig Hips]
        [--bones LeftArm,RightArm,Spine,Head,LeftUpLeg] [--angle 35] [--limit 4] [--out <dir>]
"""
import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Quaternion, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="verify_weights")
p.add_argument("--blend", required=True)
p.add_argument("--garment", required=True)
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--rig", default="Hips")
p.add_argument("--bones", default="LeftArm,RightArm,Spine,Head,LeftUpLeg,RightUpLeg")
p.add_argument("--angle", type=float, default=35.0)
p.add_argument("--limit", type=int, default=4)
p.add_argument("--out", default=None)
opts = p.parse_args(raw)

if opts.out:
    os.makedirs(opts.out, exist_ok=True)


def say(t):
    print(t, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.blend)
g = bpy.data.objects.get(opts.garment)
body = bpy.data.objects.get(opts.body)
rig = bpy.data.objects.get(opts.rig)
if g is None or body is None or rig is None:
    raise SystemExit("need garment %r, body %r, rig %r" % (opts.garment, opts.body, opts.rig))

say("VW garment=%s verts=%d faces=%d" % (g.name, len(g.data.vertices), len(g.data.polygons)))
say("VW rig=%s bones=%d  body=%s verts=%d" % (rig.name, len(rig.data.bones), body.name,
                                               len(body.data.vertices)))

# ---------------------------------------------------------------- STATIC ----
bones = {b.name for b in rig.data.bones}
hist, unweighted, sums = {}, 0, []
for v in g.data.vertices:
    live = [gr for gr in v.groups if gr.weight > 1e-6]
    if not live:
        unweighted += 1
        continue
    hist[len(live)] = hist.get(len(live), 0) + 1
    sums.append(sum(gr.weight for gr in live))
sums.sort()
over = sum(n for k, n in hist.items() if k > opts.limit)
dangling = sorted({gr.name for gr in g.vertex_groups} - bones)
armmods = [m for m in g.modifiers if m.type == "ARMATURE"]

say("VW STATIC groups=%d  unweighted=%d/%d  max_influences=%d  over_%d=%d"
    % (len(g.vertex_groups), unweighted, len(g.data.vertices),
       max(hist) if hist else 0, opts.limit, over))
say("VW STATIC influences/vertex: %s" % ", ".join("%d->%d" % (k, hist[k]) for k in sorted(hist)))
if sums:
    say("VW STATIC weight sum: min=%.5f p05=%.5f median=%.5f p95=%.5f max=%.5f"
        % (sums[0], sums[int(len(sums) * 0.05)], sums[len(sums) // 2],
           sums[int(len(sums) * 0.95)], sums[-1]))
say("VW STATIC parent=%s armature_modifiers=%s target=%s"
    % (g.parent.name if g.parent else None, len(armmods),
       armmods[0].object.name if armmods and armmods[0].object else None))
if dangling:
    say("VW STATIC WARNING %d group(s) name no bone: %s" % (len(dangling), dangling[:8]))

static_ok = (unweighted == 0 and over == 0 and not dangling
             and len(armmods) == 1 and g.parent is rig
             and sums and abs(sums[0] - 1.0) < 1e-3 and abs(sums[-1] - 1.0) < 1e-3)
say("VW STATIC VERDICT %s" % ("PASS" if static_ok else "FAIL"))

# --------------------------------------------------------------- DYNAMIC ----
# A rig Action re-imposes itself on every evaluation, so unlink it or every pose measures as identity.
if rig.animation_data and rig.animation_data.action:
    say("VW unlinking action %r (it would override every pose)" % rig.animation_data.action.name)
    rig.animation_data.action.use_fake_user = True
    rig.animation_data.action = None


def bvh_of(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    polys = [list(pp.vertices) for pp in me.polygons]
    tree = BVHTree.FromPolygons(verts, polys, all_triangles=False, epsilon=0.0)
    ev.to_mesh_clear()
    return tree, verts, polys


def deformed(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    out = [ob.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return out


def clear_pose():
    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()


clear_pose()
tree0, body0, polys0 = bvh_of(body)
g0 = deformed(g)
if len(g0) != len(g.data.vertices):
    raise SystemExit("garment evaluated to %d verts, mesh has %d" % (len(g0), len(g.data.vertices)))

# Nearest body SURFACE (for clearance) and nearest body VERTEX (for displacement matching).
# The vertex is taken from the face the BVH already returned rather than by scanning all 3328 body
# vertices per garment vertex -- that scan is 10M distance tests per pose and buys nothing.
nearest = []
for q in g0:
    loc, nrm, idx, dist = tree0.find_nearest(q)
    bv = -1
    if idx is not None and idx < len(polys0) and polys0[idx]:
        bv = min(polys0[idx], key=lambda i: (body0[i] - q).length_squared)
    nearest.append((bv, dist if loc is not None else None))
say("VW baseline: garment %d verts, mean clearance %.5f m"
    % (len(g0), sum(d for _, d in nearest if d is not None) / max(1, len(nearest))))

# The REST clearance distribution matters, because "N vertices within 1 mm of the body" only means
# penetration if they were further away before the pose. Without this baseline the posed counts below
# cannot be told apart from a garment that was already sitting on the skin.
_ds = sorted(d for _, d in nearest if d is not None)
_low = [i for i, (_bv, d) in enumerate(nearest) if d is not None and d < 0.002]
say("VW baseline clearance: min=%.5f p05=%.5f median=%.5f max=%.5f | verts within 2 mm of body = %d"
    % (_ds[0], _ds[int(len(_ds) * 0.05)], _ds[len(_ds) // 2], _ds[-1], len(_low)))
if _low:
    _z = [g0[i].z for i in _low]
    _x = [abs(g0[i].x) for i in _low]
    say("VW   those verts sit at z %.3f..%.3f, |x| %.3f..%.3f"
        % (min(_z), max(_z), min(_x), max(_x)))

results = []
for bone in [b.strip() for b in opts.bones.split(",") if b.strip()]:
    if bone not in rig.pose.bones:
        say("VW SKIP %r not a bone on %r" % (bone, rig.name))
        continue
    clear_pose()
    pb = rig.pose.bones[bone]
    pb.rotation_mode = "QUATERNION"
    axis = Vector((0.0, 1.0, 0.0))
    pb.rotation_quaternion = Quaternion(axis, math.radians(opts.angle))
    bpy.context.view_layer.update()

    tree1, body1, _polys1 = bvh_of(body)
    g1 = deformed(g)

    drifts, dispmatch, sank, pushed_in = [], [], 0, 0
    for i, q in enumerate(g1):
        loc, nrm, idx, dist = tree1.find_nearest(q)
        d0 = nearest[i][1]
        if d0 is not None and dist is not None:
            drifts.append(dist - d0)
            if dist < 0.002:
                sank += 1
                # Only counts as WEIGHT-induced penetration if it moved CLOSER than it already was.
                if dist - d0 < -0.002:
                    pushed_in += 1
        bv = nearest[i][0]
        if bv >= 0:
            dispmatch.append(((g1[i] - g0[i]) - (body1[bv] - body0[bv])).length)

    drifts.sort()
    dispmatch.sort()
    n = len(drifts)
    rec = {
        "bone": bone, "angle": opts.angle,
        "clearance_drift_mean": round(sum(drifts) / max(1, n), 5),
        "clearance_drift_min": round(drifts[0], 5) if drifts else None,
        "clearance_drift_p05": round(drifts[int(n * 0.05)], 5) if drifts else None,
        "penetrating": sank,
        "pushed_into_body": pushed_in,
        "dispmatch_median": round(dispmatch[len(dispmatch) // 2], 5) if dispmatch else None,
        "dispmatch_p95": round(dispmatch[int(len(dispmatch) * 0.95)], 5) if dispmatch else None,
        "dispmatch_max": round(dispmatch[-1], 5) if dispmatch else None,
    }
    results.append(rec)
    say("VW POSE %-12s %3.0f deg | clearance drift mean=%+.5f p05=%+.5f min=%+.5f | "
        "near_body=%d pushed_in=%d | displacement mismatch median=%.5f p95=%.5f max=%.5f"
        % (bone, opts.angle, rec["clearance_drift_mean"], rec["clearance_drift_p05"],
           rec["clearance_drift_min"], sank, pushed_in, rec["dispmatch_median"] or 0.0,
           rec["dispmatch_p95"] or 0.0, rec["dispmatch_max"] or 0.0))

clear_pose()
if results:
    worst_drift = min(r["clearance_drift_min"] for r in results)
    worst_p95 = max(r["dispmatch_p95"] or 0.0 for r in results)
    total_sank = sum(r["pushed_into_body"] for r in results)
    say("VW DYNAMIC VERDICT worst_clearance_drift=%+.5f m  worst_dismatch_p95=%.5f m  "
        "pushed_into_body_total=%d over %d poses" % (worst_drift, worst_p95, total_sank, len(results)))

if opts.out:
    with open(os.path.join(opts.out, "verify-weights.json"), "w", encoding="utf-8") as fh:
        json.dump({"blend": opts.blend, "garment": opts.garment, "static_ok": static_ok,
                   "unweighted": unweighted, "over_limit": over, "dangling": dangling,
                   "poses": results}, fh, indent=2)
    say("VW wrote %s" % os.path.join(opts.out, "verify-weights.json"))
print("DONE_VERIFY_WEIGHTS")
