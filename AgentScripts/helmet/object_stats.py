"""Print mesh stats and world bounds for named objects in a blend. READ-ONLY.

    blender -b <file.blend> --python AgentScripts/helmet/object_stats.py -- "Swat Helmet" "Swat Helmet_decision"
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
for name in args:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("STAT %-28s MISSING" % name)
        continue
    if obj.type != "MESH":
        print("STAT %-28s type %s" % (name, obj.type))
        continue
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    print("STAT %-28s verts %6d polys %6d mats %-30s x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f"
          % (name, len(pts), len(obj.data.polygons),
             ",".join(m.name if m else "-" for m in obj.data.materials)[:30],
             min(p.x for p in pts), max(p.x for p in pts),
             min(p.y for p in pts), max(p.y for p in pts),
             min(p.z for p in pts), max(p.z for p in pts)))
