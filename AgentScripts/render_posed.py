import bpy, math, os
from mathutils import Matrix, Vector
OUT = r"A:\Zombera\artifacts\pipeline\posed"
os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Zombie_rigged.blend")
scn = bpy.context.scene
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
mesh = bpy.data.objects["Nurse"]

# pose a walk-ish stance so the deformation is visible
for name, rot in (("LeftUpLeg", (0.45,0,0)), ("LeftLeg", (-0.7,0,0)),
                  ("RightUpLeg", (-0.4,0,0)), ("RightLeg", (0.25,0,0)),
                  ("LeftArm", (0,0,-0.5)), ("RightArm", (0,0,0.5)),
                  ("Spine", (0.08,0,0))):
    pb = arm.pose.bones.get(name)
    if pb:
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = rot
bpy.context.view_layer.update()

# camera + light on the posed mesh
lo = Vector((1e9,1e9,1e9)); hi = Vector((-1e9,-1e9,-1e9))
deps = bpy.context.evaluated_depsgraph_get()
ev = mesh.evaluated_get(deps)
pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
for p in pts:
    lo = Vector((min(lo.x,p.x),min(lo.y,p.y),min(lo.z,p.z)))
    hi = Vector((max(hi.x,p.x),max(hi.y,p.y),max(hi.z,p.z)))
ctr = (lo+hi)*0.5; size = max((hi-lo))
cam_d = bpy.data.cameras.new("C"); cam_d.type='ORTHO'; cam_d.ortho_scale = size*1.25
cam = bpy.data.objects.new("C", cam_d); scn.collection.objects.link(cam)
cam.location = ctr + Vector((size*0.12, -size*3.0, size*0.05))
cam.rotation_euler = (math.radians(90), 0, 0)
scn.camera = cam
li = bpy.data.lights.new("L", 'SUN'); li.energy = 3.0
lo_ = bpy.data.objects.new("L", li); scn.collection.objects.link(lo_)
lo_.rotation_euler = (math.radians(55), 0, math.radians(35))
scn.render.engine = 'BLENDER_EEVEE'
scn.render.resolution_x = 640; scn.render.resolution_y = 880
scn.render.image_settings.file_format = 'PNG'
for o in bpy.data.objects:
    if o.type == 'MESH' and o is not mesh:
        o.hide_render = True
scn.render.filepath = os.path.join(OUT, "posed-front.png")
bpy.ops.render.render(write_still=True)
print("RENDERED", scn.render.filepath)
cam.rotation_euler = (math.radians(90), 0, math.radians(55))
scn.render.filepath = os.path.join(OUT, "posed-threequarter.png")
bpy.ops.render.render(write_still=True)
print("RENDERED", scn.render.filepath)
print("DONE_POSED")
