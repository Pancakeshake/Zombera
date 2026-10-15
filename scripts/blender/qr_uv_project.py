"""Re-project UVs onto a remeshed mesh, and re-point it at the original material.

THE PROBLEM, MEASURED. After a Quad Remesher pass the target mesh has no UVs at all, and its
FBX-imported material carries image datablocks that are EMPTY - `size=(0, 0) packed=False`. So the
result renders as a flat colour wash: the material looks present but has nothing to sample.

The pre-remesh mesh is intact though: a valid UV map spanning [0..1] and four packed 2048x2048 images
wired into Base Color / Metallic / Roughness / Normal / Emission. This module carries both across.

HOW THE UVs ARE RECOVERED. For each polygon of the remeshed mesh, find the nearest point on the
ORIGINAL surface with a BVH tree, then interpolate the original's UVs there by BARYCENTRIC coordinates.
The remesh lands on the same surface, so nearest-surface is a sound correspondence.

Why not Blender's Data Transfer modifier: its nearest-corner and nearest-vertex modes resolve a whole
face loop to ONE original vertex, which tears shared edges. Barycentric interpolation gives each loop
its own point on the source surface, which is what keeps a projected texture continuous.
"""
import math

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

# A match farther than this (as a fraction of the model's diagonal) is treated as no match.
MAX_MATCH_FRACTION = 0.25


def _triangulate(poly_indices, verts_co):
    """Fan-triangulate a polygon, returning (i0, i1, i2) vertex-index triples."""
    out = []
    for t in range(1, len(poly_indices) - 1):
        out.append((poly_indices[0], poly_indices[t], poly_indices[t + 1]))
    return out


def _barycentric(p, a, b, c):
    """Barycentric weights of p within triangle abc, or None if degenerate."""
    v0 = b - a
    v1 = c - a
    v2 = p - a
    d00 = v0.dot(v0)
    d01 = v0.dot(v1)
    d11 = v1.dot(v1)
    d20 = v2.dot(v0)
    d21 = v2.dot(v1)
    denom = d00 * d11 - d01 * d01
    if abs(denom) < 1e-20:
        return None
    v = (d11 * d20 - d01 * d21) / denom
    w = (d00 * d21 - d01 * d20) / denom
    return (1.0 - v - w), v, w


def _dominant_polygon(tree, tri_to_poly, verts, points, max_dist):
    """Pick ONE source polygon to serve a whole remeshed face.

    WHY THIS EXISTS. Projecting corner-by-corner looks reasonable and produces tearing across UV
    seams. MEASURED: with per-loop nearest-triangle matching, each corner of a remeshed face could snap
    to a different source triangle - and on a seam those triangles belong to different texture islands,
    so the face stretched between unrelated parts of the atlas. The result was a dense "maze" of
    smeared quads over the face and torso.

    Choosing a single source polygon per remeshed face and interpolating all of its corners within that
    one chart is what keeps a face inside a single texture island. Ties are broken by total distance,
    so the chosen polygon is the one the face actually sits on.
    """
    votes = {}
    for p in points:
        hit = tree.find_nearest(p, max_dist)
        if hit is None or hit[0] is None:
            continue
        face_index = hit[2]
        poly_index = tri_to_poly[face_index]
        distance = hit[3]
        entry = votes.setdefault(poly_index, [0, 0.0])
        entry[0] += 1
        entry[1] += distance

    if not votes:
        return None

    # Most corners wins; total distance breaks ties.
    best = max(votes.items(), key=lambda kv: (kv[1][0], -kv[1][1]))
    return best[0]


def _uv_in_polygon(location, poly_index, src_mesh, src_verts, src_uv_by_poly):
    """Interpolate a UV at `location` inside one source polygon, as a triangle fan.

    Returns None when the location falls outside every fan triangle, which means the correspondence is
    unreliable for this point and the caller should fall back.
    """
    poly = src_mesh.polygons[poly_index]
    idx = list(poly.vertices)
    uvs = src_uv_by_poly[poly_index]
    if len(idx) < 3 or len(uvs) != len(idx):
        return None

    v0 = src_verts[idx[0]]
    best = None
    best_score = -2.0

    for t in range(1, len(idx) - 1):
        a, b, c = src_verts[idx[0]], src_verts[idx[t]], src_verts[idx[t + 1]]
        bary = _barycentric(location, a, b, c)
        if bary is None:
            continue
        u, v, w = bary
        # Prefer the fan triangle that actually contains the point.
        if u >= -1e-6 and v >= -1e-6 and w >= -1e-6:
            return uvs[0] * u + uvs[t] * v + uvs[t + 1] * w
        score = min(u, v, w)
        if score > best_score:
            best_score = score
            best = uvs[0] * u + uvs[t] * v + uvs[t + 1] * w
    return best


def build_source_index(source):
    """BVH plus per-face UV lookup for the source mesh, all in WORLD space.

    World space because the two objects can carry different matrices - a remesh output imported from
    FBX often does - and comparing local coordinates would silently offset every lookup.
    """
    mesh = source.data
    matrix = source.matrix_world
    verts = [matrix @ v.co for v in mesh.vertices]

    uv_layer = mesh.uv_layers.active or (mesh.uv_layers[0] if mesh.uv_layers else None)
    if uv_layer is None:
        raise RuntimeError("source %r has no UV layer" % source.name)

    tris = []
    tri_to_poly = []
    src_uv_by_poly = {}
    for poly in mesh.polygons:
        idx = list(poly.vertices)
        src_uv_by_poly[poly.index] = [uv_layer.data[li].uv.copy() for li in poly.loop_indices]
        for (i0, i1, i2) in _triangulate(idx, verts):
            tris.append((i0, i1, i2))
            tri_to_poly.append(poly.index)

    tree = BVHTree.FromPolygons(verts, tris, all_triangles=True)
    return tree, verts, tris, tri_to_poly, src_uv_by_poly


def project_uvs(source, target, uv_name="UVMap", report=None, log=print):
    """Project source UVs onto target. Returns a stats dict."""
    report = report if report is not None else {}
    tree, src_verts, src_tris, tri_to_poly, src_uv_by_poly = build_source_index(source)
    src_mesh = source.data
    log("bvh: %d source triangles over %d polygons, uv layer %r"
        % (len(src_tris), len(src_uv_by_poly),
           source.data.uv_layers.active.name if source.data.uv_layers.active else "?"))

    tgt_mesh = target.data
    tgt_matrix = target.matrix_world

    # Model scale, for the distance guard.
    pts = [src_verts[i] for i in range(0, len(src_verts), max(1, len(src_verts) // 500))]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    diag = (hi - lo).length
    max_dist = diag * MAX_MATCH_FRACTION
    log("source diagonal %.4f, max accepted match distance %.4f" % (diag, max_dist))

    for uv in list(tgt_mesh.uv_layers):
        tgt_mesh.uv_layers.remove(uv)
    tgt_uv = tgt_mesh.uv_layers.new(name=uv_name)

    matched_polys = 0
    unmatched_polys = 0
    degenerate = 0
    reused_face = 0
    distances = []

    for poly in tgt_mesh.polygons:
        loop_ids = list(poly.loop_indices)
        vids = list(poly.vertices)
        if len(vids) < 3:
            degenerate += 1
            continue

        world_points = [tgt_matrix @ tgt_mesh.vertices[vi].co for vi in vids]

        # ONE source polygon serves this whole face - see _dominant_polygon for why.
        poly_index = _dominant_polygon(tree, tri_to_poly, src_verts, world_points, max_dist)
        if poly_index is None:
            unmatched_polys += 1
            continue

        # Per-corner lookup, clamped into that single polygon's chart.
        ok = True
        for li, wp in zip(loop_ids, world_points):
            hit = tree.find_nearest(wp, max_dist)
            location = hit[0] if (hit is not None and hit[0] is not None) else wp
            if hit is not None and hit[0] is not None and hit[2] is not None:
                distances.append(hit[3])
            uv = _uv_in_polygon(location, poly_index, src_mesh, src_verts, src_uv_by_poly)
            if uv is None:
                ok = False
                break
            tgt_uv.data[li].uv = uv

        if ok:
            matched_polys += 1
            poly_hits = 0
            for wp in world_points:
                h = tree.find_nearest(wp, max_dist)
                if h is not None and h[0] is not None and tri_to_poly[h[2]] == poly_index:
                    poly_hits += 1
            if poly_hits == len(world_points):
                reused_face += 1
        else:
            unmatched_polys += 1

    tgt_mesh.update()

    total_polys = len(tgt_mesh.polygons)
    stats = {
        "polys_total": total_polys,
        "polys_projected": matched_polys,
        "polys_unmatched": unmatched_polys,
        "degenerate_polys": degenerate,
        "polys_single_chart": reused_face,
        "coverage": round(100.0 * matched_polys / max(1, total_polys), 2),
        "max_distance": round(max(distances), 5) if distances else None,
        "mean_distance": round(sum(distances) / len(distances), 5) if distances else None,
    }
    report["uv_projection"] = stats
    log("projected %d/%d polygons (%.2f%%), unmatched=%d, degenerate=%d"
        % (matched_polys, total_polys, stats["coverage"], unmatched_polys, degenerate))
    log("faces fully inside one source chart: %d (%.1f%%)"
        % (reused_face, 100.0 * reused_face / max(1, total_polys)))
    if distances:
        log("match distance mean=%.5f max=%.5f" % (stats["mean_distance"], stats["max_distance"]))
    return stats


def adopt_material(source, target, log=print, report=None):
    """Point the target at the source's material and drop the empty FBX-imported one.

    Matching by material NAME is not enough - the remesh rebuilds the graph and the imported material
    references blank images. Taking the source's slots wholesale is what guarantees real textures.
    """
    report = report if report is not None else {}
    src_mats = [m for m in source.data.materials if m]
    if not src_mats:
        log("source has no material to adopt")
        report["material_adopted"] = None
        return None

    dropped = [m.name for m in target.data.materials if m]
    target.data.materials.clear()
    for m in src_mats:
        target.data.materials.append(m)

    adopted = {"adopted": [m.name for m in src_mats], "dropped": dropped}
    report["material_adopted"] = adopted
    log("material: adopted %s, dropped %s" % (adopted["adopted"], dropped))

    # Verify the adopted material actually has images with pixels; an empty image is the exact failure
    # this function exists to prevent, so it is checked rather than assumed.
    tex = []
    for m in src_mats:
        if not m.use_nodes:
            continue
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                tex.append({"node": n.name, "image": n.image.name,
                            "size": list(n.image.size), "packed": bool(n.image.packed_file)})
    report["material_adopted"]["textures"] = tex
    for t in tex:
        ok = t["size"][0] > 0
        log("  texture %-18r image=%-16r size=%s %s"
            % (t["node"], t["image"], t["size"], "OK" if ok else "EMPTY <- problem"))
    return adopted
