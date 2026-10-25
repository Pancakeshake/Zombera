"""Can this Blender run a quad remesh headless? Try every path and report what actually changes the mesh.

  blender -b clothes-fit\gloves\perfect-glove.blend --python AgentScripts\test_quad_remesh.py -- \
      --object "Swat Gloves_M" --target 600
"""
import sys
import time

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


TARGET = int(opt("--target", "600"))
OBJ = opt("--object", "Swat Gloves_M")


def say(t):
    print(t, flush=True)


def stats(ob):
    me = ob.data
    q = sum(1 for f in me.polygons if len(f.vertices) == 4)
    t = sum(1 for f in me.polygons if len(f.vertices) == 3)
    return len(me.vertices), len(me.polygons), q, t


def pick():
    ob = bpy.data.objects[OBJ]
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    return ob


say("QR blender=%s target=%d object=%s" % (bpy.app.version_string, TARGET, OBJ))

ob = pick()
v0, f0, _, _ = stats(ob)
say("QR input verts=%d faces=%d" % (v0, f0))

# 1. plain operator
t = time.time()
try:
    res = bpy.ops.object.quadriflow_remesh(mode="FACES", target_faces=TARGET)
    say("QR 1 quadriflow_remesh return=%s %.2fs" % (res, time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("QR 1 EXCEPTION %s: %s" % (type(exc).__name__, exc))
v, f, q, tr = stats(ob)
say("QR 1 result verts=%d faces=%d quads=%d tris=%d changed=%s" % (v, f, q, tr, f != f0))

# 2. with a temp_override context
ob = bpy.data.objects[OBJ]
bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
t = time.time()
try:
    with bpy.context.temp_override(object=ob, active_object=ob, selected_objects=[ob],
                                   selected_editable_objects=[ob]):
        res = bpy.ops.object.quadriflow_remesh(mode="FACES", target_faces=TARGET)
    say("QR 2 temp_override return=%s %.2fs" % (res, time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("QR 2 EXCEPTION %s: %s" % (type(exc).__name__, exc))
v, f, q, tr = stats(ob)
say("QR 2 result verts=%d faces=%d quads=%d tris=%d" % (v, f, q, tr))

# 3. voxel remesh modifier - known to work headless, as a fallback
ob = bpy.data.objects[OBJ]
me_backup = ob.data.copy()
t = time.time()
try:
    m = ob.modifiers.new("vox", "REMESH")
    m.mode = "VOXEL"
    m.voxel_size = 0.0025
    bpy.ops.object.modifier_apply(modifier=m.name)
    say("QR 3 voxel remesh ok %.2fs" % (time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("QR 3 EXCEPTION %s: %s" % (type(exc).__name__, exc))
v, f, q, tr = stats(ob)
say("QR 3 result verts=%d faces=%d quads=%d tris=%d" % (v, f, q, tr))

say("QR_END")
