"""What can be done to this glove's topology headless: recover quads from the triangulated hand mesh,
and does a bisect insert a clean loop around a finger?

  blender -b clothes-fit\gloves\perfect-glove.blend --python AgentScripts\test_quadify.py
"""
import bmesh
import bpy
from mathutils import Vector

OBJ = "Swat Gloves_M"
bpy.context.view_layer.update()

ob = bpy.data.objects[OBJ]
me = ob.data


def counts(mesh):
    q = sum(1 for p in mesh.polygons if len(p.vertices) == 4)
    t = sum(1 for p in mesh.polygons if len(p.vertices) == 3)
    n = sum(1 for p in mesh.polygons if len(p.vertices) > 4)
    return len(mesh.vertices), len(mesh.polygons), q, t, n


print("QF|input|verts=%d faces=%d quads=%d tris=%d ngons=%d" % counts(me))

# --- 1. recover quads from the triangulation -------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
try:
    bpy.ops.mesh.tris_convert_to_quads(face_threshold=0.6981, shape_threshold=0.6981,
                                       uvs=True, vcols=False, sharp=False, materials=False)
    print("QF|tris_to_quads|ok")
except Exception as exc:  # noqa: BLE001
    print("QF|tris_to_quads|EXCEPTION %s" % exc)
bpy.ops.object.mode_set(mode="OBJECT")
print("QF|after_quadify|verts=%d faces=%d quads=%d tris=%d ngons=%d" % counts(me))

# --- 2. finger bones, so a loop can be placed at a real joint ---------------------------------
rig = ob.parent
if rig is None or rig.type != "ARMATURE":
    rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
names = [b.name for b in rig.data.bones] if rig else []
fingers = sorted(n for n in names if "Finger" in n or "Thumb" in n or "Hand" in n)
print("QF|rig|%s" % (rig.name if rig else "-"))
print("QF|finger_bones|%s" % ", ".join(fingers[:40]))

# --- 3. bisect one probe plane through the middle of the mesh, to see the loop insert ---------
bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()
pts = [v.co for v in bm.verts]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
mid = (lo + hi) * 0.5
before = len(bm.faces)
try:
    res = bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:],
                                 plane_co=mid, plane_no=Vector((1.0, 0.0, 0.0)),
                                 clear_inner=False, clear_outer=False, use_snap_center=False)
    new_edges = sum(1 for e in res["geom_cut"] if isinstance(e, bmesh.types.BMEdge))
    print("QF|bisect|ok new_edges=%d faces %d->%d" % (new_edges, before, len(bm.faces)))
except Exception as exc:  # noqa: BLE001
    print("QF|bisect|EXCEPTION %s" % exc)
bm.free()
print("QF_END")
