"""Replicate evaluated_world_points() open/measure/close around a pose change, on the fitted glove."""
import math

import bpy

obj = bpy.data.objects["Swat Gloves_M"]
rig = obj.modifiers[0].object


def points(obj):
    opened = []

    def walk(lc):
        if lc.collection in obj.users_collection and (lc.exclude or lc.hide_viewport):
            opened.append((lc, lc.exclude, lc.hide_viewport))
            lc.exclude = False
            lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)

    walk(bpy.context.view_layer.layer_collection)
    if opened:
        bpy.context.view_layer.update()
    try:
        dg = bpy.context.evaluated_depsgraph_get()
        ev = obj.evaluated_get(dg)
        me = ev.to_mesh()
        mw = obj.matrix_world
        pts = [mw @ v.co for v in me.vertices]
        ev.to_mesh_clear()
        return pts, [lc.name for lc, _e, _h in opened]
    finally:
        for lc, exclude, hidden in opened:
            lc.exclude = exclude
            lc.hide_viewport = hidden
        if opened:
            bpy.context.view_layer.update()


before, opened1 = points(obj)
pb = rig.pose.bones["LeftArm"]
pb.rotation_mode = "XYZ"
pb.rotation_euler = (math.radians(30.0), 0.0, 0.0)
bpy.context.view_layer.update()
after, opened2 = points(obj)
print("OC|opened_first=%s opened_second=%s" % (opened1, opened2))
print("OC|max_move=%.4f m visible_now=%s" % (max((a - b).length for a, b in zip(after, before)), obj.visible_get()))
print("OC_END")
