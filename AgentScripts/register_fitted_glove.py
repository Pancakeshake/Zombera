"""Re-run the per-finger lateral registration + conform on a FITTED glove object (both hands in one mesh).

The registered preview (`register/gloves-registered.blend`) is the fit we accepted; this applies the same two
passes to the pipeline's fitted Swat glove, which has the same 477+476 topology but the Swat UVs and material,
so the result is that fit with the right texture.

    blender -b <fitted.blend> --python AgentScripts/register_fitted_glove.py -- --out <dir>
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
opts = {"out": "", "standoff": 0.006, "cap": 0.028, "knuckle": 0.15, "sample_from": 0.35,
        "render": True, "res": 900}
i = 0
while i < len(argv):
    key, i = argv[i], i + 1
    if key == "--out" and i < len(argv):
        opts["out"], i = argv[i], i + 1
    elif key == "--standoff" and i < len(argv):
        opts["standoff"], i = float(argv[i]), i + 1
    elif key == "--cap" and i < len(argv):
        opts["cap"], i = float(argv[i]), i + 1
    elif key == "--no-render":
        opts["render"] = False
if not opts["out"]:
    raise SystemExit("--out <dir> is required")
opts["out"] = opts["out"] if os.path.isabs(opts["out"]) else os.path.join("A:\\Zombera", opts["out"])

CHAINS = ("01", "02", "03", "04", "05")
THUMB = "05"
PAIRS = (("Swat_Gloves_M", "Hips", "UMA_Human_Male"), ("Swat_Gloves_F", "Hips_Female", "UMA_Human_Female"))


def smoothstep(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def seg_dist(p, a, b):
    ab = b - a
    den = ab.length_squared
    t = 0.0 if den < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / den))
    return (p - (a + ab * t)).length


def glove_bvh(glove):
    mw = glove.matrix_world
    verts = [tuple(mw @ v.co) for v in glove.data.vertices]
    polys = [tuple(p.vertices) for p in glove.data.polygons]
    return BVHTree.FromPolygons(verts, polys)


def outside_stats(bvh, pts):
    d = []
    for p in pts:
        loc, nor, idx, dist = bvh.find_nearest(p)
        if loc is None:
            continue
        d.append((p - loc).dot(nor))
    d.sort()
    if not d:
        return 0, 0, 0.0, 0.0
    return sum(1 for x in d if x > 0), len(d), d[len(d) // 2] * 1000, d[-1] * 1000


results = []
for obj_name, rig_name, body_name in PAIRS:
    glove = bpy.data.objects.get(obj_name)
    rig = bpy.data.objects.get(rig_name)
    body = bpy.data.objects.get(body_name)
    if glove is None or rig is None or body is None:
        print("REG-FIT skip %s (missing object)" % obj_name)
        continue
    if all(abs(glove.matrix_world[i2][j] - (1.0 if i2 == j else 0.0)) < 1e-6 for i2 in range(4) for j in range(4)):
        glove.matrix_world = rig.matrix_world.copy()     # mesh is in rig space; identity is the broken state
        print("REG-FIT %s: identity matrix replaced with the rig matrix" % obj_name)

    glove.hide_viewport = False
    glove.hide_set(False)
    glove.hide_render = False
    bpy.context.view_layer.update()

    dg = bpy.context.evaluated_depsgraph_get()
    be = body.evaluated_get(dg)
    bme = be.to_mesh()
    bmw = be.matrix_world
    groups = {g.index: g.name for g in body.vertex_groups}
    hand_idx = [v.index for v in body.data.vertices
                if sum(g.weight for g in v.groups if groups.get(g.group, "").startswith("LeftHand")
                       or groups.get(g.group, "").startswith("RightHand")) > 0.5]
    hand_pts = [bmw @ bme.vertices[k].co for k in hand_idx]
    before = outside_stats(glove_bvh(glove), hand_pts)

    polys = [tuple(p.vertices) for p in bme.polygons]
    bvh = BVHTree.FromPolygons([tuple(bmw @ v.co) for v in bme.vertices], polys)

    mw = glove.matrix_world.copy()
    inv = mw.inverted()
    world = [mw @ v.co for v in glove.data.vertices]
    left = [k for k, p in enumerate(world) if p.x > 0.0]
    right = [k for k, p in enumerate(world) if p.x <= 0.0]
    moved = [0.0] * len(world)

    for side, idx in (("Left", left), ("Right", right)):
        digit = {}
        for chain in CHAINS:
            pb = [rig.pose.bones.get("%sHandFinger%s_%02d" % (side, chain, k)) for k in (1, 2, 3)]
            if any(p is None for p in pb):
                continue
            base = rig.matrix_world @ pb[0].head
            tip = rig.matrix_world @ pb[2].tail
            digit[chain] = {"segs": [(rig.matrix_world @ p.head, rig.matrix_world @ p.tail) for p in pb],
                            "base": base, "axis": (tip - base).normalized(), "len": (tip - base).length}
        # assignment within this side
        assign = {}
        for k in idx:
            p = world[k]
            best = (1e9, None)
            for chain, d in digit.items():
                for a, b in d["segs"]:
                    dd = seg_dist(p, a, b)
                    if dd < best[0]:
                        best = (dd, chain)
            assign[k] = best[1]
        for chain, d in digit.items():
            if chain == THUMB:
                continue
            ks = [k for k in idx if assign.get(k) == chain]
            if len(ks) < 10:
                continue
            offs = []
            for k in ks:
                p = world[k]
                da = (p - d["base"]).dot(d["axis"])
                u = da / max(1e-6, d["len"])
                if u < opts["sample_from"]:
                    continue
                offs.append((p - d["base"]) - d["axis"] * da)
            if not offs:
                continue
            offset = sum(offs, Vector()) / len(offs)
            for k in ks:
                p = world[k]
                da = (p - d["base"]).dot(d["axis"])
                u = da / max(1e-6, d["len"])
                f = smoothstep((u - opts["knuckle"]) / (1.0 - opts["knuckle"]))
                if f <= 0.0:
                    continue
                step = -offset * f
                world[k] = p + step
                moved[k] += step.length
            print("REG-FIT %s %s finger %s: shift (%+.1f, %+.1f, %+.1f) mm on %d verts"
                  % (obj_name, side, chain, offset.x * 1000, offset.y * 1000, offset.z * 1000, len(ks)))

        pushed = 0
        for k in idx:
            p = world[k]
            hit = bvh.find_nearest(p)
            if hit is None or hit[0] is None:
                continue
            loc, nor, _, _ = hit
            if (p - loc).dot(nor) >= opts["standoff"]:
                continue
            step = (loc + nor * opts["standoff"]) - p
            if step.length > opts["cap"]:
                step = step.normalized() * opts["cap"]
            world[k] = p + step
            moved[k] += step.length
            pushed += 1
        print("REG-FIT %s %s conform: %d verts pushed" % (obj_name, side, pushed))

    for k, v in enumerate(glove.data.vertices):
        v.co = inv @ world[k]
    glove.data.update()
    after = outside_stats(glove_bvh(glove), hand_pts)
    print("REG-FIT %s: outside %d/%d (%.1f%%) -> %d/%d (%.1f%%)  median %+.1f -> %+.1f  max %+.1f -> %+.1f mm"
          % (obj_name, before[0], before[1], 100.0 * before[0] / before[1],
             after[0], after[1], 100.0 * after[0] / after[1], before[2], after[2], before[3], after[3]))
    results.append({"object": obj_name, "before": before, "after": after,
                    "moved_verts": sum(1 for m in moved if m > 1e-5),
                    "max_move_mm": round(max(moved) * 1000, 2)})

out_blend = os.path.join(opts["out"], "fitted-registered.blend")
os.makedirs(opts["out"], exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
print("REG-FIT SAVED %s" % out_blend)
with open(os.path.join(opts["out"], "register-fitted.json"), "w", encoding="utf-8") as fh:
    json.dump({"source": bpy.data.filepath, "saved": out_blend, "results": results}, fh, indent=2)
print("REG-FIT DONE")

