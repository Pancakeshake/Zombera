"""Report the real size and UV extent of a road-kit FBX.

Written because the kerb texture must be sized to the MESH, not guessed from the
settings: the kerb face height is what decides how many px/m a kerb tile gets, and
the band mesher's kerb face is only 0.30 m of a 2.5 m band with a wrapped UV. The
standalone Kerb_Straight.fbx has its own UV set and is the honest source.

Read-only. Run:
    blender.exe --background --factory-startup --python scripts/pavement/inspect_mesh.py -- <fbx...>
"""

import os
import sys

import bpy


def _argv():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def report(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)

    print("MESH_FILE=%s" % path)
    for obj in bpy.context.scene.objects:
        if obj.type != 'MESH':
            continue
        me = obj.data
        # World-space bounds, so a non-identity object transform cannot hide a
        # size difference between the mesh data and what the game instantiates.
        corners = [obj.matrix_world @ v.co for v in me.vertices]
        if not corners:
            print("OBJECT=%s EMPTY" % obj.name)
            continue
        xs = [c.x for c in corners]
        ys = [c.y for c in corners]
        zs = [c.z for c in corners]
        print("OBJECT=%s verts=%d faces=%d" % (obj.name, len(me.vertices), len(me.polygons)))
        print("  LOCAL_SIZE  x=%.4f y=%.4f z=%.4f" % (
            max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))
        print("  LOCAL_MIN   x=%.4f y=%.4f z=%.4f" % (min(xs), min(ys), min(zs)))

        uvs = me.uv_layers
        if not uvs:
            print("  UVS=none")
            continue
        layer = uvs[0]
        us = [d.uv[0] for d in layer.data]
        vs = [d.uv[1] for d in layer.data]
        print("  UV_LAYER=%s count=%d" % (layer.name, len(us)))
        print("  UV_RANGE    u=[%.4f, %.4f] v=[%.4f, %.4f]" % (
            min(us), max(us), min(vs), max(vs)))
        print("  UV_SPAN     u=%.4f v=%.4f" % (max(us) - min(us), max(vs) - min(vs)))

        mats = [m.name for m in me.materials]
        print("  MATERIALS=%s" % (mats if mats else "none"))
    print("MESH_DONE")


def main():
    targets = _argv()
    if not targets:
        print("MESH_NONE")
        return
    for t in targets:
        if os.path.isfile(t):
            report(t)
        else:
            print("MESH_MISSING=%s" % t)


main()
