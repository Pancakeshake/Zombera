import bpy
import bmesh
from mathutils import Vector

for name in ("Swat Gloves_M", "Swat Gloves_F"):
    obj = bpy.data.objects.get(name)
    if obj is None:
        continue
    mesh = obj.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    nonmanifold = [e for e in bm.edges if len(e.link_faces) > 2]
    loose = [v for v in bm.verts if not v.link_faces]
    origin = obj.matrix_world.translation
    world = [obj.matrix_world @ e.verts[0].co for e in boundary]
    print("MESH %-16s faces=%d boundary_edges=%d nonmanifold=%d loose_verts=%d" % (name, len(bm.faces), len(boundary), len(nonmanifold), len(loose)), flush=True)
    if boundary:
        # cluster boundary edges by distance from the object's cuff plane (highest Z on this hand)
        zs = sorted((p.z for p in world))
        low = sum(1 for z in zs if z < zs[0] + 0.05)
        print("   boundary z range %.3f..%.3f   within 5cm of lowest: %d   above that: %d" % (zs[0], zs[-1], low, len(zs) - low), flush=True)
        for p in world[:8]:
            print("   edge at world (%.3f, %.3f, %.3f)" % (p.x, p.y, p.z), flush=True)
    bm.free()
