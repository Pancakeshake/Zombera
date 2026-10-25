import bpy
obj = bpy.data.objects.get("Swat Gloves")
body = bpy.data.objects.get("UMA_Human_Male")
if obj:
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    print("GLOVE origin=(%.3f, %.3f, %.3f) scale=%s verts=%d bbox x[%.3f..%.3f] z[%.3f..%.3f]"
          % (obj.matrix_world.translation.x, obj.matrix_world.translation.y, obj.matrix_world.translation.z,
             tuple(round(v, 4) for v in obj.matrix_world.to_scale()), len(pts),
             min(p.x for p in pts), max(p.x for p in pts), min(p.z for p in pts), max(p.z for p in pts)), flush=True)
    print("GLOVE parent=%s modifiers=%s" % (obj.parent.name if obj.parent else None, [(m.name, m.type) for m in obj.modifiers]), flush=True)
if body:
    pts = [body.matrix_world @ v.co for v in body.data.vertices]
    print("BODY  origin=(%.3f, %.3f, %.3f) bbox x[%.3f..%.3f] z[%.3f..%.3f]"
          % (body.matrix_world.translation.x, body.matrix_world.translation.y, body.matrix_world.translation.z,
             min(p.x for p in pts), max(p.x for p in pts), min(p.z for p in pts), max(p.z for p in pts)), flush=True)
