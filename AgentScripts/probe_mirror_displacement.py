"""HOW FAR DID THE MIRROR MOVE EACH VERTEX? Separates "the split left a bridge" from "my mirror plane was wrong".

The mirror reflected one island across its estimated palm plane. If that plane was wrong - and a plane normal taken
from area-weighted face normals can easily point down the arm rather than across the palm - the reflection throws
vertices far away, and the resulting band looks exactly like the split stretching the halves. The per-vertex
displacement is the number that tells the two apart: a correct mirror moves every vertex by less than the glove is
wide, and no vertex by tens of centimetres.

    blender --background <after.blend> --python AgentScripts/probe_mirror_displacement.py -- \
        --object Fire_Mans_Gloves --before <before.blend> [--before-object Fire_Mans_Gloves]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--before", required=True)
parser.add_argument("--before-object", default="")
opt = parser.parse_args(argv)

after = bpy.data.objects.get(opt.object)
if after is None:
    raise SystemExit("no object %r in this file" % opt.object)
name = opt.before_object or opt.object
path = os.path.abspath(opt.before)
# The appended object is NOT bpy.data.objects[name] when this file already holds that name: Blender renames the
# incoming copy to "name.001", so a lookup by name returns the object already in the file and the probe compares it
# with itself (measured: 0.0 mm over every vertex - a clean-looking result that measured nothing). Track what the
# append actually created instead.
existing = {ob.name for ob in bpy.data.objects}
bpy.ops.wm.append(filepath=os.path.join(path, "Object", name),
                  directory=os.path.join(path, "Object") + os.sep, filename=name)
bpy.context.view_layer.update()
added = [ob for ob in bpy.data.objects if ob.name not in existing]
if not added:
    raise SystemExit("append produced no object %r" % name)
before = [ob for ob in added if ob.type == "MESH"]
if len(before) != 1:
    raise SystemExit("append produced %d mesh objects (%s), expected exactly 1"
                     % (len(before), ", ".join(ob.name for ob in before)))
before = before[0]
print("comparing %r (this file) against %r (appended from %s)"
      % (after.name, before.name, os.path.basename(path)))

if len(after.data.vertices) != len(before.data.vertices):
    raise SystemExit("vertex counts differ (%d after, %d before) - not the same mesh"
                     % (len(after.data.vertices), len(before.data.vertices)))

# WORLD SPACE, not local. A fitted garment is parented to the rig and the rigs here carry an object scale of 0.01,
# so local coordinates from two files are not comparable - measured, comparing them read 11.3 m on a build whose
# world-space change was millimetres.
aw, bw = after.matrix_world, before.matrix_world
shift = [((aw @ after.data.vertices[i].co) - (bw @ before.data.vertices[i].co)).length
         for i in range(len(after.data.vertices))]
moved = [d for d in shift if d > 1e-6]
shift.sort()
print("MIRROR DISPLACEMENT over %d vertices: %d moved, max %.1f mm, p99 %.1f mm, median %.1f mm"
      % (len(shift), len(moved), shift[-1] * 1000.0,
         shift[int(len(shift) * 0.99)] * 1000.0, shift[len(shift) // 2] * 1000.0))
worst = max(range(len(shift)),
            key=lambda i: ((aw @ after.data.vertices[i].co) - (bw @ before.data.vertices[i].co)).length)
print("  worst vertex %d: %.1f mm" % (worst, shift[-1] * 1000.0))
if shift[-1] > 0.15:
    print("  VERDICT: the mirror threw geometry further than a glove is wide - the palm-plane estimate is wrong,")
    print("           so the band in the render is the reflection, not the split.")
else:
    print("  VERDICT: the mirror stayed local (max %.1f mm), so the band is NOT the reflection - it comes from")
    print("           elsewhere, and the split's bridging geometry is the remaining candidate.")
