"""Why does the garment not follow its rig? Print the modifier state and measure the deform directly.

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\probe_rig_follow.py -- \
      --object "Swat Gloves_M" --bone LeftArm
"""
import math
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves_M")
BONE = opt("--bone", "LeftArm")

bpy.context.view_layer.update()
ob = bpy.data.objects[NAME]
dg = bpy.context.evaluated_depsgraph_get()

print("RF|%s|parent=%s|parent_type=%s|scale=(%.4f,%.4f,%.4f)|loc=(%.4f,%.4f,%.4f)"
      % (NAME, ob.parent.name if ob.parent else "-", ob.parent_type,
         ob.scale.x, ob.scale.y, ob.scale.z, ob.location.x, ob.location.y, ob.location.z))
for m in ob.modifiers:
    print("RF|modifier|%s type=%s object=%s show_viewport=%s show_render=%s"
          % (m.name, m.type, getattr(getattr(m, "object", None), "name", "-"), m.show_viewport, m.show_render))
print("RF|vertex_groups|%d|first=%s" % (len(ob.vertex_groups), [g.name for g in ob.vertex_groups][:6]))
print("RF|visible_get=%s hide_viewport=%s hide_get=%s" % (ob.visible_get(), ob.hide_viewport, ob.hide_get()))


def world_points(obj):
    ev = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def layer_state(obj):
    """Where the object sits in the view layer, and whether that collection is excluded or hidden."""
    found = []

    def walk(lc):
        if lc.collection in obj.users_collection:
            found.append((lc.name, lc.exclude, lc.hide_viewport, lc.collection.hide_viewport))
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    return found


print("RF|collections|%s" % layer_state(ob))
for name, exclude, lc_hidden, col_hidden in layer_state(ob):
    if exclude or lc_hidden:
        print("RF|note|collection %r excluded=%s hidden=%s - a depsgraph skips it, so evaluated_get() returns "
              "the un-deformed mesh" % (name, exclude, lc_hidden))


def deform_test(tag):
    before = world_points(ob)
    rig = ob.modifiers[0].object if ob.modifiers else None
    if rig is None:
        print("RF|%s|no armature modifier" % tag)
        return
    pb = rig.pose.bones.get(BONE)
    if pb is None:
        print("RF|%s|no bone %s" % (tag, BONE))
        return
    mode, euler = pb.rotation_mode, pb.rotation_euler.copy()
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (math.radians(30.0), 0.0, 0.0)
    bpy.context.view_layer.update()
    after = world_points(ob)
    moved = max((a - b).length for a, b in zip(after, before))
    print("RF|deform|%s|max_move=%.4f m|visible=%s|rig_scale=%.4f|mesh_scale=%.4f"
          % (tag, moved, ob.visible_get(), rig.matrix_world.to_scale().x, ob.matrix_world.to_scale().x))
    pb.rotation_euler = euler
    pb.rotation_mode = mode
    bpy.context.view_layer.update()


deform_test("as-saved")

# now un-exclude the collections and try again: if the move appears, the check is measuring an unevaluated
# object rather than a rig that does not drive the garment.
for name, exclude, lc_hidden, col_hidden in layer_state(ob):
    def walk(lc):
        if lc.collection.name == name:
            lc.exclude = False
            lc.hide_viewport = False
            lc.collection.hide_viewport = False
            return
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
bpy.context.view_layer.update()
deform_test("after-unexclude")
print("RF_END")
