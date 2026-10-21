"""Render one garment twice - backface culling OFF and ON, on a magenta background.

This separates "there is a hole" from "we are looking at the inside of the cloth":
  * a HOLE shows background whatever the culling setting;
  * the INSIDE of a fold shows cloth (world-lit) with culling off, and becomes background with it on.
"""

import bpy
from mathutils import Vector

import sys
_name_args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
name = _name_args[0] if _name_args else 'White_Shirt'
outdir = _name_args[1] if len(_name_args) > 1 else r'A:\Zombera\clothes-fit\cull-test'

obj = bpy.data.objects.get(name)
if obj is None:
    raise SystemExit("no object %r" % name)

scene = bpy.context.scene
avail = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
scene.render.engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES")
                            if c in avail), scene.render.engine)

world = bpy.data.worlds.get("cull") or bpy.data.worlds.new("cull")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (1.0, 0.0, 1.0, 1.0)   # magenta
scene.world = world
for n, rot, e in (("ck", (0.95, 0.15, 0.6), 3.0), ("cf", (1.2, -0.9, -2.4), 1.2)):
    ld = bpy.data.lights.new(n, type="SUN")
    ld.energy = e
    ob = bpy.data.objects.new(n, ld)
    ob.rotation_euler = rot
    scene.collection.objects.link(ob)

cd = bpy.data.cameras.new("cc")
cd.lens = 70
cam = bpy.data.objects.new("cc", cd)
scene.collection.objects.link(cam)
scene.camera = cam

for o in bpy.data.objects:
    if o.type == "MESH" and o is not obj and not o.hide_render:
        o.hide_render = True

dg = bpy.context.evaluated_depsgraph_get()
ev = obj.evaluated_get(dg)
me = ev.to_mesh()
mw = obj.matrix_world
pts = [mw @ v.co for v in me.vertices]
ev.to_mesh_clear()
zmax = max(p.z for p in pts)
zmin = min(p.z for p in pts)
band = [p for p in pts if p.z >= zmax - 0.55 * (zmax - zmin)]
centre = Vector(((min(p.x for p in band) + max(p.x for p in band)) / 2,
                 (min(p.y for p in band) + max(p.y for p in band)) / 2,
                 (min(p.z for p in band) + max(p.z for p in band)) / 2))
reach = max(max(p.x for p in band) - min(p.x for p in band),
            max(p.z for p in band) - min(p.z for p in band))

scene.render.resolution_x = 700
scene.render.resolution_y = 700
direction = Vector((-0.55, -1.0, 0.12)).normalized()
cam.location = centre + direction * reach * 1.9
cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()

import os
os.makedirs(outdir, exist_ok=True)
for tag, culled in (("culling-off", False), ("culling-on", True)):
    for slot in obj.material_slots:
        if slot.material is not None:
            slot.material.use_backface_culling = culled
    scene.render.filepath = os.path.join(outdir, "source-%s.png" % tag)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath)
print("DONE_CULL_TEST")
