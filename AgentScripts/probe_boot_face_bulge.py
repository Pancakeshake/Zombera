"""How far does the BODY's foot surface bulge through the boot, and where?

`enclose_foot` tests vertices with a horizontal ray, and a ray can be met by the far wall inside a
concave notch - so a heel can poke through while every vertex reads "enclosed". This measures the
same thing the render shows: signed distance from the body's foot FACE samples to the boot surface,
per boot island, reported in the foot's own frame.

  blender --background <fitted.blend> --python AgentScripts/probe_boot_face_bulge.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M" --tag M

Read-only.
"""

import argparse
import math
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
p.add_argument("--limit", type=int, default=10)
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
_bvh_data = eq.body_bvh(body)
surface = eq.garment_fit.BodySurface(_bvh_data["verts"], _bvh_data["polys"], _bvh_data["bvh"])

for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None or surface is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    fwd, acr = foot["forward"], foot["across"]
    gi = min(range(len(groups)), key=lambda k: (anchors[k] - ankle).length)
    members = groups[gi]
    remap = {g: k for k, g in enumerate(members)}
    sub = [tuple(remap[k] for k in ply.vertices)
           for ply in boots.data.polygons if all(k in remap for k in ply.vertices)]
    bvh = BVHTree.FromPolygons([boot_pts[i] for i in members], sub, all_triangles=False)

    samples = eq.foot_face_samples(surface, foot["points"], L["centre_x"], 1.0 if tag == "L" else -1.0)
    rows = []
    for q in samples:
        loc, nor, _idx, _dist = bvh.find_nearest(q, 0.30)
        if loc is None:
            continue
        rows.append(((q - loc).dot(nor), q))
    outside = [(d, q) for d, q in rows if d > 0.0015]
    print("BULGE %s %s  samples %d  outside>1.5mm %d  worst %+.4f m"
          % (opts.tag, tag, len(rows), len(outside), max([d for d, _ in outside], default=0.0)))
    lo, hi = foot["along"]
    span = max(hi - lo, 1e-6)
    buckets = {"heel": 0, "mid": 0, "toe": 0}
    for d, q in outside:
        a = (q - ankle).dot(fwd)
        name = "heel" if a < lo + span / 3.0 else ("mid" if a < lo + 2.0 * span / 3.0 else "toe")
        buckets[name] += 1
    print("        outside by third of the foot: %s"
          % ", ".join("%s=%d" % (k, buckets[k]) for k in ("heel", "mid", "toe") if buckets[k]))
    for d, q in sorted(outside, key=lambda r: -r[0])[:opts.limit]:
        near = [i for i in members if (boot_pts[i] - q).length <= 0.03]
        nearest = min((boot_pts[i] - q).length for i in members) if members else -1.0
        print("        out %+.4f m  along %+.3f  across %+.3f  z %+.3f  boot verts <=30mm: %d  nearest %+.4f"
              % (d, (q - ankle).dot(fwd), (q - ankle).dot(acr), q.z, len(near), nearest))
