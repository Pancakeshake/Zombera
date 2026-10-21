"""Is the body's foot actually INSIDE the boot shell? Per-vertex, by ray from the foot's interior.

For each foot vertex p: shoot a ray through p, outward from the foot's own centroid. If that ray meets the
boot beyond p, then something (the boot) is outside p in that direction, so p is covered. A hit only
behind p would mean the boot is on the wrong side, and no hit at all means the vertex is sticking out with
nothing over it - which is exactly the pink toe that showed in the render.

The boot is a closed shell with an inner and an outer wall, and the ray only has to confirm that SOME boot
surface lies beyond p, so wall thickness does not matter.

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_boot_enclosure.py -- \
      --body UMA_Human_Male --boots Camo_boots_M --pants Camo_Pants_M
"""

import argparse
import json
import math
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Camo_boots_M")
p.add_argument("--pants", default="Camo_Pants_M")
p.add_argument("--json", default=None)
p.add_argument("--list", type=int, default=12, help="how many uncovered vertices to print")
opts = p.parse_args(args)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return out


def bvh_of(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    polys = [list(t.vertices) for t in me.polygons]
    tree = BVHTree.FromPolygons(verts, polys, all_triangles=False, epsilon=0.0)
    ev.to_mesh_clear()
    return tree


body = bpy.data.objects[opts.body]
boots = bpy.data.objects[opts.boots]
pants = bpy.data.objects.get(opts.pants)
idx_to_name = {g.index: g.name for g in body.vertex_groups}


def dominant(v):
    best, best_w = None, -1.0
    for g in v.groups:
        if g.weight > best_w:
            best, best_w = g.group, g.weight
    return idx_to_name.get(best)


tree = bvh_of(boots)
pts_boot = world_points(boots)
report = {}
for side, groups in (("L", {"LeftFoot", "LeftToeBase"}), ("R", {"RightFoot", "RightToeBase"})):
    pts = [body.matrix_world @ v.co for v in body.data.vertices if dominant(v) in groups]
    if not pts:
        report[side] = "no foot vertices"
        continue
    c = sum(pts, Vector()) / len(pts)
    covered = 0
    missed = []
    # BOTTOM-facing sole vertices are excluded: a ray from the foot's centre to one of them points almost
    # straight down, so it leaves the boot underneath the sole plate and "misses" however well the boot
    # fits. They are also never visible from a normal camera angle.
    above = [q for q in pts if q.z > 0.02]
    for q in above:
        d = q - c
        if d.length < 1e-6:
            covered += 1
            continue
        d = d.normalized()
        start = q + d * 0.0015
        hit = tree.ray_cast(start, d, 0.20)
        if hit[0] is not None:
            covered += 1
        else:
            missed.append(q)
    report[side] = {"verts_above_sole": len(above), "covered": covered,
                    "covered_pct": round(100.0 * covered / max(len(above), 1), 1),
                    "missed": len(missed)}
    missed.sort(key=lambda q: q.z)
    for q in missed[:opts.list]:
        near = min(pts_boot, key=lambda p: (p - q).length) if pts_boot else None
        extra = ""
        if near is not None:
            extra = " nearest boot vertex %.4f m away at z %.4f" % ((near - q).length, near.z)
        print("MISS %s foot vertex at (%.4f, %.4f, %.4f)%s" % (side, q.x, q.y, q.z, extra))
    print("ENCL %s foot above the sole: %d of %d covered (%.1f%%), %d exposed"
          % (side, covered, len(above), 100.0 * covered / max(len(above), 1), len(missed)))

    if pants is not None:
        pp = world_points(pants)
        cx = 0.5 * (min(q.x for q in pp) + max(q.x for q in pp))
        cuff = [q for q in pp if (q.x >= cx) == (side == "L") and q.z <= 0.14]
        if cuff:
            cc = sum(cuff, Vector()) / len(cuff)
            cov = 0
            for q in cuff:
                d = q - cc
                if d.length < 1e-6:
                    cov += 1
                    continue
                d = d.normalized()
                if tree.ray_cast(q + d * 0.0015, d, 0.20)[0] is not None:
                    cov += 1
            print("ENCL %s trouser hem: %d of %d vertices covered (%.1f%%)"
                  % (side, cov, len(cuff), 100.0 * cov / len(cuff)))
            report[side]["cuff_verts"] = len(cuff)
            report[side]["cuff_covered_pct"] = round(100.0 * cov / len(cuff), 1)

print("ENCLOSURE_JSON " + json.dumps(report))
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)


