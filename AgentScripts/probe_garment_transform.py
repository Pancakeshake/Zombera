"""Which transform is wrong on a garment: the object scale, the parent, or the armature modifier?

build95's fitted.blend holds Swat Armour_M in Swat_M at object scale 0.01 and 1.33 x 0.45 x 0.73 m world,
and Swat Armour_F in Swat_F at object scale 1.0 and 66.9 x 125.4 x 44.0 m world. Two garments of one item
cannot disagree about the import scale, so one of them is broken. This prints every term that can produce
the difference - mesh-data bounds, object scale, parent and parent-inverse, armature object scale, and the
evaluated bounds with the modifier both on and off - so the answer is read rather than guessed.

Run:
  blender --background <fitted.blend> --python AgentScripts/probe_garment_transform.py -- --stem Swat
"""

import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser()
_p.add_argument("--stem", default="Swat")
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])


def bounds(pts):
    if not pts:
        return (0.0,) * 6
    return (min(p.x for p in pts), max(p.x for p in pts),
            min(p.y for p in pts), max(p.y for p in pts),
            min(p.z for p in pts), max(p.z for p in pts))


def show(label, b):
    print("      %-26s x %8.3f..%8.3f  y %8.3f..%8.3f  z %8.3f..%8.3f   size %7.3f x %7.3f x %7.3f"
          % (label, b[0], b[1], b[2], b[3], b[4], b[5], b[1] - b[0], b[3] - b[2], b[5] - b[4]))


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    pts = [obj.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


print("=" * 110)
print("GARMENT TRANSFORM AUDIT  (stem=%r)" % opts.stem)
print("=" * 110)
for obj in bpy.data.objects:
    if obj.type != "MESH" or opts.stem.lower() not in obj.name.lower():
        continue
    me = obj.data
    local = [v.co.copy() for v in me.vertices]
    print()
    print("  %s   collection(s) %s" % (obj.name, ",".join(c.name for c in obj.users_collection)))
    print("    object scale        %s   loc %s"
          % (tuple(round(s, 5) for s in obj.matrix_world.to_scale()),
             tuple(round(v, 4) for v in obj.matrix_world.to_translation())))
    print("    parent              %s  (type %s)" % (obj.parent.name if obj.parent else "-", obj.parent_type))
    if obj.parent:
        print("    parent_inverse scal %s   parent scal %s"
              % (tuple(round(s, 5) for s in obj.matrix_parent_inverse.to_scale()),
                 tuple(round(s, 5) for s in obj.parent.matrix_world.to_scale())))
    show("mesh data (local)", bounds(local))
    show("object (matrix_world)", bounds([obj.matrix_world @ p for p in local]))
    for m in obj.modifiers:
        tgt = getattr(m, "object", None)
        if tgt is not None:
            print("    modifier %-12s -> %s  scale %s"
                  % (m.type, tgt.name, tuple(round(s, 5) for s in tgt.matrix_world.to_scale())))
    show("EVALUATED (modifiers)", bounds(evaluated(obj)))

    # And again with the armature modifier muted, which isolates the modifier from the transform.
    states = [(m, m.show_viewport) for m in obj.modifiers]
    for m, _s in states:
        m.show_viewport = False
    show("EVALUATED, no modifiers", bounds(evaluated(obj)))
    for m, s in states:
        m.show_viewport = s
print()
print("TRANSFORM_DONE")
