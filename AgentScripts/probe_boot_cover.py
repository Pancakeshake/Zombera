"""Which garment is visible where: radial profile of leg / boot / trousers, plus a first-hit ray test.

Answers "does the boot cover the trouser leg, or does the trouser cover the boot?" from the leg's BONE
axis, with the two boots measured separately so a ray cannot hit the other foot.

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_boot_cover.py -- \
      --body UMA_Human_Male --boots Camo_boots_M --pants Camo_Pants_M --top 0.36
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
p.add_argument("--rig", default="")
p.add_argument("--boots", default="Camo_boots_M")
p.add_argument("--pants", default="Camo_Pants_M")
p.add_argument("--top", type=float, default=0.38)
p.add_argument("--step", type=float, default=0.02)
p.add_argument("--rays", type=int, default=48)
p.add_argument("--reach", type=float, default=0.22)
p.add_argument("--sides", default="L,R")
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


def bvh_of(obj, keep=None):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    polys = []
    for t in me.polygons:
        vs = list(t.vertices)
        if keep is not None and not all(keep[i] for i in vs):
            continue
        polys.append(vs)
    tree = BVHTree.FromPolygons(verts, polys, all_triangles=False, epsilon=0.0)
    ev.to_mesh_clear()
    return tree


def islands(me):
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


body = bpy.data.objects[opts.body]
boots = bpy.data.objects[opts.boots]
pants = bpy.data.objects.get(opts.pants)

# --- leg axis from the rig's own bones -------------------------------------------------------------
rig = bpy.data.objects.get(opts.rig) if opts.rig else None
if rig is None:
    rigs = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else (rigs[0] if rigs else None)
print("axis rig=%s" % (rig.name if rig else None))


def bone_head(name):
    if rig is None:
        return None
    b = rig.data.bones.get(name)
    return rig.matrix_world @ b.head_local if b else None


axes = {}
for side, leg, foot in (("L", "LeftLeg", "LeftFoot"), ("R", "RightLeg", "RightFoot")):
    knee, ankle = bone_head(leg), bone_head(foot)
    axes[side] = {"knee": knee, "ankle": ankle}
    print("axis %s knee=%s ankle=%s" % (side, knee, ankle))

# --- boots split by side ---------------------------------------------------------------------------
boot_pts = world_points(boots)
comps = islands(boots.data)
anchor = {}
for gi, comp in enumerate(comps):
    c = sum((boot_pts[i] for i in comp), Vector()) / len(comp)
    anchor[gi] = c
big = sorted(comps, key=len, reverse=True)[:2]
big_c = [anchor[comps.index(c)] for c in big]
side_of_boot = {}
for gi, comp in enumerate(comps):
    side_of_boot[gi] = "L" if min(big_c, key=lambda a: (anchor[gi] - a).length).x >= 0 else "R"
print("boot islands: %s -> %s" % ([len(c) for c in comps],
                                  [side_of_boot[i] for i in range(len(comps))]))

trees = {}
vertex_side = [None] * len(boots.data.vertices)
for side in ("L", "R"):
    keep = [False] * len(boots.data.vertices)
    for gi, comp in enumerate(comps):
        if side_of_boot[gi] != side:
            continue
        for i in comp:
            keep[i] = True
            vertex_side[i] = side
    trees[side] = bvh_of(boots, keep)

pants_tree = bvh_of(pants) if pants else None
pants_pts = world_points(pants) if pants else []
body_pts = world_points(body)
body_cx = 0.5 * (min(q.x for q in body_pts) + max(q.x for q in body_pts))
body_side = ["L" if q.x >= body_cx else "R" for q in body_pts]


def axis_at(side, z):
    a = axes[side]
    knee, ankle = a["knee"], a["ankle"]
    if knee is None or ankle is None:
        return None
    if z >= ankle.z:
        t = (z - ankle.z) / max(knee.z - ankle.z, 1e-6)
        return ankle + (knee - ankle) * t
    # below the ankle the foot runs forward, so the shaft's centre is the ankle itself
    return Vector((ankle.x, ankle.y, z))


print("RPT side  z    body_r boot_r pants_r  no_boot pants_inside%  boot-pants mm")
report = {}
for side in [s for s in opts.sides.split(",") if s]:
    rows = []
    z = 0.01
    while z <= opts.top + 1e-9:
        ax = axis_at(side, z)
        if ax is None:
            z += opts.step
            continue
        band = [q for q, s in zip(body_pts, body_side) if s == side and abs(q.z - z) <= 0.015]
        body_r = max([((q.x - ax.x) ** 2 + (q.y - ax.y) ** 2) ** 0.5 for q in band] or [0.0])

        near_boot = [q for q, s in zip(boot_pts, vertex_side)
                     if s == side and abs(q.z - z) <= 0.02]
        near_pants = [q for q in pants_pts
                      if ((q.x >= body_cx) == (side == "L")) and abs(q.z - z) <= 0.02]
        boot_r = max([((q.x - ax.x) ** 2 + (q.y - ax.y) ** 2) ** 0.5 for q in near_boot] or [0.0])
        pants_r = max([((q.x - ax.x) ** 2 + (q.y - ax.y) ** 2) ** 0.5 for q in near_pants] or [0.0])

        no_boot = 0
        pants_inside = 0
        for k in range(opts.rays):
            a = 2.0 * math.pi * k / opts.rays
            d = Vector((math.cos(a), math.sin(a), 0.0))
            hb = trees[side].ray_cast(ax, d, opts.reach)
            hp = pants_tree.ray_cast(ax, d, opts.reach) if pants_tree else (None, None, None, None)
            db = hb[3] if hb[0] is not None else None
            dp = hp[3] if hp[0] is not None else None
            if db is None:
                no_boot += 1
            # a ray cast OUTWARD from the leg axis meets the surface nearer the axis first, so "the
            # trousers were hit first" means the trousers are INSIDE the boot - which is the good case.
            if dp is not None and db is not None and dp < db:
                pants_inside += 1
        rows.append({"z": round(z, 3), "axis": [round(ax.x, 4), round(ax.y, 4)],
                     "body_r": round(body_r, 4), "boot_r": round(boot_r, 4),
                     "pants_r": round(pants_r, 4), "rays_no_boot": no_boot,
                     "pants_inside_pct": round(100.0 * pants_inside / opts.rays, 1),
                     "boot_outside_pants_mm": round((boot_r - pants_r) * 1000.0, 1)})
        z += opts.step
    report[side] = rows
    for r in rows:
        print("RPT %s  %.2f  %.4f %.4f %.4f   %2d      %5.1f        %+8.1f"
              % (side, r["z"], r["body_r"], r["boot_r"], r["pants_r"],
                 r["rays_no_boot"], r["pants_inside_pct"], r["boot_outside_pants_mm"]))

if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    print("WROTE", opts.json)

