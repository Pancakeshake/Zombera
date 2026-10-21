import bpy, math
from mathutils import Vector
body = bpy.data.objects["body_09"]
src = bpy.data.objects["pants_09"]
# wireframe copy so the rim vertices are actually visible
mesh = src.data.copy()
wire = bpy.data.objects.new("wire_09", mesh)
bpy.context.scene.collection.objects.link(wire)
wire.matrix_world = src.matrix_world.copy()
mod = wire.modifiers.new("wire", type="WIREFRAME")
mod.thickness = 0.0025
mat = bpy.data.materials.new("wiremat")
mat.use_nodes = True
nt = mat.node_tree
for n in list(nt.nodes):
    nt.nodes.remove(n)
emit = nt.nodes.new("ShaderNodeEmission")
emit.inputs[0].default_value = (1.0, 0.85, 0.3, 1.0)
emit.inputs[1].default_value = 6.0
out = nt.nodes.new("ShaderNodeOutputMaterial")
nt.links.new(emit.outputs[0], out.inputs[0])
mesh.materials.clear()
mesh.materials.append(mat)
src.hide_render = True
for ob in bpy.data.objects:
    if ob.type in {"MESH", "CURVE", "FONT"} and ob not in (body, wire):
        ob.hide_render = True
sc = bpy.context.scene
pts = [src.matrix_world @ v.co for v in src.data.vertices]
xs=[p.x for p in pts]; ys=[p.y for p in pts]; zs=[p.z for p in pts]
cx=(min(xs)+max(xs))*0.5; cy=(min(ys)+max(ys))*0.5
cam_data = bpy.data.cameras.new("wcam"); cam = bpy.data.objects.new("wcam", cam_data)
sc.collection.objects.link(cam); cam_data.type="ORTHO"; cam_data.ortho_scale=0.55
cam.location=(cx, cy-2.0, 0.80); cam.rotation_euler=(math.radians(90),0,0)
sc.camera=cam
key=bpy.data.lights.new("k", type="SUN"); key.energy=4.0
kob=bpy.data.objects.new("k",key); sc.collection.objects.link(kob)
kob.rotation_euler=(math.radians(60),0,math.radians(-30))
sc.render.engine="CYCLES"; sc.cycles.device="CPU"; sc.cycles.samples=16; sc.cycles.use_denoising=False
sc.render.resolution_x=900; sc.render.resolution_y=800
sc.render.filepath=r"A:\Zombera\clothes-fit\shots\rims-wire.png"
bpy.ops.render.render(write_still=True)
print("RENDERED")
