import bpy
from mathutils import Vector
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Nurse_baked.blend")
o = bpy.data.objects["Nurse"]
print("OBJECT", o.name)
print("  matrix_world:")
for row in o.matrix_world:
    print("    ", tuple(round(v, 5) for v in row))
print("  loc=%s rotDeg=%s scale=%s" % (tuple(round(v,4) for v in o.location),
      tuple(round(v*57.2958,2) for v in o.rotation_euler), tuple(round(v,5) for v in o.scale)))
pts_w = [o.matrix_world @ v.co for v in o.data.vertices]
pts_l = [v.co for v in o.data.vertices]
for label, pts in (("LOCAL", pts_l), ("WORLD", pts_w)):
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    print("  %s bounds %s .. %s" % (label, tuple(round(v,3) for v in lo), tuple(round(v,3) for v in hi)))
