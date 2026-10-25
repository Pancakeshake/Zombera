"""Report face-winding consistency and normal agreement for mesh objects.

    blender -b <blend> --python AgentScripts/helmet/probe_winding.py -- "Swat Helmet" "Swat Helmet_decision"

A shell whose faces are not consistently wound bakes inverted tangent-space normals wherever they flip, and
that is exactly what a "NORMAL" bake reads if the source surface is inside-out there: measured 16.7% of the
shaded texels came back with a tilt over 75 degrees.
"""

import sys

import bpy
import numpy as np

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else []

for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("WINDING %-24s MISSING" % name)
        continue
    me = obj.data
    co = np.array([tuple(v.co) for v in me.vertices], dtype=np.float64)
    cen = co.mean(axis=0)
    nrm = np.array([tuple(p.normal) for p in me.polygons], dtype=np.float64)
    ctr = np.array([tuple(p.center) for p in me.polygons], dtype=np.float64)
    d = np.einsum("ij,ij->i", nrm, ctr - cen)
    out = int((d > 0).sum())
    tot = len(me.polygons)
    # signed volume of the closed(ish) shell: positive means outward winding overall
    vol = 0.0
    for p in me.polygons:
        vs = [co[i] for i in p.vertices]
        for i in range(1, len(vs) - 1):
            a, b, c = vs[0], vs[i], vs[i + 1]
            vol += float(np.dot(a, np.cross(b, c))) / 6.0
    print("WINDING %-24s faces %5d outward %5d inward %5d (%.1f%% inward)  signed_volume=%+.6f  "
          "custom_normals=%s  verts %d"
          % (name, tot, out, tot - out, 100.0 * (tot - out) / tot, vol,
             me.has_custom_normals, len(me.vertices)))
print("DONE_WINDING")
