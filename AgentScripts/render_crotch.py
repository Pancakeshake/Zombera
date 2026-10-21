import bpy, math, sys
from mathutils import Vector
region = "crotch"
for suffix, body, keep in (("male","UMA_Human_Male","Camo_Pants_M"), ("female","UMA_Human_Female","Camo_Pants_F")):
    for name, ob in list(bpy.data.objects.items()):
        if ob.type in {"MESH","CURVE","FONT"}:
            ob.hide_viewport = not (name in (body, keep))
            ob.hide_render = ob.hide_viewport
    cam = bpy.data.objects.get("crotch-cam")
    if cam is None:
        cd = bpy.data.cameras.new("crotch-cam"); cam = bpy.data.objects.new("crotch-cam", cd)
        bpy.context.scene.collection.objects.link(cam)
    tgt = keep if keep in bpy.data.objects else body
    o = bpy.data.objects[tgt]
    zs = [(o.matrix_world @ v.co).z for v in o.data.vertices]
    xs = [(o.matrix_world @ v.co).x for v in o.data.vertices]
    cz = (min(zs) + max(zs)) * 0.5
    cx = sum(xs)/len(xs)
    cam.data.type = "ORTHO"; cam.data.ortho_scale = 0.62
    cam.location = (cx, -4.0, cz)
    cam.rotation_euler = (math.radians(90), 0, 0)
    bpy.context.scene.camera = cam
    sc = bpy.context.scene
    sc.render.resolution_x = 900; sc.render.resolution_y = 900
    sc.render.filepath = r"A:\Zombera\clothes-fit\cmp\crotch-%s.png" % suffix
    bpy.ops.render.render(write_still=True)
    print("RENDERED", sc.render.filepath, "centre z %.3f" % cz)
print("PROBE_DONE")
