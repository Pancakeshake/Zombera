"""Can Quad Remesher run inside `blender --background`? Answer it on a cube before trusting a pipeline.

QuadRemesher's Blender addon shells out to an external executable and waits for it. Whether that works
without a GUI event loop is exactly the kind of thing that fails silently halfway through a long pipeline,
so it is measured here on a trivial object: enable the addon, print its properties, remesh an 8-vert cube,
and report the resulting topology or the exception verbatim.

Usage:
    blender --background --factory-startup --python qr_test.py
"""
import os
import subprocess
import sys
import time
import traceback

import bpy

print("QR blender=%s  argv=%s" % (bpy.app.version_string, sys.argv), flush=True)

ADDON = "quad_remesher_1_4"
try:
    bpy.ops.preferences.addon_enable(module=ADDON)
    print("QR addon_enable OK module=%s" % ADDON, flush=True)
except Exception:
    print("QR addon_enable FAILED:", flush=True)
    traceback.print_exc()
    raise SystemExit(1)

has_op = hasattr(bpy.ops, "qremesher")
print("QR has bpy.ops.qremesher = %s" % has_op, flush=True)
if not has_op:
    raise SystemExit("no qremesher operator after enabling")

# Report the settings surface.
scn = bpy.context.scene
if hasattr(scn, "qremesher"):
    props = [p.identifier for p in scn.qremesher.bl_rna.properties
             if not p.is_readonly and p.identifier != "rna_type"]
    print("QR scene props (%d): %s" % (len(props), props), flush=True)
else:
    print("QR WARNING: scene has no qremesher settings group", flush=True)

# A cube is enough to prove the external executable runs and returns.
bpy.ops.mesh.primitive_cube_add(size=1.0)
cube = bpy.context.active_object
cube.name = "QR_Test_Cube"
sub = cube.modifiers.new("subsurf", "SUBSURF")
sub.levels = 3
sub.render_levels = 3
bpy.ops.object.modifier_apply(modifier=sub.name)
bpy.ops.object.select_all(action="DESELECT")
cube.select_set(True)
bpy.context.view_layer.objects.active = cube
print("QR input cube verts=%d polys=%d" % (len(cube.data.vertices), len(cube.data.polygons)), flush=True)

if hasattr(scn, "qremesher"):
    scn.qremesher.target_count = 400
    scn.qremesher.adapt_quad_count = True
    scn.qremesher.use_materials = False
    scn.qremesher.use_normals = False
    scn.qremesher.symmetry_x = False
    scn.qremesher.hide_input = False

names_before = {o.name for o in bpy.data.objects}
t0 = time.time()
err = None
res = None
try:
    res = bpy.ops.qremesher.remesh()
except Exception as exc:  # noqa: BLE001
    err = "%s: %s" % (type(exc).__name__, exc)
    traceback.print_exc()
elapsed = time.time() - t0

print("QR remesh returned %r after %.1f s  error=%s" % (res, elapsed, err), flush=True)
for o in bpy.data.objects:
    if o.type == "MESH":
        marker = "NEW" if o.name not in names_before else "   "
        print("QR %s %-24s verts=%-6d polys=%-6d quads=%d"
              % (marker, o.name, len(o.data.vertices), len(o.data.polygons),
                 sum(1 for p in o.data.polygons if len(p.vertices) == 4)), flush=True)

ok = any(o.type == "MESH" and o.name not in names_before and len(o.data.polygons) > 20
         for o in bpy.data.objects)
print("QR VERDICT background_mode_works=%s" % ("YES" if ok else "NO"), flush=True)
print("DONE_QR_TEST", flush=True)
