import bpy
from mathutils import Vector
obj = bpy.data.objects.get("Swat Armour_M")
print("MATRIX", [round(v, 4) for row in obj.matrix_world for v in row])
print("PARENT", obj.parent.name if obj.parent else None, "scale", [round(v,4) for v in obj.scale])
pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
print("WORLD bbox x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f" % (
    min(p.x for p in pts), max(p.x for p in pts), min(p.y for p in pts), max(p.y for p in pts),
    min(p.z for p in pts), max(p.z for p in pts)))
print("BONES", [b.name for b in bpy.data.objects["Hips"].data.bones][:12])
print("HAS Hips bone", "Hips" in bpy.data.objects["Hips"].data.bones)
