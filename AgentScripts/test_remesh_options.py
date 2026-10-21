"""Why did `quadriflow_remesh` change nothing in background mode, and what DOES work headless?

Stage 1 reported the operator returning cleanly in 0.0 s with the input mesh untouched, which is a
CANCELLED result, not a success. This tries every remesh path Blender exposes, printing the operator's
actual return set and the resulting face count for each, so the pipeline can be built on one that works
instead of one that quietly does nothing.

Usage:
    blender --background --factory-startup --python test_remesh_options.py -- <src.blend> [--target 2000]
"""
import sys
import time

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <src.blend> [--target N]")
PATH = args[0]
TARGET = int(args[args.index("--target") + 1]) if "--target" in args else 2000


def say(t):
    print(t, flush=True)


def stats(ob):
    me = ob.data
    q = sum(1 for f in me.polygons if len(f.vertices) == 4)
    return len(me.vertices), len(me.polygons), q


def fresh():
    bpy.ops.wm.open_mainfile(filepath=PATH)
    ob = max((o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: len(o.data.polygons))
    ob.name = "T"
    ob.data.name = "T"
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    return ob


say("RMT blender=%s target=%d src=%s" % (bpy.app.version_string, TARGET, PATH))

# ---------------------------------------------------------------- 1 QuadriFlow
ob = fresh()
v0, f0, _ = stats(ob)
say("RMT --- 1 quadriflow_remesh (minimal args) ---")
t = time.time()
try:
    res = bpy.ops.object.quadriflow_remesh(mode="FACES", target_faces=TARGET)
    say("RMT   return=%s  %.2fs" % (res, time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("RMT   EXCEPTION %s: %s" % (type(exc).__name__, exc))
v1, f1, q1 = stats(ob)
say("RMT   verts %d->%d  faces %d->%d  quads=%d  CHANGED=%s" % (v0, v1, f0, f1, q1, f1 != f0))

# try the explicit context-override form, which is how operators are driven without a window
ob = fresh()
say("RMT --- 2 quadriflow_remesh via temp_override ---")
t = time.time()
try:
    win = bpy.context.window_manager.windows[0] if bpy.context.window_manager.windows else None
    if win is None:
        say("RMT   no window available in background mode (expected)")
    with bpy.context.temp_override(object=ob, active_object=ob, selected_objects=[ob],
                                   selected_editable_objects=[ob]):
        res = bpy.ops.object.quadriflow_remesh(mode="FACES", target_faces=TARGET)
    say("RMT   return=%s  %.2fs" % (res, time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("RMT   EXCEPTION %s: %s" % (type(exc).__name__, exc))
v2, f2, q2 = stats(ob)
say("RMT   faces %d->%d quads=%d CHANGED=%s" % (f0, f2, q2, f2 != f0))

# -------------------------------------------------------------- 3 Voxel remesh
ob = fresh()
say("RMT --- 3 voxel remesh modifier ---")
t = time.time()
try:
    m = ob.modifiers.new("vox", "REMESH")
    m.mode = "VOXEL"
    m.voxel_size = 0.02
    bpy.ops.object.modifier_apply(modifier=m.name)
    say("RMT   ok %.2fs" % (time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("RMT   EXCEPTION %s: %s" % (type(exc).__name__, exc))
v3, f3, q3 = stats(ob)
say("RMT   faces=%d quads=%d" % (f3, q3))

# ------------------------------------------------------------------ 4 Decimate
ob = fresh()
say("RMT --- 4 decimate COLLAPSE to ratio that lands near target ---")
t = time.time()
try:
    m = ob.modifiers.new("dec", "DECIMATE")
    m.decimate_type = "COLLAPSE"
    m.ratio = min(1.0, TARGET * 2.0 / max(1, len(ob.data.polygons)))
    m.use_collapse_triangulate = False
    bpy.ops.object.modifier_apply(modifier=m.name)
    say("RMT   ok ratio=%.4f %.2fs" % (m.ratio, time.time() - t))
except Exception as exc:  # noqa: BLE001
    say("RMT   EXCEPTION %s: %s" % (type(exc).__name__, exc))
v4, f4, q4 = stats(ob)
say("RMT   faces=%d quads=%d tris=%d" % (f4, q4, f4 - q4))

# --------------------------------------------------------- 5 Decimate unsubdiv
ob = fresh()
say("RMT --- 5 decimate UNSUBDIVIDE ---")
try:
    m = ob.modifiers.new("dec", "DECIMATE")
    m.decimate_type = "UNSUBDIV"
    m.iterations = 2
    bpy.ops.object.modifier_apply(modifier=m.name)
except Exception as exc:  # noqa: BLE001
    say("RMT   EXCEPTION %s: %s" % (type(exc).__name__, exc))
v5, f5, q5 = stats(ob)
say("RMT   faces=%d quads=%d tris=%d" % (f5, q5, f5 - q5))

say("RMT SUMMARY quadriflow_changed=%s decimate_collapse_faces=%d unsubdiv_faces=%d"
    % (f1 != f0, f4, f5))
print("DONE_RMT")
