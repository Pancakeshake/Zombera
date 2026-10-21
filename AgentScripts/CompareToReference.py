"""How close is a generated garment to the hand-equipped reference?

The hand-equipped garments in the master are the CORRECT placement - the user's own work is the baseline, not
this pipeline. This measures a build against them vertex-for-vertex, which is possible because a garment keeps
the source topology: vertex i in the build is vertex i in the reference (481 verts for both shirts).

Positions come from a JSON dump produced by DumpGarmentPoints.py run on each file separately, so no object
parenting or unit scaling is involved - see that script for why that matters.

Reported per garment:
  median / p95 / max  distance in metres between corresponding vertices
  within 5/10/20 mm   fraction that close. A garment can have a good median and a handful of badly wrong
                      vertices, and that handful is exactly what a crease looks like
  signed              median displacement along the BODY normal at the reference vertex: positive means the
                      build sits further out than the reference, negative means it is closer in / buried

Run:
  blender --background <build.blend> --python AgentScripts/CompareToReference.py -- `
      "A:/tmp/ref.json" White_Shirt_M White_Shirt_F
"""

import json
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: -- <reference.json> <object> [<object> ...]")
ref_path = args[0]
wanted = args[1:]

with open(ref_path, "r", encoding="utf-8") as fh:
    reference = json.load(fh)
print("reference: %s (%d objects: %s)" % (ref_path, len(reference), ", ".join(sorted(reference))))
print()


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = []
    for v in me.vertices:
        pts.append(mw @ v.co)
    ev.to_mesh_clear()
    return pts


def body_of(obj):
    rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
    if rig is None:
        return None
    return next((o for o in bpy.data.objects
                 if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human")), None)


for name in wanted:
    obj = bpy.data.objects.get(name)
    ref_pts = reference.get(name)
    if obj is None or ref_pts is None:
        print("%-16s MISSING (build=%s reference=%s)" % (name, obj is not None, ref_pts is not None))
        continue
    bp = world_points(obj)
    if len(bp) != len(ref_pts):
        print("%-16s TOPOLOGY DIFFERS: build %d verts, reference %d - not comparable vertex-for-vertex"
              % (name, len(bp), len(ref_pts)))
        continue
    rp = [Vector(t) for t in ref_pts]

    bvh = None
    body = body_of(obj)
    if body is not None:
        bpts = world_points(body)
        btris = [tuple(p.vertices) for p in body.data.polygons]
        bvh = BVHTree.FromPolygons(bpts, btris, all_triangles=False)

    # Remove any rigid offset before measuring. The build and the reference can sit at different places (the
    # reference was dumped from a side-by-side pair), and a constant shift would swamp the shape difference.
    raw = [(bp[i] - rp[i]) for i in range(len(bp))]
    def _med(vals):
        ordered = sorted(vals)
        return ordered[len(ordered) // 2]
    off = Vector((_med([d.x for d in raw]), _med([d.y for d in raw]), _med([d.z for d in raw])))
    rp = [rp[i] + off for i in range(len(rp))]

    dists = []
    signed = []
    for i in range(len(bp)):
        dists.append((bp[i] - rp[i]).length)
        if bvh is not None:
            loc, nor, _idx, _dd = bvh.find_nearest(rp[i], 1.0)
            if loc is not None:
                signed.append((bp[i] - rp[i]).dot(nor))
    signed.sort()

    def pct(frac):
        ordered = sorted(dists)
        return ordered[min(len(ordered) - 1, int(frac * len(ordered)))]

    within = {mm: 100.0 * sum(1 for d in dists if d <= mm / 1000.0) / len(dists) for mm in (5, 10, 20)}
    print("=" * 88)
    print("%s   %d verts compared against the hand-equipped reference" % (name, len(dists)))
    print("=" * 88)
    print("  offset removed (%+.3f, %+.3f, %+.3f)" % (off.x, off.y, off.z))
    print("  distance   median %.4f m   p95 %.4f m   max %.4f m"
          % (pct(0.5), pct(0.95), max(dists)))
    print("  within      5 mm %5.1f%%   10 mm %5.1f%%   20 mm %5.1f%%"
          % (within[5], within[10], within[20]))
    if signed:
        print("  signed     median %+.4f m along the body normal (+ = further out than the reference)"
              % signed[len(signed) // 2])
    worst = sorted(range(len(dists)), key=lambda i: -dists[i])[:5]
    for i in worst:
        print("    worst v%-4d %.4f m  build (%+.3f, %+.3f, %+.3f)  ref (%+.3f, %+.3f, %+.3f)"
              % (i, dists[i], bp[i].x, bp[i].y, bp[i].z, rp[i].x, rp[i].y, rp[i].z))
    print()

print("PROBE_DONE")
