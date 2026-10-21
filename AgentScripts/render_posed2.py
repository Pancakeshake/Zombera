import bpy, math, os
from mathutils import Vector
OUT = r"A:\Zombera\artifacts\pipeline\posed"
os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Zombie_rigged.blend")
scn = bpy.context.scene
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
mesh = bpy.data.objects["Nurse"]
for name, rot in (("LeftUpLeg", (0.45,0,0)), ("LeftLeg", (-0.7,0,0)),
                  ("RightUpLeg", (-0.4,0,0)), ("RightLeg", (0.25,0,0)),
                  ("LeftArm", (0,0,-0.5)), ("RightArm", (0,0,0.5)), ("Spine", (0.08,0,0))):
    pb = arm.pose.bones.get(name)
    if pb:
        pb.rotation_mode = "XYZ"; pb.rotation_euler = rot
bpy.context.view_layer.update()
for o in bpy.data.objects:
    if o.type == 'MESH' and o is not mesh:
        o.hide_render = True

deps = bpy.context.evaluated_depsgraph_get(); ev = mesh.evaluated_get(deps)
pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
radius = max((hi - lo)) * 0.5
print("BOUNDS %s .. %s  centre=%s radius=%.3f" % (tuple(round(v,3) for v in lo),
      tuple(round(v,3) for v in hi), tuple(round(v,3) for v in centre), radius))

cd = bpy.data.cameras.new("cam"); cd.type = "ORTHO"; cd.ortho_scale = radius * 2.4
cam = bpy.data.objects.new("cam", cd); scn.collection.objects.link(cam); scn.camera = cam
li = bpy.data.lights.new("sun", 'SUN'); li.energy = 4.0
lo_ = bpy.data.objects.new("sun", li); scn.collection.objects.link(lo_)
lo_.rotation_euler = (math.radians(50), 0, math.radians(30))
scn.render.engine = 'BLENDER_EEVEE'
scn.render.resolution_x = 640; scn.render.resolution_y = 880
scn.render.image_settings.file_format = 'PNG'
for nm, d in (("front", Vector((0, -1, 0))), ("threequarter", Vector((-0.7, -0.9, 0.15)))):
    cam.location = centre + d.normalized() * (radius * 3.5)
    cam.rotation_euler = (cam.location - centre).normalized().to_track_quat("Z", "Y").to_euler()
    scn.render.filepath = os.path.join(OUT, "posed-%s.png" % nm)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scn.render.filepath)
print("DONE_POSED")
