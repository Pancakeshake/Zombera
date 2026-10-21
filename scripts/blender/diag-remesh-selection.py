"""Why does `qremesher.remesh()` say "You must select one and only one object" on an extracted weapon?

Prints every piece of state the operator's guard could be reading, for the target and for everything else in
the file, then performs the same select-then-check that stage 1 does. Read-only.

Usage: blender --background --factory-startup --python diag-remesh-selection.py -- <file.blend> <object>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
path, name = args[0], args[1]

bpy.ops.wm.open_mainfile(filepath=path)

print("DIAG file=%s" % path)
print("DIAG scene=%r view_layer=%r" % (bpy.context.scene.name, bpy.context.view_layer.name))
print("DIAG bpy.data.objects = %s" % [o.name for o in bpy.data.objects])
print("DIAG view_layer.objects (raw) = %s" % [getattr(o, "name", None) for o in bpy.context.view_layer.objects])
print("DIAG scene.collection.objects = %s" % [o.name for o in bpy.context.scene.collection.objects])
for c in bpy.data.collections:
    print("DIAG collection %-16r objects=%s hide_viewport=%s hide_render=%s excluded=%s"
          % (c.name, [o.name for o in c.objects], c.hide_viewport, c.hide_render,
             c.name in [x.name for x in bpy.context.view_layer.layer_collection.children
                        if x.exclude]))

print("DIAG --- layer collection tree ---")
def walk(lc, depth=0):
    print("DIAG %s%-24r exclude=%s hide_viewport=%s  objects=%s"
          % ("  " * depth, lc.name, lc.exclude, lc.hide_viewport,
             [o.name for o in lc.collection.objects]))
    for child in lc.children:
        walk(child, depth + 1)


walk(bpy.context.view_layer.layer_collection)

print("DIAG --- per object ---")
for o in bpy.data.objects:
    in_layer = any(o is x for x in bpy.context.view_layer.objects)
    print("DIAG %-20r type=%-6s in_view_layer=%-5s hide_viewport=%-5s hide_select=%-5s "
          "hide_render=%-5s collections=%s"
          % (o.name, o.type, in_layer, o.hide_viewport, o.hide_select, o.hide_render,
             [c.name for c in o.users_collection]))

target = bpy.data.objects.get(name)
print("DIAG target=%r found=%s" % (name, target is not None))
if target is None:
    raise SystemExit(0)

# Exactly what stage 1 does, then report what the context actually sees.
bpy.context.view_layer.update()
for o in list(bpy.context.view_layer.objects):
    if o is not None:
        o.select_set(False)
target.hide_select = False
target.select_set(True)
bpy.context.view_layer.objects.active = target

sel = [o.name for o in bpy.context.selected_objects if o is not None]
print("DIAG after select_only: selected=%s active=%r" % (sel, bpy.context.view_layer.objects.active))
print("DIAG target.selected_get() = %s" % target.select_get())
print("DIAG len(selected_objects) = %d   (the operator wants exactly 1)" % len(sel))

# The operator's guard runs in a UI context; in background mode there is no window, which is itself the
# difference between this diagnostic and the GUI run.
print("DIAG windows=%d  screens=%d" % (len(bpy.context.window_manager.windows),
                                       len(bpy.data.screens)))
print("DONE_DIAG")
