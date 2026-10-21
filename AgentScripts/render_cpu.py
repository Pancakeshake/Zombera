import bpy, math, sys
args = sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else []
body, keep, out = args[0], args[1], args[2]
CROTCH_Z = 0.82
view = args[3] if len(args) > 3 else "front"

# hide everything but the body and the garment, without touching the armature chain
for ob in bpy.data.objects:
    if ob.type in {"MESH", "CURVE", "FONT"}:
        ob.hide_render = ob.name not in (body, keep)

sc = bpy.context.scene
sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = 24
sc.cycles.use_denoising = False
sc.render.resolution_x = 900
sc.render.resolution_y = 1100
sc.render.film_transparent = False
sc.render.image_settings.file_format = "PNG"

bpy.ops.object.select_all(action="DESELECT")
o = bpy.data.objects[keep]
pts = [o.matrix_world @ v.co for v in o.data.vertices]
xs = [p.x for p in pts]; ys = [p.y for p in pts]; zs = [p.z for p in pts]
cx = (min(xs)+max(xs))*0.5
cy = (min(ys)+max(ys))*0.5
cz = (min(zs)+max(zs))*0.5
height = max(zs)-min(zs)
span = max(max(xs)-min(xs), height)

cam_data = bpy.data.cameras.new("shot"); cam = bpy.data.objects.new("shot", cam_data)
sc.collection.objects.link(cam)
cam_data.type = "ORTHO"
cam_data.ortho_scale = span * 1.15
if view == "front":
    cam.location = (cx, cy - 6.0, cz)
    cam.rotation_euler = (math.radians(90), 0, 0)
elif view == "side":
    cam.location = (cx - 6.0, cy, cz)
    cam.rotation_euler = (math.radians(90), 0, math.radians(-90))
elif view == "bottom":
    # looking straight UP from below the hem: a real membrane closes the view, two separate legs leave a gap
    cam_data.ortho_scale = span * 1.15
    cam.location = (cx, cy, min(zs) - 2.0)
    cam.rotation_euler = (math.radians(180), 0, 0)
elif view == "q34":
    # aimed at the CROTCH, not a fixed fraction of the garment, which put the first attempt on the shins
    tgt_z = CROTCH_Z
    cam_data.ortho_scale = 0.85
    cam.location = (cx - 1.05, cy - 1.05, tgt_z - 0.30)
    cam.rotation_euler = (math.radians(72), 0, math.radians(-45))
elif view == "crotchup":
    cam_data.ortho_scale = 0.60
    cam.location = (cx, cy - 1.6, min(zs) - 0.25)
    cam.rotation_euler = (math.radians(115), 0, 0)
else:  # crotch close-up from the front
    cam_data.ortho_scale = 0.55
    cam.location = (cx, cy - 6.0, min(zs) + height * 0.62)
    cam.rotation_euler = (math.radians(90), 0, 0)
sc.camera = cam

light_data = bpy.data.lights.new("key", type="SUN")
light_data.energy = 3.5
light = bpy.data.objects.new("key", light_data)
light.rotation_euler = (math.radians(55), math.radians(15), math.radians(-35))
sc.collection.objects.link(light)
fill_data = bpy.data.lights.new("fill", type="SUN")
fill_data.energy = 1.4
fill = bpy.data.objects.new("fill", fill_data)
fill.rotation_euler = (math.radians(70), 0, math.radians(140))
sc.collection.objects.link(fill)

sc.render.filepath = out
bpy.ops.render.render(write_still=True)
print("RENDERED", out)
