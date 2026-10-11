"""Inspect the imported apron mesh: size, orientation, materials, topology.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/inspect_fbx.py -- \
        --fbx A:\\Zombera\\Assets\\00_Inbox\\Meshy\\Meshy_AI_Futuristic_Platform_1010065808_generate.fbx
"""

import os
import sys

import bmesh
import bpy
from mathutils import Vector


def _arg(name, default=None):
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


def main():
    fbx = _arg("fbx")
    if not fbx or not os.path.isfile(fbx):
        print("FBX_FAILED not found: %r" % fbx)
        raise SystemExit(1)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx)

    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    print("FBX_MESH_OBJECTS=%d" % len(meshes))
    total = 0
    for o in meshes:
        me = o.data
        tris = sum(len(p.vertices) - 2 for p in me.polygons)
        total += tris
        vs = [o.matrix_world @ v.co for v in me.vertices]
        lo = Vector((min(p.x for p in vs), min(p.y for p in vs), min(p.z for p in vs)))
        hi = Vector((max(p.x for p in vs), max(p.y for p in vs), max(p.z for p in vs)))
        size = hi - lo
        print("FBX_OBJ %s" % o.name)
        print("   verts=%d polys=%d tris=%d" % (len(me.vertices), len(me.polygons), tris))
        print("   materials=%s" % [m.name if m else None for m in me.materials])
        print("   uv_layers=%s" % [u.name for u in me.uv_layers])
        print("   size X=%.4f Y=%.4f Z=%.4f" % (size.x, size.y, size.z))
        print("   min=(%.4f,%.4f,%.4f) max=(%.4f,%.4f,%.4f)" % (
            lo.x, lo.y, lo.z, hi.x, hi.y, hi.z))
        print("   matrix_scale=%s" % [round(s, 4) for s in o.matrix_world.to_scale()])
        bm = bmesh.new()
        bm.from_mesh(me)
        print("   nonmanifold=%d boundary=%d shells_est=%d" % (
            sum(1 for e in bm.edges if not e.is_manifold),
            sum(1 for e in bm.edges if e.is_boundary),
            len(bm.verts)))
        bm.free()

    print("FBX_TOTAL_TRIS=%d" % total)
    # Which way is "up" and where is the flat bottom? An apron sits on the ground, so the
    # face it rests on and the height it rises to both matter for placement.
    for o in meshes:
        me = o.data
        F = [tuple(p.vertices) for p in me.polygons if len(p.vertices) == 3]
        if not F:
            continue
        import numpy as np
        V = np.array([tuple(v.co) for v in me.vertices], dtype=np.float64)
        T = np.array(F, dtype=np.int64)
        n = np.cross(V[T[:, 1]] - V[T[:, 0]], V[T[:, 2]] - V[T[:, 0]])
        n /= (np.linalg.norm(n, axis=1, keepdims=True) + 1e-15)
        up = int((n[:, 1] > 0.7).sum())
        dn = int((n[:, 1] < -0.7).sum())
        side = len(T) - up - dn
        print("FBX_NORMALS %s: up(+Y)=%d down(-Y)=%d side=%d" % (o.name, up, dn, side))
    print("FBX_DONE")


if __name__ == "__main__":
    main()
