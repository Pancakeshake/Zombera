p = "prop_bake.py"
s = open(p).read()
old = '''    if glass is not None:
        log("GLASS tris=%d" % tri_count(glass))
    cam = pb_render.setup(bpy.context.scene)'''
new = '''    if glass is not None:
        log("GLASS tris=%d" % tri_count(glass))
    # Ground the shipped mesh at z=0 and put the origin at the bottom centre,
    # matching the pass-through pivot.  Sources can sit above/below z=0.
    shipped = [low] + ([glass] if glass is not None else [])
    dg = bpy.context.evaluated_depsgraph_get()
    pts = []
    for ob in shipped:
        for c in ob.bound_box:
            pts.append(ob.matrix_world @ __import__("mathutils").Vector(c))
    mnz = min(p.z for p in pts)
    for ob in shipped:
        ob.location.z -= mnz
    bpy.context.view_layer.update()
    pts = [ob.matrix_world @ __import__("mathutils").Vector(c)
           for ob in shipped for c in ob.bound_box]
    cx = (min(p.x for p in pts) + max(p.x for p in pts)) / 2
    cy = (min(p.y for p in pts) + max(p.y for p in pts)) / 2
    bpy.context.scene.cursor.location = (cx, cy, 0.0)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in shipped:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.origin_set(type='ORIGIN_CURSOR')
    for ob in shipped:
        ob.select_set(False)
    cam = pb_render.setup(bpy.context.scene)'''
assert old in s
s = s.replace(old, new)
open(p, "w").write(s)
