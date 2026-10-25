"""Strip a fitted blend down to the two UMA bodies plus the garments fitted on them.

WHAT IS KEPT
    UMA                                  UMA_Human_Male, UMA_Human_Female
    Weighted_Optimised_Clothes_Male      the five fitted garments for the male
    Weighted_Optimised_Clothes_Female    the five fitted garments for the female
    Hips / Hips_Female (armatures)       kept and EVALUATED but hidden with hide_set(True):
                                         an armature modifier needs its object alive, and
                                         hide_viewport would take it out of the evaluation

WHAT IS DELETED
    everything else - the authored source objects (Swat Helmet, Swat Armour, ...) that sit beside
    the body at x~0.3-0.5, the Zombies collection (Swat_Retopo), and any probe leftovers.

A camera flagged on both bodies is added and made the scene camera, so Numpad-0 frames the result.

  blender -b <fitted.blend> --python AgentScripts\make_fitted_view.py -- --out <view.blend>
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out = args[args.index("--out") + 1] if "--out" in args else ""

KEEP_COLLECTIONS = {"UMA", "Weighted_Optimised_Clothes_Male", "Weighted_Optimised_Clothes_Female"}
BODIES = {"UMA_Human_Male", "UMA_Human_Female"}

if not out:
    raise SystemExit("--out is required")

# ---- decide what survives: bodies, the fit collections, and everything a modifier or parent needs.
keep = set()
for col_name in KEEP_COLLECTIONS:
    col = bpy.data.collections.get(col_name)
    if col is None:
        print("WARN collection missing: %s" % col_name)
        continue
    keep.add(col_name)
    for ob in col.all_objects:
        keep.add(ob.name)

for name in list(keep):
    ob = bpy.data.objects.get(name)
    if ob is None:
        keep.discard(name)
        continue
    for mod in ob.modifiers:
        if mod.type == "ARMATURE" and mod.object is not None:
            keep.add(mod.object.name)
    while ob.parent is not None:
        keep.add(ob.parent.name)
        ob = ob.parent

removed = []
for ob in list(bpy.data.objects):
    if ob.name in keep:
        continue
    removed.append("%s(%s)" % (ob.name, ob.type))
    bpy.data.objects.remove(ob, do_unlink=True)

# Collections that no longer hold anything go too, so the Outliner reads as the deliverable does.
for col in list(bpy.data.collections):
    if col.name in keep:
        continue
    if not col.all_objects and not col.children:
        bpy.data.collections.remove(col)
for scene in bpy.data.scenes:
    for child in list(scene.collection.children):
        if child.name not in keep and not child.all_objects:
            scene.collection.children.unlink(child)

# ---- visibility: garments and bodies on, armatures hidden but still evaluated.
for ob in bpy.data.objects:
    ob.hide_viewport = False
    ob.hide_render = False
    ob.hide_set(ob.type == "ARMATURE")

scene = bpy.context.scene
scene.display.shading.type = "MATERIAL"
scene.display.shading.color_type = "TEXTURE"

# ---- a camera that frames both bodies, so the file opens on the result.
dg = bpy.context.evaluated_depsgraph_get()
pts = []
for name in BODIES:
    ob = bpy.data.objects.get(name)
    if ob is None:
        continue
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    pts.extend(ob.matrix_world @ v.co for v in me.vertices)
    ev.to_mesh_clear()

if pts:
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    centre = Vector(((min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0, (min(zs) + max(zs)) / 2.0))
    size = Vector((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))
    print("FRAME centre=%s size=%s" % (tuple(round(v, 3) for v in centre), tuple(round(v, 3) for v in size)))

    cam_data = bpy.data.cameras.get("view_cam") or bpy.data.cameras.new("view_cam")
    cam_data.lens = 50.0
    cam = bpy.data.objects.get("view_cam") or bpy.data.objects.new("view_cam", cam_data)
    if cam.name not in scene.collection.objects:
        scene.collection.objects.link(cam)
    direction = Vector((-0.75, -0.75, 0.18)).normalized()
    span = max(size.x, size.z) * 0.5
    dist = 1.35 * span / 0.36 + size.y
    cam.location = centre + direction * dist
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam

    if bpy.data.objects.get("view_sun") is None:
        ld = bpy.data.lights.new("view_sun", type="SUN")
        ld.energy = 3.0
        ld.angle = 0.3
        sun = bpy.data.objects.new("view_sun", ld)
        sun.rotation_euler = (0.85, 0.12, -0.55)
        scene.collection.objects.link(sun)

print("KEPT %d object(s):" % len([o for o in bpy.data.objects]))
for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    print("  + %-24s %-9s coll=%s" % (ob.name, ob.type, ",".join(c.name for c in ob.users_collection)))
print("REMOVED %d object(s): %s" % (len(removed), ", ".join(removed[:40]) or "-"))
print("COLLECTIONS: %s" % ", ".join(sorted(c.name for c in bpy.data.collections)))

bpy.ops.wm.save_as_mainfile(filepath=out, compress=False)
print("SAVED %s" % out)
print("VIEW_DONE")
