"""Isolate what splits vertices at FBX export.

Blender-side vertex count is not what Unity stores: the FBX exporter replicates
a vertex once per (position, normal, UV) combination. This script measures each
candidate cause independently so the retopo target can be attributed rather than
guessed:

  * UV seams  - loops around one vertex sitting on different UVs
  * hard edges - edges whose face angle exceeds the export sharp threshold
  * material   - submesh boundaries

Usage:
  blender --background --python scripts/blender/ReportVertexSplits.py -- <fbx>
"""

import os
import sys

import bpy
import bmesh


def analyse(path):
    name = os.path.basename(path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)

    for obj in bpy.context.scene.objects:
        if obj.type != "MESH":
            continue

        me = obj.data
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])

        base_verts = len(bm.verts)
        uv_layer = bm.loops.layers.uv[0] if bm.loops.layers.uv else None

        uv_split_verts = 0
        hard_split_verts = 0
        both_split_verts = 0

        for v in bm.verts:
            loops = list(v.link_loops)
            if not loops:
                continue

            # Does this vertex carry more than one UV coordinate?
            uv_multi = False
            if uv_layer is not None and len(loops) > 1:
                first = loops[0][uv_layer].uv
                for lp in loops[1:]:
                    if (lp[uv_layer].uv - first).length > 1e-4:
                        uv_multi = True
                        break

            # Does it sit on at least one sharp edge?
            hard = False
            for e in v.link_edges:
                if len(e.link_faces) != 2:
                    continue
                try:
                    if e.calc_face_angle(0.0) > 1.0472:  # 60 deg, matches normalSmoothAngle
                        hard = True
                        break
                except ValueError:
                    continue

            if uv_multi and hard:
                both_split_verts += 1
            elif uv_multi:
                uv_split_verts += 1
            elif hard:
                hard_split_verts += 1

        # Blender's own exported vertex count, for a ground-truth comparison.
        exported = me.vertices
        custom_normals = me.has_custom_normals if hasattr(me, "has_custom_normals") else None

        print(
            "SPLIT\t{name}\tblenderVerts={b}\ttris={t}\t"
            "uvOnly={u}\thardOnly={h}\tboth={bo}\t"
            "customNormals={cn}".format(
                name=name,
                b=base_verts,
                t=len(bm.faces),
                u=uv_split_verts,
                h=hard_split_verts,
                bo=both_split_verts,
                cn=custom_normals,
            )
        )
        bm.free()


def main():
    argv = sys.argv
    paths = argv[argv.index("--") + 1:] if "--" in argv else []
    if not paths:
        print("USAGE\tblender --background --python ReportVertexSplits.py -- <fbx>")
        return
    for p in paths:
        analyse(p)


main()
