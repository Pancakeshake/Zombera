"""Determine which axis each FBX presents as HEIGHT, by measuring geometry - not by parsing header flags.

WHY NOT JUST READ UpAxis. `fbx_upaxis.py` walks the binary node tree for GlobalSettings, and on these
files it reports "GlobalSettings properties not found" - so the header route is not reliable here (and its
own docstring records a byte-offset scan giving a wrong answer once already). More importantly, Blender's
FBX *importer* applies its own Y-up -> Z-up conversion on the way in, which HIDES axis differences: a file
that Unity would render rotated still re-imports upright in Blender. That is exactly the trap that let the
upside-down export ship.

So this measures something Unity's pipeline cannot fake: it exports a deliberately asymmetric marker (a box
whose height, width and depth are all different) using each candidate axis configuration, re-imports it,
and reports which axis the exporter treats as up. Comparing the same measurement on a real FBX then says
what that asset's own convention is, and therefore what Unity will do with it.

The character is T-posed, so its span is roughly: height (feet->head) the largest, arm span second,
depth smallest. Those three are well separated, which makes the axis identifiable from a re-import.

Usage:
    blender --background --factory-startup --python fbx-axis-detect.py -- <file.fbx> [more.fbx ...]
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def spans(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return (hi.x - lo.x, hi.y - lo.y, hi.z - lo.z), lo, hi


def measure_fbx(path, tag):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, use_anim=False)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        print("AX %-26s NO MESH" % tag)
        return
    obj = max(meshes, key=lambda o: len(o.data.vertices))
    (dx, dy, dz), lo, hi = spans(obj)
    order = sorted(((dx, "X"), (dy, "Y"), (dz, "Z")), reverse=True)
    print("AX %-26s spans X=%.3f Y=%.3f Z=%.3f   largest=%s smallest=%s"
          % (tag, dx, dy, dz, order[0][1], order[2][1]))
    print("AX %-26s Z(blender up) %.3f..%.3f   verts=%d"
          % ("", lo.z, hi.z, len(obj.data.vertices)))


# ---- 1. the calibration marker: a box 0.2 x 0.4 x 1.6, so height is unambiguous
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.mesh.primitive_cube_add(size=2.0)
box = bpy.context.active_object
box.name = "Marker"
box.scale = (0.1, 0.2, 0.8)          # -> 0.2 wide (X), 0.4 deep (Y), 1.6 tall (Z)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
print("AX marker built: X=%.2f Y=%.2f Z=%.2f (Z is up in Blender)"
      % (box.dimensions.x, box.dimensions.y, box.dimensions.z))

tmpdir = os.path.join(os.environ.get("TEMP", "."), "fbx-axis-detect")
os.makedirs(tmpdir, exist_ok=True)

VARIANTS = {
    "default(no flags)": {},
    "axis_up=Y": dict(axis_forward="-Z", axis_up="Y"),
    "axis_up=Z": dict(axis_forward="-Z", axis_up="Z"),
    "axis_up=Y +SCALE_ALL": dict(axis_forward="-Z", axis_up="Y",
                                 apply_scale_options="FBX_SCALE_ALL"),
}
for label, kwargs in VARIANTS.items():
    path = os.path.join(tmpdir, "marker_%s.fbx" % label.replace(" ", "_").replace("=", ""))
    bpy.ops.export_scene.fbx(filepath=path, use_selection=False, object_types={"MESH"},
                             apply_unit_scale=True, add_leaf_bones=False,
                             bake_anim=False, global_scale=1.0, **kwargs)
    measure_fbx(path, "marker %s" % label)

# ---- 2. the real assets, for comparison
for path in args:
    if os.path.isfile(path):
        measure_fbx(path, os.path.basename(path))
    else:
        print("AX MISSING %s" % path)

print("DONE_AX")
