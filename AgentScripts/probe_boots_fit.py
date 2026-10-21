"""Measure how a fitted pair of boots sits on a body's feet, and whether it covers a trouser cuff.

Read-only. Reports, per side:
  * the body foot (vertices dominated by LeftFoot/LeftToeBase etc.)
  * the boot island that belongs to that foot: bounds, shaft top z, and the radial gap between the
    leg and the boot at a set of heights
  * the trouser vertices at each height: are they inside the boot's own surface?

"inside the boot" is answered with a winding-number style ray test along +X and +Y: a closed shell is
entered an odd number of times. The boot is a shell with an inner wall, so an odd hit count means the
sample sits in the boot's wall cavity, which is where a tucked trouser cuff should be.

  blender --background <file.blend> --python AgentScripts/probe_boots_fit.py -- \
      --body UMA_Human_Male --boots Camo_boots_M --pants Camo_Pants_M
"""

import argparse
import json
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
p.add_argument("--left-groups", default="LeftFoot,LeftToeBase")
p.add_argument("--right-groups", default="RightFoot,RightToeBase")
p.add_argument("--json", default=None)
opts = p.parse_args(args)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return out


def islands(obj):
    me = obj.data
    adj = [[] for _ in me.vertices]
    for e in me.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(me.vertices)
    comps = []
    for s in range(len(me.vertices)):
        if seen[s]:
            continue
        stack = [s]
        seen[s] = True
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if not seen[n]:
                    seen[n] = True
                    stack.append(n)
        comps.append(comp)
    return comps


def extents(pts):
    return ([min(q[i] for q in pts) for i in range(3)],
            [max(q[i] for q in pts) for i in range(3)])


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


def hits(tree, origin, direction):
    """Count surface crossings along a ray, so inside/outside is a parity test."""
    n = 0
    start = Vector(origin)
    for _ in range(64):
        loc, nor, idx, dist = tree.ray_cast(start, direction, 6.0)
        if loc is None:
            break
        n += 1
        start = loc + direction * 1e-4
    return n


def radial_gap(pts, axis_x, axis_y, z):
    """Largest horizontal distance from the leg axis among points within 8 mm of height z."""
    near = [q for q in pts if abs(q.z - z) <= 0.008]
    if not near:
        return None
    return max(((q.x - axis_x) ** 2 + (q.y - axis_y) ** 2) ** 0.5 for q in near)


body = bpy.data.objects[opts.body]
boots = bpy.data.objects[opts.boots]
pants = bpy.data.objects.get(opts.pants)

report = {"body": body.name, "boots": boots.name, "pants": pants.name if pants else None}

idx_to_name = {g.index: g.name for g in body.vertex_groups}


def dominant_group(v):
    best, best_w = None, -1.0
    for g in v.groups:
        if g.weight > best_w:
            best, best_w = g.group, g.weight
    return idx_to_name.get(best)


bpts = world_points(body)
pants_pts = world_points(pants) if pants else []
boot_pts = world_points(boots)

feet = {}
for side, groups in (("L", opts.left_groups), ("R", opts.right_groups)):
    wanted = {n.strip() for n in groups.split(",")}
    pts = [body.matrix_world @ v.co for v in body.data.vertices
           if dominant_group(v) in wanted]
    lo, hi = extents(pts)
    feet[side] = {"n": len(pts), "lo": lo, "hi": hi,
                  "centre": [(lo[i] + hi[i]) / 2 for i in range(3)]}

comps = sorted(islands(boots), key=len, reverse=True)
report["islands"] = [len(c) for c in comps]
boot_sides = []
for comp in comps[:2]:
    pts = [boot_pts[i] for i in comp]
    cx = sum(q.x for q in pts) / len(pts)
    boot_sides.append(("L" if cx >= 0 else "R", comp, pts))

tree = bvh_of(boots)

report["feet"] = {}
for side, info in feet.items():
    lo, hi = info["lo"], info["hi"]
    report["feet"][side] = {
        "verts": info["n"],
        "bbox": [[round(c, 4) for c in lo], [round(c, 4) for c in hi]],
        "length_y": round(hi[1] - lo[1], 4),
        "width_x": round(hi[0] - lo[0], 4),
        "height_z": round(hi[2] - lo[2], 4),
    }

report["boots"] = {}
report["pants"] = {}
for side, comp, pts in boot_sides:
    lo, hi = extents(pts)
    foot = feet[side]
    fl, fh = foot["lo"], foot["hi"]
    # foot axis: its own horizontal centre
    fx = (fl[0] + fh[0]) / 2
    fy = (fl[1] + fh[1]) / 2
    row = {
        "verts": len(comp),
        "bbox": [[round(c, 4) for c in lo], [round(c, 4) for c in hi]],
        "size": [round(hi[i] - lo[i], 4) for i in range(3)],
        "top_z": round(hi[2], 4),
        "bottom_z": round(lo[2], 4),
        "sole_len_vs_foot": round((hi[1] - lo[1]) / max(fh[1] - fl[1], 1e-6), 3),
        "width_vs_foot": round((hi[0] - lo[0]) / max(fh[0] - fl[0], 1e-6), 3),
        "height_vs_foot": round((hi[2] - lo[2]) / max(fh[2] - fl[2], 1e-6), 3),
    }
    # how exposed is the foot? sample its vertices against the boot shell
    foot_pts = [body.matrix_world @ v.co for v in body.data.vertices
                if dominant_group(v) in {n.strip() for n in
                                         (opts.left_groups if side == "L" else opts.right_groups).split(",")}]
    inside = 0
    for q in foot_pts:
        if hits(tree, q, Vector((1.0, 0.0, 0.0))) % 2 == 1:
            inside += 1
    row["foot_verts_inside_boot"] = "%d of %d" % (inside, len(foot_pts))
    row["foot_covered_pct"] = round(100.0 * inside / max(len(foot_pts), 1), 1)

    # radial profile: leg vs boot at a ladder of heights up the shaft
    ladder = []
    z = lo[2] + 0.02
    while z < hi[2] + 0.001:
        leg_r = radial_gap(foot_pts, fx, fy, z) if z <= fh[2] else None
        boot_r = radial_gap(pts, fx, fy, z)
        ladder.append({"z": round(z, 3),
                       "leg_r": None if leg_r is None else round(leg_r, 4),
                       "boot_r": None if boot_r is None else round(boot_r, 4)})
        z += 0.04
    row["radial_ladder"] = ladder
    report["boots"][side] = row

    if pants_pts:
        # the trouser leg on this side: same sign of x, and below the knee
        prows = [q for q in pants_pts if (q.x >= 0) == (side == "L") and q.z < 0.55]
        if prows:
            plo, phi = extents(prows)
            cuff_z = plo[2]
            at_cuff = [q for q in prows if q.z <= cuff_z + 0.02]
            cuff_r = max(((q.x - fx) ** 2 + (q.y - fy) ** 2) ** 0.5 for q in at_cuff)
            boot_at_cuff = radial_gap(pts, fx, fy, cuff_z)
            inside_pants = sum(1 for q in at_cuff
                               if hits(tree, q, Vector((1.0, 0.0, 0.0))) % 2 == 1)
            report["pants"][side] = {
                "verts": len(prows),
                "cuff_z": round(cuff_z, 4),
                "cuff_radius": round(cuff_r, 4),
                "boot_radius_at_cuff_z": None if boot_at_cuff is None else round(boot_at_cuff, 4),
                "boot_top_z": round(hi[2], 4),
                "cuff_below_boot_top_mm": round((hi[2] - cuff_z) * 1000.0, 1),
                "cuff_verts_inside_boot": "%d of %d" % (inside_pants, len(at_cuff)),
                "cuff_verts_inside_pct": round(100.0 * inside_pants / max(len(at_cuff), 1), 1),
            }

print("BOOTS_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("BOOTS_JSON_END")
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
