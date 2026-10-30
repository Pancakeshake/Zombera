p = "prop_bake.py"
s = open(p).read()
s = s.replace('''    shipped = [low] + ([glass] if glass is not None else [])
    dg = bpy.context.evaluated_depsgraph_get()''',
'''    shipped = [low] + ([glass] if glass is not None else [])
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()''')
s = s.replace('''    bpy.ops.object.origin_set(type='ORIGIN_CURSOR')
    for ob in shipped:
        ob.select_set(False)
    cam = pb_render.setup(bpy.context.scene)''',
'''    bpy.ops.object.origin_set(type='ORIGIN_CURSOR')
    for ob in shipped:
        ob.select_set(False)
    bpy.context.view_layer.update()
    _p = [ob.matrix_world @ __import__("mathutils").Vector(c)
          for ob in shipped for c in ob.bound_box]
    log("GROUND minz_before=%.6f post=%.6f" % (mnz, min(p.z for p in _p)))
    # Apply the same z transform to the reference/high objects so reference and
    # baked are rendered at the same world position.
    for ob in high:
        ob.location.z -= mnz
    bpy.context.view_layer.update()
    cam = pb_render.setup(bpy.context.scene)''')
open(p, "w").write(s)
