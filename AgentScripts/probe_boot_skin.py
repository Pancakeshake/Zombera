"""Where exactly is the bare foot outside the boot? Reported in the FOOT's own frame.

`probe_boot_fit.py` answers "how many foot vertices are outside". It cannot say whether they are
at the heel, under the arch, or along the inner side - and those are different problems: a heel
poking through the back of the counter is not fixed by widening the sole. This probe buckets every
outside foot vertex by its position in the foot frame so the render's pink patch can be named.

  blender --background <fitted.blend> --python AgentScripts/probe_boot_skin.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M" --tag M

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
p.add_argument("--tag", default="M")
p.add_argument("--limit", type=int, default=14)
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


body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)
boots = bpy.data.objects[opts.boots]
boot_pts, boot_polys = world(boots)
groups = eq.islands(boots.data)
anchors = [eq.centroid([boot_pts[i] for i in grp]) for grp in groups]

for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    fwd, acr = foot["forward"], foot["across"]
    # boot island nearest this ankle, with its own BVH so the other boot cannot mask a poke-through
    gi = min(range(len(groups)), key=lambda k: (anchors[k] - ankle).length)
    members = groups[gi]
    remap = {g: k for k, g in enumerate(members)}
    sub = [tuple(remap[k] for k in ply.vertices)
           for ply in boots.data.polygons if all(k in remap for k in ply.vertices)]
    bvh = BVHTree.FromPolygons([boot_pts[i] for i in members], sub, all_triangles=False)

    rows = []
    for q in foot["points"]:
        loc, normal, index, dist = bvh.find_nearest(q)
        if loc is None:
            continue
        d = (q - loc).dot(normal)
        rows.append((d, q))

    outside = [(d, q) for d, q in rows if d > 0.0015]
    inside = [d for d, _ in rows if d <= 0.0015]
    print("SKIN %s %s  island %d  foot verts %d  outside>1.5mm %d  worst %+.4f  best-inside %+.4f"
          % (opts.tag, tag, gi, len(rows), len(outside), max([d for d, _ in outside], default=0.0),
             min(inside) if inside else 0.0))

    # bucket by thirds of the foot's own length, and by height band
    lo, hi = foot["along"]
    span = max(hi - lo, 1e-6)
    buckets = {}
    for d, q in outside:
        a = (q - ankle).dot(fwd)
        w = (q - ankle).dot(acr)
        third = 0 if a < lo + span / 3.0 else (1 if a < lo + 2.0 * span / 3.0 else 2)
        name = ("heel", "mid", "toe")[third]
        buckets[name] = buckets.get(name, 0) + 1
    print("        outside by third of the foot: %s"
          % ", ".join("%s=%d" % (k, buckets[k]) for k in ("heel", "mid", "toe") if k in buckets))
    for d, q in sorted(outside, key=lambda r: -r[0])[:opts.limit]:
        print("        out %+.4f m  along %+.3f  across %+.3f  z %+.3f" % (d, (q - ankle).dot(fwd),
                                                                           (q - ankle).dot(acr), q.z))
