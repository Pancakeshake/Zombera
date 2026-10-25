"""Measure whether a fitted boot actually fits the foot it is worn on, and whether the trousers
it covers are inside it.

The fit's own checks ask only "is every GARMENT vertex outside the body" and "is the shell outside
by more than 2 mm". Neither can see a sole that is 13 cm past the toe, a shaft that is behind the
ankle, or a trouser leg that pokes through the boot. This probe answers those three directly, in
the foot's own frame.

  blender --background <fitted.blend> --python AgentScripts/probe_boot_fit.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M" --pants "Swat Pants_M" --tag M

Read-only.
"""

import argparse
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Swat Boots_M")
p.add_argument("--pants", default="")
p.add_argument("--tag", default="M")
opts = p.parse_args(args)


def world(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


def pct(values, q):
    if not values:
        return 0.0
    ordered = sorted(values)
    return ordered[min(len(ordered) - 1, int(q * (len(ordered) - 1)))]


body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)
boots = bpy.data.objects[opts.boots]
boot_pts, boot_polys = world(boots)
bvh = BVHTree.FromPolygons(boot_pts, boot_polys, all_triangles=False)

pants = bpy.data.objects.get(opts.pants) if opts.pants else None
pants_pts = world(pants)[0] if pants is not None else []

groups = eq.islands(boots.data)
anchors = [eq.centroid([boot_pts[i] for i in grp]) for grp in groups[:2]]


def signed(point):
    loc, normal, index, dist = bvh.find_nearest(point)
    if loc is None:
        return 1e9
    return (point - loc).dot(normal)


for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    fwd, acr = foot["forward"], foot["across"]
    # the boot island nearest this foot's ankle
    cand = [(anchors[gi] - ankle).length for gi in range(len(groups))]
    gi = min(range(len(cand)), key=lambda k: cand[k])
    gp = [boot_pts[i] for i in groups[gi]]
    ge = eq.extents(gp)
    z_lo, z_hi = ge[4], ge[5]
    sole = [q for q in gp if q.z <= z_lo + 0.14 * (z_hi - z_lo)] or gp
    along = [(q - ankle).dot(fwd) for q in sole]
    wide = [(q - ankle).dot(acr) for q in sole]
    boot_len = max(along) - min(along)
    boot_wid = max(wide) - min(wide)
    span_lo, span_hi = min(along), max(along)
    foot_lo, foot_hi = foot["along"]
    want_len = foot["sole_along"] * 1.12
    want_wid = foot["sole_across"] * 1.24
    shaft = [q for q in gp if q.z >= z_lo + 0.55 * (z_hi - z_lo)]
    shaft_c = eq.centroid(shaft) if shaft else ankle
    shaft_along = (shaft_c - ankle).dot(fwd)
    shaft_across = (shaft_c - ankle).dot(acr)

    foot_out = [signed(q) for q in foot["points"]]
    outside = [d for d in foot_out if d > 0.002]
    pants_signed = []
    if pants_pts:
        for q in pants_pts:
            if q.z > z_hi - 0.005 or q.z < z_lo - 0.02:
                continue
            if abs(q.x - shaft_c.x) > 0.35 or abs(q.y - shaft_c.y) > 0.35:
                continue
            pants_signed.append(signed(q))
    pants_out = [d for d in pants_signed if d > 0.002]
    print("BOOTFIT %s %s  sole_len %.4f (want %.4f)  sole_wid %.4f (want %.4f)  "
          "toe_over %+.4f  heel_over %+.4f"
          % (opts.tag, tag, boot_len, want_len, boot_wid, want_wid,
             span_hi - foot_hi, foot_lo - span_lo))
    print("        shaft_along %+.4f  shaft_across %+.4f  sole_bottom %+.4f  foot_zmin %+.4f"
          % (shaft_along, shaft_across, min(q.z for q in sole), foot["z_min"]))
    print("        foot_inside: outside %d / %d  worst_outside %+.4f  nearest %+.4f"
          % (len(outside), len(foot_out), max(outside) if outside else 0.0,
             pct(foot_out, 0.05)))
    if pants_signed:
        print("        pants_at_boot: outside %d / %d  worst_outside %+.4f  p95 %+.4f  nearest %+.4f"
              % (len(pants_out), len(pants_signed), max(pants_out) if pants_out else 0.0,
                 pct(pants_signed, 0.95), pct(pants_signed, 0.05)))
