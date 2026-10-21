"""Is the crotch membrane in the SOURCE mesh, or created by the fit?

The symptom is a sheet of fabric spanning between the two legs. Two very different causes:

  * the source model is a single skirt-like shell with no gap between the legs, in which case no fitting change
    can fix it; or
  * the source has two separate leg tubes and the projection stages pulled their inner surfaces together.

This distinguishes them the same way for both meshes: slice the garment horizontally into bands and, in each band,
report how close any vertex comes to the centreline. Two separate legs leave a GAP - nothing near the centre at
thigh height. A membrane fills it.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_crotch_gap.py -- Camo_Pants Camo_Pants_M
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["Camo_Pants", "Camo_Pants_M"]


def world_verts(name):
    obj = bpy.data.objects.get(name)
    if obj is None:
        return None
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    faces = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, faces


for name in names:
    got = world_verts(name)
    if got is None:
        print("%-14s MISSING" % name)
        continue
    pts, faces = got
    cx = sum(p.x for p in pts) / len(pts)
    zmin = min(p.z for p in pts)
    zmax = max(p.z for p in pts)
    print("=" * 92)
    print("%-14s %d verts  z %.3f .. %.3f  centre x %+.4f" % (name, len(pts), zmin, zmax, cx))
    print("=" * 92)
    print("  %-14s %7s %10s %10s %10s" % ("z band", "verts", "min |x-cx|", "gap?", "faces crossing"))
    bands = 8
    for b in range(bands):
        lo = zmin + (zmax - zmin) * b / bands
        hi = zmin + (zmax - zmin) * (b + 1) / bands
        band = [p for p in pts if lo <= p.z < hi]
        if not band:
            continue
        nearest = min(abs(p.x - cx) for p in band)
        # faces with vertices on BOTH sides of the centreline at this height = fabric spanning the gap
        crossing = 0
        for f in faces:
            vs = [pts[i] for i in f]
            zc = sum(v.z for v in vs) / len(vs)
            if not (lo <= zc < hi):
                continue
            xs = [v.x - cx for v in vs]
            if min(xs) < -0.005 and max(xs) > 0.005:
                crossing += 1
        print("  %.3f-%.3f  %7d %10.4f %10s %10d"
              % (lo, hi, len(band), nearest, "GAP" if nearest > 0.02 else "filled", crossing))
    print()
print("PROBE_DONE")
