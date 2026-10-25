"""Find the best quad recovery this mesh allows, across the converter's thresholds.

  blender -b clothes-fit\gloves\perfect-glove.blend --python AgentScripts\test_quad_settings.py
"""
import math

import bpy

SRC = "Swat Gloves_M"
bpy.context.view_layer.update()
src = bpy.data.objects[SRC]


def counts(ob):
    me = ob.data
    q = sum(1 for p in me.polygons if len(p.vertices) == 4)
    t = sum(1 for p in me.polygons if len(p.vertices) == 3)
    n = sum(1 for p in me.polygons if len(p.vertices) > 4)
    return len(me.polygons), q, t, n


def trial(label, face_deg, shape_deg, beautify_first, passes):
    ob = bpy.data.objects.new("T_" + label, src.data.copy())
    bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    if beautify_first:
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.beautify_fill(angle_limit=math.radians(beautify_first))
    for _ in range(passes):
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.tris_convert_to_quads(face_threshold=math.radians(face_deg),
                                           shape_threshold=math.radians(shape_deg),
                                           uvs=False, vcols=False, sharp=False, materials=False)
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.beautify_fill(angle_limit=math.radians(beautify_first or 60))
    bpy.ops.object.mode_set(mode="OBJECT")
    f, q, t, n = counts(ob)
    print("QSET|%s|face=%d shape=%d beautify=%s passes=%d|faces=%d quads=%d tris=%d ngons=%d quad_pct=%.1f"
          % (label, face_deg, shape_deg, beautify_first, passes, f, q, t, n, 100.0 * q / max(1, f)))
    bpy.data.objects.remove(ob, do_unlink=True)


print("QSET|input|faces=%d quads=%d tris=%d" % (counts(src)[0], counts(src)[1], counts(src)[2]))
for face, shape in ((40, 40), (60, 60), (90, 90), (180, 180)):
    trial("f%d_s%d" % (face, shape), face, shape, 60, 1)
trial("f180_3pass", 180, 180, 60, 3)
trial("f180_no_beautify", 180, 180, 0, 2)
print("QSET_END")
