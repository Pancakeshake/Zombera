# Report the object transform chain, to tell a mesh-space problem from a transform problem.
# The bake's co-location guard compares world bounding boxes, so an object whose rotation/scale is not
# preserved through the remesher's FBX round trip fails it while the geometry is perfectly fine.
# Usage: blender --background --factory-startup <file.blend> --python AgentScripts/probe_transforms.py -- Name1 Name2 ...
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
bpy.context.view_layer.update()

for name in argv:
    o = bpy.data.objects.get(name)
    if o is None:
        print("MISSING|%s|have=%s" % (name, [x.name for x in bpy.data.objects]))
        continue
    loc, rot, scale = o.matrix_world.decompose()
    pts = [o.matrix_world @ v.co for v in o.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    print("OBJ|%s|verts=%d" % (o.name, len(o.data.vertices)))
    print("  loc=%s" % (tuple(round(v, 5) for v in loc),))
    print("  rot_euler_deg=%s" % (tuple(round(math.degrees(v), 3) for v in rot.to_euler()),))
    print("  scale=%s" % (tuple(round(v, 5) for v in scale),))
    print("  world_size=%s" % (tuple(round(v, 5) for v in (hi - lo)),))
    print("  world_centre=%s" % (tuple(round(v, 5) for v in ((lo + hi) * 0.5)),))
    print("  local_size=%s" % (tuple(round(v, 5) for v in (o.dimensions)),))
    print("  parent=%s" % (o.parent.name if o.parent else None))
print("PROBE_DONE")
