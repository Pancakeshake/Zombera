r"""Prove the retopo did not move the surface, then write the deliverable and its FBX.

  blender -b clothes-fit\gloves\dev\retopo-uv-smart.blend --python AgentScripts\finalize_glove_retopo.py -- \
      --original clothes-fit\gloves\perfect-glove.blend --out clothes-fit\gloves\perfect-glove-retopo.blend

The retopo is only allowed to change TOPOLOGY: `tris_convert_to_quads` merges faces and `bisect_plane` adds
vertices ON existing faces, so every new vertex must lie on the old shell. That is what keeps the 4 mm hand
offset - and therefore the measured 98.8 % finger coverage - valid for the retopo.
"""
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


ORIGINAL = bpy.path.abspath(opt("--original", "clothes-fit/gloves/perfect-glove.blend"))
OUT = bpy.path.abspath(opt("--out", "clothes-fit/gloves/perfect-glove-retopo.blend"))
NAMES = ("Swat Gloves_M", "Swat Gloves_F")


def bvh_of(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return BVHTree.FromPolygons(pts, polys), pts


with bpy.data.libraries.load(ORIGINAL, link=False) as (src, dst):
    dst.objects = [n for n in src.objects if n in NAMES]

appended = {}
for ob in dst.objects:
    if ob is not None:
        bpy.context.scene.collection.objects.link(ob)
        appended[ob.name] = ob
        print("VERIFY|appended|%s|verts=%d" % (ob.name, len(ob.data.vertices)))

for name in NAMES:
    new = bpy.data.objects.get(name)
    old = appended.get(name + ".001") or next((o for n, o in appended.items() if n.startswith(name)), None)
    if new is None or old is None:
        print("VERIFY|MISSING|%s new=%s old=%s" % (name, bool(new), bool(old)))
        continue
    new_bvh, new_pts = bvh_of(new)
    old_bvh, old_pts = bvh_of(old)

    d_new = []
    for p in new_pts:
        hit = new_bvh.find_nearest(p) if False else old_bvh.find_nearest(p)
        d_new.append(hit[3] if hit[0] is not None else 9.9)
    d_old = []
    for p in old_pts:
        hit = new_bvh.find_nearest(p)
        d_old.append(hit[3] if hit[0] is not None else 9.9)

    d_new.sort()
    d_old.sort()
    print("VERIFY|%s|verts new=%d old=%d|new->old max=%.6f m median=%.6f|old->new max=%.6f m median=%.6f"
          % (name, len(new_pts), len(old_pts), d_new[-1], d_new[len(d_new) // 2], d_old[-1],
             d_old[len(d_old) // 2]))

    # remove the reference again so the deliverable holds only the new glove
    bpy.data.objects.remove(old, do_unlink=True)

for ob in NAMES:
    o = bpy.data.objects.get(ob)
    if o is not None:
        o.select_set(True)

bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("VERIFY|saved|%s" % OUT)

bpy.ops.object.select_all(action="DESELECT")
for ob in NAMES:
    o = bpy.data.objects.get(ob)
    if o is not None:
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
fbx = OUT.replace(".blend", ".fbx")
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"MESH"},
                         mesh_smooth_type="FACE", use_mesh_modifiers=True)
print("VERIFY|fbx|%s" % fbx)
print("VERIFY_END")
