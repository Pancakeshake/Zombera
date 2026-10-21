"""Find the FBX export flags that produce geometry a consumer reads at the right size.

THE BUG THIS SOLVES. The placed model imported into Unity 100x too large:

    Nurse_Retopo
      Armature  localScale=(100, 100, 100)
      Nurse     localScale=(100, 100, 100)
    WORLD bounds size = (1.768, 2.002, 1.579)      <- for a 1.7 m character

Reading the bytes of both files shows the global settings are IDENTICAL (UnitScaleFactor = 1.0,
UpAxis = 1) - so the problem is not what the file declares, it is what Blender WROTE. With
`apply_scale_options="FBX_SCALE_NONE"` the geometry stays in Blender metres while the FBX unit is
centimetres, and the exporter compensates by putting a x100 scale on the object nodes. A consumer either
applies that node (100x too big, which is what Unity did) or ignores it (correct) - but it should never
be there.

This exports the same rig under each candidate flag set and measures the resulting geometry size, so the
right combination is chosen by measurement rather than assumption.

Usage: blender -b --factory-startup --python fbx_export_flags_test.py -- <rigged.blend> <outdir>
"""
import os
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <rigged.blend> <outdir>")
SRC, OUTDIR = args[0], args[1]
os.makedirs(OUTDIR, exist_ok=True)


def local_extents(obj):
    xs = [v.co.x for v in obj.data.vertices]
    ys = [v.co.y for v in obj.data.vertices]
    zs = [v.co.z for v in obj.data.vertices]
    return (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))


def armature_head_span(arm):
    """Distance between the lowest and highest bone head, in ARMATURE-LOCAL units.

    For the original asset this is 98.8 (centimetres); for a metres-based rig it is ~0.99. That single
    number says which unit the skeleton is stored in, independently of any object transform.
    """
    zs = [b.head_local.z for b in arm.data.bones]
    return max(zs) - min(zs)


CANDS = {
    # name: kwargs
    "A_none":        dict(apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", global_scale=1.0),
    "B_all":         dict(apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", global_scale=1.0),
    "C_nounit":      dict(apply_unit_scale=False, apply_scale_options="FBX_SCALE_NONE", global_scale=1.0),
    "D_all_g01":     dict(apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", global_scale=0.01),
    "E_nounit_g100": dict(apply_unit_scale=False, apply_scale_options="FBX_SCALE_NONE", global_scale=100.0),
}

# The rig is loaded once per candidate so no candidate can contaminate the next.
for name, kw in CANDS.items():
    bpy.ops.wm.open_mainfile(filepath=SRC)
    target = bpy.data.objects.get("Nurse")
    arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    le = local_extents(target)
    span = armature_head_span(arm)
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = target
    path = os.path.join(OUTDIR, "%s.fbx" % name)
    try:
        bpy.ops.export_scene.fbx(
            filepath=path, use_selection=True, object_types={"MESH", "ARMATURE"},
            use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
            add_leaf_bones=False, bake_anim=False, path_mode="AUTO", embed_textures=False, **kw)
        note = "ok"
    except Exception as exc:  # noqa: BLE001
        note = "FAILED: %s" % exc
    size = os.path.getsize(path) if os.path.exists(path) else 0
    print("CAND %-14s meshLocalZ=%.4f boneSpan=%.4f  ->  %s  (%.2f MB)"
          % (name, le[2], span, note, size / 1024 / 1024), flush=True)

print("DONE_FLAGTEST")
