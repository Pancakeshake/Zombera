"""Diff two builds by OBJECT TRANSFORM as well as by mesh: what did moving an object actually change?

`CompareBuilds.py` compares world-space vertices, which conflates three different things: the object was moved,
the object was rotated, or its mesh was edited. This separates them, because the fix for a placement fault lives
in the placer (a transform), while a mesh edit has to be baked or re-authored.

For each named object it reports:

  * whether the OBJECT-SPACE mesh is identical (so anything else is purely a transform),
  * the rigid transform that maps the old placement onto the new one: translation, rotation angle and axis,
    and uniform scale,
  * world bounds in both files, so a "moved to show me" can be read directly.

  blender --background --factory-startup --python AgentScripts/DiffTransforms.py -- \
      --a before.blend --b after.blend --objects "Swat Helmet_M,Swat Gloves_M"
"""

import argparse
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--a", required=True)
p.add_argument("--b", required=True)
p.add_argument("--objects", required=True)
opts = p.parse_args(args)
names = [s.strip() for s in opts.objects.split(",") if s.strip()]


def collect(path):
    bpy.ops.wm.open_mainfile(filepath=path)
    out = {}
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            out[name] = None
            continue
        local = [v.co.copy() for v in obj.data.vertices]
        world = [obj.matrix_world @ v.co for v in obj.data.vertices]
        out[name] = {"local": local, "world": world, "mw": obj.matrix_world.copy(),
                     "parent": obj.parent.name if obj.parent else None}
    return out


A = collect(opts.a)
B = collect(opts.b)

for name in names:
    a, b = A.get(name), B.get(name)
    if a is None or b is None:
        print("TD %-18s missing in %s" % (name, opts.a if a is None else opts.b))
        continue
    if len(a["local"]) != len(b["local"]):
        print("TD %-18s TOPOLOGY %d -> %d vertices" % (name, len(a["local"]), len(b["local"])))
        continue
    d_local = max(((a["local"][i] - b["local"][i]).length for i in range(len(a["local"]))), default=0.0)
    wa, wb = a["world"], b["world"]
    d_world = max(((wa[i] - wb[i]).length for i in range(len(wa))), default=0.0)
    lo_a = (min(p.x for p in wa), min(p.y for p in wa), min(p.z for p in wa))
    hi_a = (max(p.x for p in wa), max(p.y for p in wa), max(p.z for p in wa))
    lo_b = (min(p.x for p in wb), min(p.y for p in wb), min(p.z for p in wb))
    hi_b = (max(p.x for p in wb), max(p.y for p in wb), max(p.z for p in wb))
    print("TD %-18s mesh in object space: %s (worst %.4f mm) | world moved %.4f mm"
          % (name, "IDENTICAL" if d_local <= 1e-6 else "EDITED", d_local * 1000.0, d_world * 1000.0))
    print("TD %-18s  bounds A z %+.3f..%+.3f  B z %+.3f..%+.3f  | A x %+.3f..%+.3f  B x %+.3f..%+.3f"
          % (name, lo_a[2], hi_a[2], lo_b[2], hi_b[2], lo_a[0], hi_a[0], lo_b[0], hi_b[0]))
    if d_local <= 1e-6:
        # pure transform: delta = M_b @ M_a^-1, applied in world space
        delta = b["mw"] @ a["mw"].inverted()
        loc = delta.to_translation()
        quat = delta.to_quaternion()
        axis, angle = quat.to_axis_angle()
        scale = delta.to_scale()
        print("TD %-18s  DELTA translate (%+.4f, %+.4f, %+.4f) m  rotate %+.1f deg about (%+.2f, %+.2f, %+.2f)"
              "  scale (%.3f, %.3f, %.3f)"
              % (name, loc.x, loc.y, loc.z, math.degrees(angle), axis.x, axis.y, axis.z,
                 scale.x, scale.y, scale.z))
    print("TD %-18s  parent A=%s B=%s" % (name, a["parent"], b["parent"]))
print("TD done")
