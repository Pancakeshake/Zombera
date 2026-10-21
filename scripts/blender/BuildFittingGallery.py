"""Build a gallery of garment fittings in ONE Blender scene, so a human can pick the best by eye.

Metrics have been unreliable guides here: the fit score ranked the best-fitting trousers at 3148 at one point,
and twelve plausible mechanisms for the female shirt's fold were refuted by measurement. A side-by-side grid
of real fittings on real bodies answers "which looks right" far faster than another number.

Each variant is fitted on BOTH UMA bodies (one male row, one female row), then laid out in a grid of static
body snapshots with a text label per column. Nothing is saved unless --output is given, and the master is
never modified.

The pipeline is imported as a module, so its CLI defaults are used and then overridden per variant - no
289 MB reload per candidate.

Run:
  blender --background <master.blend> --python scripts/blender/BuildFittingGallery.py -- `
      --garment White_Shirt --output clothes-fit/gallery.blend --render clothes-fit/gallery.png
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import EquipClothesOnUmaBody as eq      # noqa: E402

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="BuildFittingGallery")
_p.add_argument("--garment", default="White_Shirt")
_p.add_argument("--output", default=None, help="write the laid-out scene here")
_p.add_argument("--render", default=None, help="write a contact-sheet PNG here")
_p.add_argument("--col-spacing", type=float, default=1.05)
_p.add_argument("--row-spacing", type=float, default=2.2)
_p.add_argument("--resolution", type=int, default=1800)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

# ------------------------------------------------------------------ the variants
# Chosen from what actually measured well or badly, not from a grid: the conform-path constants (rounds 23-24
# were the biggest wins of the whole effort), and the garment scale, because the hand-equipped reference puts
# the hem 29 cm lower than this pipeline does.
# Round 2 of the gallery. Variant 10 of the first round won the male vote: its arm ring sizes are right, which
# is what the uniform scale buys. So every variant below keeps garment_scale 1.30 and changes only the collar
# and the hem - the two things the vote said are wrong.
# Round 3. Column 4 of gallery 2 (collar x0.68) was judged close but still too loose, and the hem target is to
# sit at the waist or lower - "hips is way too high". So: keep garment_scale 1.30 for the arm rings, tighten the
# collar below 0.68, and push the hem BELOW the hip joint.
BASE = {"garment_scale": 1.30}
VARIANTS = [
    ("ref",   dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1)),
    ("s3",    dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.003)),
    ("s6",    dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.006)),
    ("s9",    dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.009)),
    ("s12",   dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.012)),
    ("s16",   dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.016)),
    ("s9b1",  dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.009, cuff_seat_blend=1)),
    ("s9b4",  dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=1, cuff_seat=0.009, cuff_seat_blend=4)),
    ("s9 nr", dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=0, cuff_seat=0.009)),
    ("s12 nr",dict(BASE, collar_radius=0.110, collar_follow=True, collar_standoff=0.008, hem_below_hip=0.60, chest_lift=0.035, cuff_round=0, cuff_seat=0.012)),
]
ROWS = [("Male", 0), ("Female", 1)]


def snapshot_mesh(obj, name, shift):
    """A static copy of an evaluated mesh, shifted into a grid slot. Cheaper and simpler than 20 rigged copies."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co + shift for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], tris)
    mesh.update()
    out = bpy.data.objects.new(name, mesh)
    return out


def flat_material(name, rgba, roughness=0.55):
    """A plain material. Needed because both bodies and garments render white by default, and the first
    gallery came out looking like 20 naked bodies with invisible shirts."""
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = rgba
        bsdf.inputs["Roughness"].default_value = roughness
    return mat


SKIN = flat_material("gallery-skin", (0.55, 0.47, 0.42, 1.0), 0.75)
CLOTH = flat_material("gallery-cloth", (0.92, 0.92, 0.86, 1.0), 0.35)


LABEL = None


def label_material():
    global LABEL
    if LABEL is not None:
        return LABEL
    LABEL = bpy.data.materials.new("gallery-label")
    LABEL.use_nodes = True
    nt = LABEL.node_tree
    for node in list(nt.nodes):
        nt.nodes.remove(node)
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs[0].default_value = (1.0, 0.95, 0.6, 1.0)
    emit.inputs[1].default_value = 3.0
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(emit.outputs[0], out.inputs[0])
    return LABEL


def make_label(text, location, size=0.10):
    curve = bpy.data.curves.new(type="FONT", name="label-" + text)
    curve.body = text
    curve.size = size
    curve.align_x = "CENTER"
    obj = bpy.data.objects.new("label-" + text, curve)
    obj.location = location
    obj.rotation_euler = (1.5707963, 0.0, 0.0)      # stand up, facing -Y where the camera looks
    obj.data.materials.append(label_material())
    return obj


gallery = bpy.data.collections.new("FittingGallery")
bpy.context.scene.collection.children.link(gallery)

src = bpy.data.objects.get(opts.garment)
if src is None:
    raise SystemExit("%s missing" % opts.garment)

results = []
for col, (label, overrides) in enumerate(VARIANTS):
    for body_key, row in ROWS:
        bodydef = eq.BODIES[body_key]
        body = bpy.data.objects[bodydef["mesh"]]
        rig = bpy.data.objects[bodydef["rig"]]
        origin = body.matrix_world.to_translation()
        # Rows are stacked in Z, not Y: an orthographic camera looking along Y projects two Y-separated
        # rows onto exactly the same pixels, which is how the first gallery hid the whole female row.
        slot = Vector((col * opts.col_spacing, 0.0, origin.z + row * opts.row_spacing))
        shift = slot - origin

        # restore every option to the pipeline default, then apply this variant's overrides
        eq.opts = eq._p.parse_args([])
        for attr, val in overrides.items():
            if not hasattr(eq.opts, attr):
                raise SystemExit("no such option: %s" % attr)
            setattr(eq.opts, attr, val)
        eq.opts.conform_garments = opts.garment      # conform only the piece under test
        eq.opts.garments = opts.garment
        eq.opts.report = os.path.join("A:/Zombera/clothes-fit", "gallery-last.txt")

        L = eq.measure_body(body, rig)
        bvh_data = eq.body_bvh(body)
        name = "%s_%02d_%s" % (opts.garment, col + 1, body_key)
        print("=== [%2d] %-16s %-7s ===" % (col + 1, label, body_key), flush=True)
        garment, gstats = eq.build_garment(src, name, L, rig, body, bvh_data, gallery, 4)

        b = snapshot_mesh(body, "body_%02d_%s" % (col + 1, body_key), shift)
        b.data.materials.append(SKIN)
        gallery.objects.link(b)
        g = snapshot_mesh(garment, "wear_%02d_%s" % (col + 1, body_key), shift)
        g.data.materials.append(CLOTH)
        gallery.objects.link(g)

        # the garment object the pipeline built is scaffolding once snapshotted
        bpy.data.objects.remove(garment, do_unlink=True)

        results.append((col, row, label, body_key, slot))

# labels: one per column, above the male row
for col, (label, _ov) in enumerate(VARIANTS):
    bodydef = eq.BODIES["Male"]
    body = bpy.data.objects[bodydef["mesh"]]
    top = body.matrix_world.to_translation().z
    # above the TOP row, and slightly toward the camera so the bodies cannot hide the text
    loc = Vector((col * opts.col_spacing, -0.35, top + opts.row_spacing + 2.20))
    lab = make_label(label, loc, size=0.15)
    gallery.objects.link(lab)
for body_key, row in ROWS:
    body = bpy.data.objects[eq.BODIES[body_key]["mesh"]]
    loc = Vector((-0.80 * opts.col_spacing, 0.0, body.matrix_world.to_translation().z + row * opts.row_spacing + 1.35))
    lab = make_label(body_key[:1], loc, size=0.30)
    gallery.objects.link(lab)

# ------------------------------------------------------------------ camera and light
cam_data = bpy.data.cameras.new("gallery-cam")
cam_data.type = "ORTHO"
width = (len(VARIANTS) - 1) * opts.col_spacing + 0.9
height = (len(ROWS) - 1) * opts.row_spacing + 2.4
# hide the rest of the master, BOTH ways: hide_render alone leaves the original bodies and props standing in
# the viewport, which is what put every gallery body inside a real one when orbiting the file
for ob in bpy.data.objects:
    if ob.name in gallery.objects:
        continue
    if ob.type in {"MESH", "CURVE", "FONT", "ARMATURE", "EMPTY"}:
        ob.hide_render = True
        ob.hide_viewport = True

# frame from what the gallery actually occupies, rather than from spacings alone
xs = [v.co.x for ob in gallery.objects if ob.type == "MESH" for v in ob.data.vertices]
zs = [v.co.z for ob in gallery.objects if ob.type == "MESH" for v in ob.data.vertices]
span_x = (max(xs) - min(xs)) if xs else 1.0
span_z = (max(zs) - min(zs)) if zs else 1.0
mid_x = (max(xs) + min(xs)) / 2.0 if xs else 0.0
mid_z = (max(zs) + min(zs)) / 2.0 + 0.35 if zs else 1.0
aspect = 0.55
span_z += 0.9          # room for the column labels above the top row
cam_data.ortho_scale = max(span_x * 1.06, span_z * 1.06 / aspect)
cam = bpy.data.objects.new("gallery-cam", cam_data)
scene = bpy.context.scene
scene.collection.objects.link(cam)
top_z = bpy.data.objects[eq.BODIES["Male"]["mesh"]].matrix_world.to_translation().z + 1.0
cam.location = (mid_x, -8.0, mid_z)
cam.rotation_euler = (1.5707963, 0.0, 0.0)
scene.camera = cam

light_data = bpy.data.lights.new("gallery-key", type="SUN")
light_data.energy = 4.0
light = bpy.data.objects.new("gallery-key", light_data)
light.rotation_euler = (0.9, 0.2, -0.5)
scene.collection.objects.link(light)

world = scene.world or bpy.data.worlds.new("gallery-world")
scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes.get("Background")
if bg is not None:
    bg.inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
    bg.inputs[1].default_value = 1.0

scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in \
    [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items] else "BLENDER_EEVEE"
scene.render.resolution_x = opts.resolution
scene.render.resolution_y = int(opts.resolution * 0.55)
scene.render.film_transparent = False

print("variants: %d   objects in gallery: %d" % (len(VARIANTS), len(gallery.objects)))

if opts.render:
    scene.render.filepath = opts.render
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % opts.render)

if opts.output:
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts.output))
    print("SAVED %s" % opts.output)

print("DONE_GALLERY")
