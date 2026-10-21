"""Gallery of crotch gusset variants, framed close on the crotch so the geometry can be judged.

The fit numbers do not settle this question: capping stretch took the crotch from 4.47x to 1.88x with zero edges
over 2x, and the render still showed a flat V-shaped shelf. Refining coarse faces by length then produced black
slivers. So the gusset is now detected topologically - a bridging face is one containing both a LEFT and a RIGHT
vertex - and the only open question is how wide that detection should be, which is a judgement call.

Ten variants, one row, one column per variant, all framed on the crotch. Column 1 is a control with no gusset.

Rendered on CYCLES/CPU because the GPU path crashes with EXCEPTION_ACCESS_VIOLATION on every render attempt now,
including files that rendered fine earlier.

Run:
  blender --background clothes-fit/pants-source.blend --python scripts/blender/BuildGussetGallery.py -- `
      --render clothes-fit/shots/gusset-gallery.png [--output clothes-fit/gusset-gallery.blend]
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import EquipClothesOnUmaBody as eq      # noqa: E402

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="BuildGussetGallery")
_p.add_argument("--garment", default="Camo_Hat")
_p.add_argument("--output", default=None)
_p.add_argument("--render", default=None)
_p.add_argument("--spacing", type=float, default=0.62)
_p.add_argument("--samples", type=int, default=24)
_opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

FIELD = r"A:\Zombera\clothes-fit\collar-field-all.json"
BASE = {"pants_to_bones": True, "pants_stretch_cap": 1.5, "cuff_round": 1,
        "bake_field": FIELD, "pants_boundary": 0.0}

# Column 1 is the control. The rest sweep how wide the crotch detection is, how many cuts, and the standoff.
VARIANTS = [
    ("none",   dict(BASE, gusset=False)),
    ("d04",    dict(BASE, gusset=False, hat_drop=0.040)),
    ("d08",    dict(BASE, gusset=False, hat_drop=0.080)),
    ("s92",    dict(BASE, gusset=False, hat_scale=0.92)),
    ("s88",    dict(BASE, gusset=False, hat_scale=0.88)),
    ("y12",    dict(BASE, gusset=False, hat_shift_y=-0.012)),
    ("dep80",  dict(BASE, gusset=False, hat_depth_scale=0.80)),
    ("dep70",  dict(BASE, gusset=False, hat_depth_scale=0.70)),
    ("combo1", dict(BASE, gusset=False, hat_scale=0.92, hat_drop=0.060, hat_shift_y=-0.012)),
    ("combo2", dict(BASE, gusset=False, hat_scale=0.92, hat_drop=0.060, hat_depth_scale=0.80)),
]

CROTCH = Vector((-0.016, -0.020, 1.860))     # male crotch centre, measured from the worst stretched edges
HIP_Z = 1.00                                 # LeftUpLeg head, the pivot the legs swing from
SPREAD_DEG = 0.0                            # legs apart, so the crotch can actually be seen


def spread(p, deg=SPREAD_DEG, hip_z=HIP_Z, blend=0.14):
    """Rotate each leg outward about the hip, so the crotch is visible.

    This MUST be a rotation and not a shear. A shear of 20 degrees over a 0.9 m leg displaces each foot 33 cm
    sideways, which stretches the texture down the whole leg - that is what turned the camo into spider webbing on
    every column, including the ones with no gusset at all. A rotation about the hip preserves every length, so
    the UV-mapped camo is untouched. The angle ramps in over `blend` metres below the hip so the waist does not
    get a hard crease.
    """
    if p.z >= hip_z:
        return p
    t = min(1.0, (hip_z - p.z) / max(1e-6, blend))
    t = t * t * (3.0 - 2.0 * t)
    side = 1.0 if p.x >= CROTCH.x else -1.0
    a = math.radians(deg) * side * t
    dx = p.x - CROTCH.x
    dz = p.z - hip_z
    cos_a, sin_a = math.cos(a), math.sin(a)
    return Vector((CROTCH.x + dx * cos_a - dz * sin_a, p.y, hip_z + dx * sin_a + dz * cos_a))


def snapshot(obj, name, shift, keep_uv=False):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [spread(mw @ v.co) + shift for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    uvs = None
    if keep_uv and me.uv_layers.active is not None:
        src_uv = me.uv_layers.active
        uvs = [(src_uv.data[li].uv.x, src_uv.data[li].uv.y) for li in range(len(me.loops))]
    ev.to_mesh_clear()
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], tris)
    mesh.update()
    if uvs is not None:
        # from_pydata keeps polygon order, so loop indices line up with the source and the camo survives intact.
        layer = mesh.uv_layers.new(name="UVMap")
        for i, uv in enumerate(uvs):
            layer.data[i].uv = uv
    return bpy.data.objects.new(name, mesh)


def flat_material(name, rgba, roughness=0.55):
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


SKIN = flat_material("gusset-skin", (0.55, 0.47, 0.42, 1.0), 0.75)
CLOTH = flat_material("gusset-cloth", (0.55, 0.52, 0.34, 1.0), 0.45)

gallery = bpy.data.collections.new("GussetGallery")
bpy.context.scene.collection.children.link(gallery)

src = bpy.data.objects.get(_opts.garment)
if src is None:
    raise SystemExit("%s missing" % _opts.garment)

bodydef = eq.BODIES["Male"]
body = bpy.data.objects[bodydef["mesh"]]
rig = bpy.data.objects[bodydef["rig"]]

summary = []
for col, (label, overrides) in enumerate(VARIANTS):
    eq.opts = eq._p.parse_args([])
    for attr, val in overrides.items():
        if not hasattr(eq.opts, attr):
            raise SystemExit("no such option: %s" % attr)
        setattr(eq.opts, attr, val)
    eq.opts.garments = _opts.garment
    eq.opts.conform_garments = _opts.garment
    eq.opts.report = "A:/Zombera/clothes-fit/gusset-last.txt"

    L = eq.measure_body(body, rig)
    bvh_data = eq.body_bvh(body)
    name = "%s_g%02d" % (_opts.garment, col + 1)
    print("=== [%2d] %-6s ===" % (col + 1, label), flush=True)
    garment, gstats = eq.build_garment(src, name, L, rig, body, bvh_data, gallery, 4)

    # put this column's crotch at the slot centre so the camera frames all of them identically
    slot = Vector((col * _opts.spacing, 0.0, CROTCH.z))
    shift = slot - CROTCH
    b = snapshot(body, "body_%02d" % (col + 1), shift)
    b.data.materials.append(SKIN)
    gallery.objects.link(b)
    g = snapshot(garment, "pants_%02d" % (col + 1), shift, keep_uv=True)
    _camp = None
    for _slot in src.material_slots:
        if _slot.material is not None:
            _camp = _slot.material
            break
    if _camp is not None:
        # The camo material is pure image textures, so it samples the UV map - but it also drives a NORMAL map,
        # which needs tangents. The spread shear makes every quad non-planar, so those tangents are wrong and the
        # surface reads as spider webbing. Copy the material with the normal map unlinked for the judgement shots.
        _copy = _camp.copy()
        _copy.name = _camp.name + "_flat"
        if _copy.use_nodes and _copy.node_tree is not None:
            for _l in list(_copy.node_tree.links):
                if _l.to_socket.name == "Normal":
                    _copy.node_tree.links.remove(_l)
            for _n in list(_copy.node_tree.nodes):
                if _n.type == "NORMAL_MAP":
                    _copy.node_tree.nodes.remove(_n)
        _camp = _copy
    g.data.materials.append(_camp if _camp is not None else CLOTH)
    gallery.objects.link(g)
    bpy.data.objects.remove(garment, do_unlink=True)

    summary.append((label, gstats.get("gusset", 0), len(g.data.vertices)))

print()
print("%-8s %10s %10s" % ("variant", "gusset", "verts"))
for label, newv, verts in summary:
    print("%-8s %10d %10d" % (label, newv, verts))

# labels above each column
mat = bpy.data.materials.new("gusset-label")
mat.use_nodes = True
nt = mat.node_tree
for node in list(nt.nodes):
    nt.nodes.remove(node)
emit = nt.nodes.new("ShaderNodeEmission")
emit.inputs[0].default_value = (1.0, 0.95, 0.6, 1.0)
emit.inputs[1].default_value = 4.0
out = nt.nodes.new("ShaderNodeOutputMaterial")
nt.links.new(emit.outputs[0], out.inputs[0])
for col, (label, _ov) in enumerate(VARIANTS):
    curve = bpy.data.curves.new(type="FONT", name="label-" + label)
    curve.body = label
    curve.size = 0.055
    curve.align_x = "CENTER"
    lab = bpy.data.objects.new("label-" + label, curve)
    lab.location = (col * _opts.spacing, -0.55, CROTCH.z + 0.46)
    lab.rotation_euler = (math.radians(90), 0, 0)
    curve.materials.append(mat)
    gallery.objects.link(lab)

for ob in bpy.data.objects:
    if ob.name in gallery.objects:
        continue
    if ob.type in {"MESH", "CURVE", "FONT"}:
        ob.hide_render = True
        ob.hide_viewport = True

sc = bpy.context.scene
cam_data = bpy.data.cameras.new("gusset-cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = len(VARIANTS) * _opts.spacing * 1.02
cam = bpy.data.objects.new("gusset-cam", cam_data)
sc.collection.objects.link(cam)
cam.location = ((len(VARIANTS) - 1) * _opts.spacing * 0.5, -5.0, CROTCH.z - 0.06)
cam.rotation_euler = (math.radians(90), 0.0, 0.0)
sc.camera = cam

key = bpy.data.lights.new("key", type="SUN")
key.energy = 3.2
kob = bpy.data.objects.new("key", key)
kob.rotation_euler = (math.radians(55), math.radians(10), math.radians(-30))
sc.collection.objects.link(kob)
fill = bpy.data.lights.new("fill", type="SUN")
fill.energy = 1.3
fob = bpy.data.objects.new("fill", fill)
fob.rotation_euler = (math.radians(70), 0.0, math.radians(150))
sc.collection.objects.link(fob)

sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = _opts.samples
sc.cycles.use_denoising = False
sc.render.resolution_x = 3400
sc.render.resolution_y = 940
sc.render.image_settings.file_format = "PNG"

if _opts.render:
    sc.render.filepath = _opts.render
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % _opts.render)
if _opts.output:
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(_opts.output))
    print("SAVED %s" % _opts.output)
print("labels created:", len([o for o in gallery.objects if o.type == "FONT"]))
print("PROBE_DONE")
