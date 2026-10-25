import bpy, math, os
from mathutils import Vector
KEEP = {"UMA_Human_Male", "Swat Armour_REGIONFIT"}
scene = bpy.context.scene
for o in bpy.data.objects:
    if o.type in {"MESH", "ARMATURE", "CURVE"} and o.name not in KEEP:
        o.hide_viewport = True
        o.hide_render = True
body = bpy.data.objects["UMA_Human_Male"]
scene.render.engine = "CYCLES"; scene.cycles.samples = 24; scene.cycles.use_denoising = True
w = scene.world or bpy.data.worlds.new("W"); scene.world = w; w.use_nodes = True
w.node_tree.nodes["Background"].inputs[0].default_value = (0.14,0.14,0.16,1.0)
w.node_tree.nodes["Background"].inputs[1].default_value = 0.8
cam_data = bpy.data.cameras.new("RF"); cam_data.type = "ORTHO"
cam = bpy.data.objects.new("RF", cam_data); scene.collection.objects.link(cam); scene.camera = cam
for name, energy, rot in (("K", 3.2, (55,0,35)), ("F", 1.4, (70,0,-140))):
    l = bpy.data.lights.new(name, "SUN"); l.energy = energy
    o = bpy.data.objects.new(name, l); scene.collection.objects.link(o)
    o.rotation_euler = tuple(math.radians(v) for v in rot)
pts = [body.matrix_world @ v.co for v in body.data.vertices]
low = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
high = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (low+high)*0.5; span = high-low
scene.render.resolution_x, scene.render.resolution_y = 700, 820
for name, d in (("front", Vector((0,-1,0))), ("side", Vector((1,0,0)))):
    cam.location = centre + d.normalized()*(max(span)*3)
    cam.data.ortho_scale = max(span.x/(700/820), span.z)*1.10
    cam.rotation_euler = (centre-cam.location).to_track_quat("-Z","Y").to_euler()
    scene.render.filepath = r"A:\Zombera\clothes-fit\markers\marker-fit-%s.png" % name
    bpy.ops.render.render(write_still=True)
    print("RENDER", scene.render.filepath)
