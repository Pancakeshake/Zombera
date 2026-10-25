"""List every object in a blend with the collection(s) it lives in, and mesh objects with their counts.

A generic inventory: no assumptions about collection names, so it finds NEW work that the fit pipeline's own
probes (which look for `Clothes Source` and `Weighted_Optimised_Clothes_*`) would not report. Use it to answer
"what did the artist add" against a file that was edited by hand.

    blender -b <file.blend> --python AgentScripts/probe_blend_objects.py [-- --filter Police]
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


FILTER = opt("--filter", "").lower()

print("OBJ|file=%s" % bpy.data.filepath)
for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if FILTER and FILTER not in ob.name.lower():
        continue
    colls = ",".join(c.name for c in ob.users_collection) or "-"
    if ob.type == "MESH":
        mats = ",".join(s.material.name if s.material else "-" for s in ob.material_slots) or "-"
        mods = ",".join(m.type for m in ob.modifiers) or "-"
        print("OBJ|%s|mesh|colls=%s|verts=%d|polys=%d|groups=%d|mats=%s|mods=%s|dim=(%.3f, %.3f, %.3f)"
              % (ob.name, colls, len(ob.data.vertices), len(ob.data.polygons), len(ob.vertex_groups),
                 mats, mods, ob.dimensions.x, ob.dimensions.y, ob.dimensions.z))
    else:
        print("OBJ|%s|%s|colls=%s" % (ob.name, ob.type, colls))

for coll in sorted(bpy.data.collections, key=lambda c: c.name):
    kids = ",".join(c.name for c in coll.children) or "-"
    print("COL|%s|objects=%d|children=%s" % (coll.name, len(coll.objects), kids))
print("OBJ_END")
