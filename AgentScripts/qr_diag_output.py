"""Diagnose the retopo output file: orientation, object inventory, and what Retopo_Nurse is."""
import bpy
from mathutils import Vector

bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\qr-cli\Nurse_retopo.blend")

for name in ("Nurse", "Nurse_source", "Retopo_Nurse"):
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("%-14s MISSING" % name)
        continue
    m = obj.matrix_world
    print("%-14s type=%s verts=%d polys=%d" % (name, obj.type, len(obj.data.vertices), len(obj.data.polygons)))
    print("               loc=%s rotDeg=%s scale=%s"
          % (tuple(round(v, 3) for v in obj.location),
             tuple(round(v * 57.2958, 2) for v in obj.rotation_euler),
             tuple(round(v, 4) for v in obj.scale)))
    pts = [m @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    print("               worldBounds lo=%s hi=%s size=%s"
          % (tuple(round(v, 3) for v in lo), tuple(round(v, 3) for v in hi),
             tuple(round(v, 3) for v in (hi - lo))))
    print("               uv=%s mats=%s hide_render=%s"
          % ([uv.name for uv in obj.data.uv_layers],
             [mt.name if mt else None for mt in obj.data.materials], obj.hide_render))
    # Local axis interpretation
    axes = m.to_3x3()
    print("               localX->world %s" % (tuple(round(v, 2) for v in (axes @ Vector((1, 0, 0))))))
    print("               localY->world %s" % (tuple(round(v, 2) for v in (axes @ Vector((0, 1, 0))))))
    print("               localZ->world %s" % (tuple(round(v, 2) for v in (axes @ Vector((0, 0, 1))))))

print("ALL_MESHES", sorted(o.name for o in bpy.data.objects if o.type == "MESH"))
print("DONE_DIAG")
