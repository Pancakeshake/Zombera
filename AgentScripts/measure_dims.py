"""Measure object dimensions in one or more .blend files, for scale-comparison before a merge.

WHY THIS MATTERS: the retopo pipeline has a normalisation step that writes true-metre FBXs (the master's
Fire_Axe is 1.91 m tall, the exported FBX is 0.75 m), while master objects are raw. Merging a retopo at
the wrong scale drops a differently-sized copy beside the original.

Read-only. Run:
  blender --background <file.blend> --python <this> [-- --object NAME ...]
"""

import sys
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
want = [a for a in args if a != "--"]

print(f"FILE {bpy.data.filepath}")
print(f"{'object':36s} {'dims (x,y,z)':32s} {'longest':>8s}")
for o in sorted([o for o in bpy.data.objects if o.type == "MESH"], key=lambda x: x.name.lower()):
    if want and o.name not in want:
        continue
    d = o.dimensions
    print(f"{o.name:36s} ({d.x:8.4f},{d.y:8.4f},{d.z:8.4f})        {max(d):8.4f}")
