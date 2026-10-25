import bpy, math, os
from mathutils import Vector
scene = bpy.context.scene
target = bpy.data.objects["Swat Armour"]
scene.render.engine = "CYCLES"; scene.cycles.samples = 24; scene.cycles.use_denoising = True
w = scene.world or bpy.data.worlds.new("W"); scene.world = w; w.use_nodes = True
w.node_tree.nodes["Background"].inputs[0].default_value = (0.14,0.14,0.16,1.0)
w.node_tree.nodes["Background"].inputs[1].default_value = 0.8
cam_data = bpy.data.cameras.new("LMCAM"); cam_data.type = "ORTHO"
cam = bpy.data.objects.new("LMCAM", cam_data); scene.collection.objects.link(cam); scene.camera = cam
for name, energy, rot in (("K", 3.2, (55,0,35)), ("F", 1.4, (70,0,-140))):
    l = bpy.data.lights.new(name, "SUN"); l.energy = energy
    o = bpy.data.objects.new(name, l); scene.collection.objects.link(o)
    o.rotation_euler = tuple(math.radians(v) for v in rot)
pts = [target.matrix_world @ v.co for v in target.data.vertices]
low = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
high = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (low+high)*0.5; span = high-low
scene.render.resolution_x, scene.render.resolution_y = 720, 760
for name, d in (("front", Vector((0,-1,0))), ("back", Vector((0,1,0)))):
    cam.location = centre + d.normalized()*(max(span)*3)
    cam.data.ortho_scale = max(span.x/(720/760), span.z)*1.10
    cam.rotation_euler = (centre-cam.location).to_track_quat("-Z","Y").to_euler()
    for obj in bpy.data.objects:
        if obj.type == "CURVE":
            obj.rotation_euler = cam.rotation_euler.copy()
    scene.render.filepath = r"A:\Zombera\clothes-fit\markers\retopo-%s.png" % name
    bpy.ops.render.render(write_still=True)
    print("RENDER", scene.render.filepath)
