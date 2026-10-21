"""Emit a repair sheet for the folded facets of a garment: exact vertices, positions and a suggested nudge.

The female shirt's remaining defect is authored geometry (see docs/garment-fit-quality.md, rounds 3-20): a
fold-over at the sleeve junction that survives every vertex-moving operation the pipeline has. The agreed next
step is a hand reshape, so this writes the information that makes it a two-minute job instead of an
investigation: which vertices, where they are, whether they sit on a boundary loop, and which direction and
distance would flatten the fold.

Read-only. Writes a text report.

Run:
  blender --background <blend> --python AgentScripts/report_fold_patch.py -- White_Shirt_F "A:/out/report.txt"
"""

import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt_F", "fold-patch.txt"]
name = args[0]
out_path = args[1] if len(args) > 1 else "fold-patch.txt"


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


obj = bpy.data.objects.get(name)
if obj is None:
    raise SystemExit("%s MISSING" % name)
rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
body = next(o for o in bpy.data.objects
            if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human"))
bverts, btris = evaluated(body)
bvh = BVHTree.FromPolygons(bverts, btris, all_triangles=False)
verts, tris = evaluated(obj)

# boundary edges: an edge used by exactly one face
uses = {}
for tri in tris:
    k = len(tri)
    for a in range(k):
        i, j = tri[a], tri[(a + 1) % k]
        key = (i, j) if i < j else (j, i)
        uses[key] = uses.get(key, 0) + 1
boundary_verts = set()
for (i, j), n in uses.items():
    if n == 1:
        boundary_verts.add(i)
        boundary_verts.add(j)

lines = []
lines.append("repair sheet: %s on %s" % (name, body.name))
lines.append("%d vertices, %d faces, %d boundary vertices" % (len(verts), len(tris), len(boundary_verts)))
lines.append("")
lines.append("folded facets (normal opposes the body normal):")
involved = set()
count = 0
for fi, tri in enumerate(tris):
    corner = [verts[i] for i in tri]
    a, b, c = corner[0], corner[1], corner[2]
    tn = (b - a).cross(c - a)
    if tn.length < 1e-9:
        continue
    centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
    loc, nor, _i, _d = bvh.find_nearest(centre, 1.0)
    if loc is None:
        continue
    if tn.normalized().dot(nor) < 0.0:
        count += 1
        depth = (centre - loc).length
        involved.update(tri)
        lines.append("  face %4d  centre (%+.4f, %+.4f, %+.4f)  %s" %
                     (fi, centre.x, centre.y, centre.z,
                      "on boundary" if any(v in boundary_verts for v in tri) else ""))
        lines.append("            suggest moving along body normal %+.3f,%+.3f,%+.3f by %.4f m" %
                     (nor.x, nor.y, nor.z, max(0.004, depth)))
lines.append("")
lines.append("%d faces, %d distinct vertices involved" % (count, len(involved)))
lines.append("")
lines.append("involved vertices:")
for vi in sorted(involved):
    p = verts[vi]
    loc, nor, _i, _d = bvh.find_nearest(p, 1.0)
    lines.append("  v%-5d (%+.4f, %+.4f, %+.4f)  boundary=%s  standoff=%.4f"
                 % (vi, p.x, p.y, p.z, "yes" if vi in boundary_verts else "no",
                    (p - loc).length if loc else -1.0))

text = "\n".join(lines)
with open(out_path, "w", encoding="utf-8") as fh:
    fh.write(text + "\n")
print(text)
print("WROTE %s" % out_path)
print("PROBE_DONE")
