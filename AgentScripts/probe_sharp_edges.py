"""Find sharp edges in a mesh: the modelled seams/creases a smoother has to fight.

A welded mesh can still carry a hard crease (a high dihedral angle) where two panels meet. If the source
garment has one at the sleeve-to-torso line, then the residual folds there are AUTHORED, and smoothing them
away means altering the garment rather than fixing the fit.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_sharp_edges.py -- White_Shirt
"""

import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt"]
THRESHOLD = 40.0


def normals_of(mesh, mw):
    out = []
    for poly in mesh.polygons:
        pts = [mw @ mesh.vertices[i].co for i in poly.vertices]
        n = (pts[1] - pts[0]).cross(pts[2] - pts[0])
        out.append(n.normalized() if n.length > 1e-12 else Vector((0.0, 0.0, 0.0)))
    return out


for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("%s MISSING" % name)
        continue
    mw = obj.matrix_world
    mesh = obj.data
    normals = normals_of(mesh, mw)

    edge_faces = {}
    for fi, poly in enumerate(mesh.polygons):
        verts = list(poly.vertices)
        for a in range(len(verts)):
            i, j = verts[a], verts[(a + 1) % len(verts)]
            key = (i, j) if i < j else (j, i)
            edge_faces.setdefault(key, []).append(fi)

    pts = [mw @ v.co for v in mesh.vertices]
    zs = [p.z for p in pts]
    zlo, zhi = min(zs), max(zs)
    sharp = []
    for (i, j), faces in edge_faces.items():
        if len(faces) != 2:
            continue
        a, b = normals[faces[0]], normals[faces[1]]
        if a.length < 0.5 or b.length < 0.5:
            continue
        ang = math.degrees(a.angle(b))
        if ang >= THRESHOLD:
            mid = (pts[i] + pts[j]) / 2
            sharp.append((ang, mid, i, j))
    sharp.sort(key=lambda t: -t[0])

    print("=" * 88)
    print("%s: %d faces, %d edges, %d with dihedral >= %.0f deg"
          % (name, len(mesh.polygons), len(edge_faces), len(sharp), THRESHOLD))
    print("=" * 88)
    for ang, mid, i, j in sharp[:15]:
        frac = (mid.z - zlo) / max(1e-6, zhi - zlo)
        print("    %5.1f deg at (%+.3f, %+.3f, %+.3f)  z=%.0f%%" % (ang, mid.x, mid.y, mid.z, 100 * frac))

    # how does that compare with the garment once fitted?
    print()
print("PROBE_DONE")
