"""Step 3 - restore working UVs on the remeshed mesh by projecting from the original.

WHY THIS IS NEEDED. Quad Remesher replaces the topology; it has no UV option (its property list holds
target_count, adaptive_size, use_materials, use_normals, symmetry_* - and nothing for UVs). The four
2048x2048 textures are still packed in the file and still valid, but the remeshed mesh has no mapping
into them, so it would render as garbage. The projection below rebuilds that mapping.

HOW. For every polygon of the remeshed mesh, find the nearest surface point on the ORIGINAL mesh with
a BVH tree, then interpolate the original's UVs at that point by BARYCENTRIC coordinates. Because the
remesh lands on the same surface, its polygons sit on top of the original's, so nearest-surface is a
good correspondence - far better than Blender's nearest-vertex, which snaps a whole face corner to one
original vertex and produces a blocky, torn result.

Writes artifacts/arp-rig/qr-uv.json.
"""
import json
import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

OUT = r"A:\Zombera\artifacts\arp-rig\qr-uv.json"
SOURCE_NAME = "Nurse_original"
UV_NAME = "UVMap"

report = {}


def say(text):
    print(text, flush=True)


def main():
    source = bpy.data.objects.get(SOURCE_NAME)
    if source is None:
        say("SOURCE_NOT_FOUND %r" % SOURCE_NAME)
        return

    # The remeshed object is the selected mesh that is NOT the untouched source.
    candidates = [o for o in bpy.data.objects
                  if o.type == "MESH" and o is not source and o.name != SOURCE_NAME]
    target = bpy.context.active_object
    if target is None or target.type != "MESH" or target is source:
        meshes = [o for o in candidates if o.name != "Nurse"]
        target = meshes[0] if meshes else None
    if target is None:
        say("TARGET_NOT_FOUND candidates=%s" % [o.name for o in candidates])
        return

    say("source=%r verts=%d   target=%r verts=%d polys=%d"
        % (source.name, len(source.data.vertices),
           target.name, len(target.data.vertices), len(target.data.polygons)))

    if target.name == SOURCE_NAME:
        say("REFUSING: target is the source object")
        return

    # ---- build the BVH over the source surface, in the SOURCE's local space
    src_mesh = source.data
    src_matrix = source.matrix_world
    tgt_matrix = target.matrix_world
    to_source = src_matrix.inverted() @ tgt_matrix

    verts = [v.co.copy() for v in src_mesh.vertices]
    polys = [tuple(p.vertices) for p in src_mesh.polygons]
    tree = BVHTree.FromPolygons(verts, polys, all_triangles=False)
    say("bvh built: %d verts / %d polys" % (len(verts), len(polys)))

    # Source UV lookup: per loop, keyed by polygon.
    uv_layer_src = src_mesh.uv_layers.get(UV_NAME) or (
        src_mesh.uv_layers[0] if src_mesh.uv_layers else None)
    if uv_layer_src is None:
        say("SOURCE_HAS_NO_UV")
        return
    say("source uv layer=%r" % uv_layer_src.name)

    # ---- ensure the target has a UV layer
    if not target.data.uv_layers:
        target.data.uv_layers.new(name=UV_NAME)
        say("created uv layer on target")
    tgt_uv = target.data.uv_layers[0]

    # Cache source UVs as {poly_index: [uv per loop-corner]} in polygon vertex order.
    src_uv_by_poly = {}
    for poly in src_mesh.polygons:
        src_uv_by_poly[poly.index] = [
            uv_layer_src.data[loop_idx].uv.copy() for loop_idx in poly.loop_indices
        ]

    def barycentric(p, a, b, c):
        v0 = b - a
        v1 = c - a
        v2 = p - a
        d00 = v0.dot(v0)
        d01 = v0.dot(v1)
        d11 = v1.dot(v1)
        d20 = v2.dot(v0)
        d21 = v2.dot(v1)
        denom = d00 * d11 - d01 * d01
        if abs(denom) < 1e-12:
            return None
        v = (d11 * d20 - d01 * d21) / denom
        w = (d00 * d21 - d01 * d20) / denom
        u = 1.0 - v - w
        return u, v, w

    tgt_verts = target.data.vertices
    projected = 0
    missed = 0
    degenerate = 0

    for poly in target.data.polygons:
        vids = list(poly.vertices)
        if len(vids) < 3:
            degenerate += 1
            continue

        # Polygon centre, taken into the source's space.
        centre_local = Vector((0.0, 0.0, 0.0))
        for vi in vids:
            centre_local += tgt_verts[vi].co
        centre_local /= len(vids)
        centre_src = to_source @ centre_local

        hit = tree.find_nearest(centre_src)
        if hit is None or hit[0] is None:
            missed += 1
            continue
        location, normal, face_index, distance = hit

        src_poly = src_mesh.polygons[face_index]
        src_verts_idx = list(src_poly.vertices)
        src_uvs = src_uv_by_poly.get(face_index)
        if src_uvs is None or len(src_verts_idx) < 3:
            missed += 1
            continue

        # Triangulate the source polygon as a fan so each target corner can be interpolated.
        a = verts[src_verts_idx[0]]
        uvs_out = []
        for corner, vi in enumerate(vids):
            # Use the target corner's own position, not the centre, for a per-corner lookup.
            corner_src = to_source @ tgt_verts[vi].co
            hit_c = tree.find_nearest(corner_src)
            if hit_c is None or hit_c[0] is None:
                uvs_out.append(src_uvs[0])
                continue
            loc_c, _n, fi_c, _d = hit_c
            sp = src_mesh.polygons[fi_c]
            svi = list(sp.vertices)
            suv = src_uv_by_poly.get(fi_c)
            if suv is None or len(svi) < 3:
                uvs_out.append(src_uvs[0])
                continue
            # Fan triangle search within the source polygon.
            best_uv = suv[0]
            best_w = -1.0
            v0 = verts[svi[0]]
            for t in range(1, len(svi) - 1):
                v1 = verts[svi[t]]
                v2 = verts[svi[t + 1]]
                bary = barycentric(loc_c, v0, v1, v2)
                if bary is None:
                    continue
                u, v, w = bary
                # Inside the triangle, or the closest of the three fan triangles.
                score = min(u, v, w)
                if score > best_w:
                    best_w = score
                    best_uv = suv[0] * u + suv[t] * v + suv[t + 1] * w
            uvs_out.append(best_uv)

        # Write the UVs to this polygon's loops.
        for i, loop_index in enumerate(poly.loop_indices):
            if i < len(uvs_out):
                tgt_uv.data[loop_index].uv = uvs_out[i]
        projected += 1

    target.data.update()
    say("projected polygons=%d missed=%d degenerate=%d" % (projected, missed, degenerate))

    report["source"] = source.name
    report["target"] = target.name
    report["projected_polys"] = projected
    report["missed_polys"] = missed
    report["degenerate_polys"] = degenerate
    report["target_uv_layers"] = [uv.name for uv in target.data.uv_layers]
    report["ok"] = projected > 0

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)

    print("UV_DONE target=%r projected=%d missed=%d" % (target.name, projected, missed))
    print("UV_REPORT=%s" % OUT)


main()
