"""Print each fitted garment's object matrix (loc/rot/scale) and its mesh-data bounds.

Distinguishes "the mesh data is wrong" from "the object transform is wrong", which is the difference between
a placement bug and a parenting bug.

Run: blender -b <blend> --python AgentScripts\probe_build69_matrix.py -- Male
"""
import sys

import bpy

argv = sys.argv
tag = (argv[argv.index("--") + 1] if "--" in argv else "Male")
suffix = "_M" if tag == "Male" else "_F"

for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if not (ob.type == "MESH" and ob.name.startswith("Swat") and ob.name.endswith(suffix)):
        continue
    m = ob.matrix_world
    loc, rot, scale = m.decompose()
    pts = [v.co for v in ob.data.vertices]
    zs = [p.z for p in pts]
    xs = [p.x for p in pts]
    print("M %-20s loc %s  scale %s  parent=%s  data x %.3f..%.3f z %.3f..%.3f"
          % (ob.name, tuple(round(v, 4) for v in loc), tuple(round(v, 4) for v in scale),
             ob.parent.name if ob.parent else "-", min(xs), max(xs), min(zs), max(zs)))
print("M_END")
