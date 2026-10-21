"""Render the SOURCE garment alone, in the same light rig as the fitted renders, so an authored
wrinkle can be told apart from a fitting defect.

If the dark patch on the fitted shirt appears in the same shape and place on the untouched source, then
the fit did not create it and no amount of conforming will remove it - it is modelled into the cloth.

Run:
  blender --background <blend> --python AgentScripts/render_source_garment.py -- White_Shirt --out DIR
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
name = args[0] if args else "White_Shirt"
outdir = args[1] if len(args) > 1 else r"A:\Zombera\clothes-fit\source"
views = args[2].split(",") if len(args) > 2 else ["front", "three_quarter"]
bg = args[3].split(",") if len(args) > 3 else ["0.16", "0.17", "0.19"]
bg = (float(bg[0]), float(bg[1]), float(bg[2]), 1.0)

obj = bpy.data.objects.get(name)
if obj is None:
    raise SystemExit("no object %r" % name)

scene = bpy.context.scene
avail = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
scene.render.engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES")
                            if c in avail), scene.render.engine)
world = bpy.data.worlds.get("src") or bpy.data.worlds.new("src")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = bg
scene.world = world
# same rig as render_region.py, so shading is comparable
for n, rot, e in (("cu_key", (0.95, 0.15, 0.6), 4.0), ("cu_fill", (1.2, -0.9, -2.4), 1.6)):
    ld = bpy.data.lights.new(n, type="SUN")
    ld.energy = e
    ob = bpy.data.objects.new(n, ld)
    ob.rotation_euler = rot
    scene.collection.objects.link(ob)

cd = bpy.data.cameras.new("src_cam")
cd.lens = 70
cam = bpy.data.objects.new("src_cam", cd)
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

# frame the upper torso of the garment only - the collar-down area, like the fitted comparison
zmax = max(p.z for p in pts)
zmin = min(p.z for p in pts)
band = [p for p in pts if p.z >= zmax - 0.55 * (zmax - zmin)]
centre = Vector(((min(p.x for p in band) + max(p.x for p in band)) / 2,
                 (min(p.y for p in band) + max(p.y for p in band)) / 2,
                 (min(p.z for p in band) + max(p.z for p in band)) / 2))
reach = max(max(p.x for p in band) - min(p.x for p in band),
            max(p.z for p in band) - min(p.z for p in band))

scene.render.resolution_x = 720
scene.render.resolution_y = 720
for view in views:
    direction = {"front": Vector((0.0, -1.0, 0.05)),
                 "three_quarter": Vector((-0.55, -1.0, 0.12)),
                 "side": Vector((-1.0, 0.0, 0.05))}.get(view, Vector((0.0, -1.0, 0.05)))
    cam.location = centre + direction.normalized() * reach * 1.9
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = "%s/%s-source-%s.png" % (outdir.rstrip("/\\"), name, view)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath)
print("DONE_SOURCE_RENDER")
