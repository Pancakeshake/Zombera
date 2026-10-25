"""Print world transforms and bounds of the helmet case objects. Read-only."""

import bpy

for name in ("UMA_Human_Male", "Swat Helmet_M", "Hips",
             "UMA_Human_Female", "Swat Helmet_F", "Hips_Female"):
    obj = bpy.data.objects[name]
    print("OBJ %s type %s parent %s" % (name, obj.type, obj.parent.name if obj.parent else None))
    print("  loc %s rot %s scale %s" % (
        tuple(round(v, 4) for v in obj.location),
        tuple(round(v, 4) for v in obj.rotation_euler),
        tuple(round(v, 4) for v in obj.scale)))
    print("  mw %s" % [[round(x, 4) for x in row] for row in obj.matrix_world])
    if obj.type == "MESH":
        pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
        print("  bbox x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f" % (
            min(p.x for p in pts), max(p.x for p in pts),
            min(p.y for p in pts), max(p.y for p in pts),
            min(p.z for p in pts), max(p.z for p in pts)))
    print("  parent_inverse %s" % [[round(x, 4) for x in row] for row in obj.matrix_parent_inverse])
