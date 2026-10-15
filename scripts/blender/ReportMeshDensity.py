"""Report retopology-relevant stats for the zombie meshes.

Prints Blender-side vertex/triangle counts plus the UV-island and sharp-edge
counts that decide how many vertices Unity's importer will actually see
(weldVertices=1, keepQuads=0 in the FBX meta, so splits come from UV seams,
hard edges and material boundaries only).

Usage:
  blender --background --python scripts/blender/ReportMeshDensity.py -- <fbx> [<fbx> ...]
"""

import sys
import os

import bpy
import bmesh


def report(path):
    name = os.path.basename(path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if not os.path.exists(path):
        print("MISSING\t" + path)
        return

    bpy.ops.import_scene.fbx(filepath=path)

    for obj in bpy.context.scene.objects:
        if obj.type != "MESH":
            continue

        me = obj.data
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])

        tri_count = len(bm.faces)
        vert_count = len(bm.verts)

        # UV seams are the dominant reason a Blender vertex becomes several
        # Unity vertices. Count the loops that sit on a UV island boundary.
        uv_layers = bm.loops.layers.uv
        seam_loops = 0
        uv_verts = 0
        if uv_layers:
            uv_layer = uv_layers[0]
            for f in bm.faces:
                for loop in f.loops:
                    uv_verts += 1
                    uv = loop[uv_layer].uv
                    # A loop is a seam if any adjacent loop in the same vertex
                    # sits at a different UV.
                    for other in loop.vert.link_loops:
                        if other is loop:
                            continue
                        if (other[uv_layer].uv - uv).length > 1e-4:
                            seam_loops += 1
                            break

        # Sharp/edge-split boundaries: edges whose faces disagree strongly on
        # normal. Unity splits these too.
        sharp_edges = 0
        for e in bm.edges:
            if len(e.link_faces) != 2:
                continue
            try:
                angle = e.calc_face_angle(0.0)
            except ValueError:
                continue  # degenerate face; not a split reason
            if angle > 1.0472:  # 60 deg
                sharp_edges += 1

        mat_slots = len(me.materials) if me.materials else 0
        has_armature = any(m.type == "ARMATURE" for m in obj.modifiers)
        vgroups = len(obj.vertex_groups)

        print(
            "STAT\t{name}\tverts={v}\ttris={t}\tuvLoops={uv}\tseamLoops={s}\t"
            "sharpEdges={sh}\tmats={m}\tarmature={a}\tvgroups={g}".format(
                name=name,
                v=vert_count,
                t=tri_count,
                uv=uv_verts,
                s=seam_loops,
                sh=sharp_edges,
                m=mat_slots,
                a=has_armature,
                g=vgroups,
            )
        )
        bm.free()


def main():
    argv = sys.argv
    paths = argv[argv.index("--") + 1:] if "--" in argv else []
    if not paths:
        print("USAGE\tblender --background --python ReportMeshDensity.py -- <fbx> [...]")
        return
    for p in paths:
        report(p)


main()
