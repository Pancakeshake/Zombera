"""Read-only garment feature probe for the chest-garment fit logic (measurement step only).

Run:
    blender --background <blend> --python AgentScripts/analyse_garment.py -- \
        --object <name> --out <json> [--body <UMA body object>]

World space, evaluated mesh (armature modifiers applied). Measures, and never writes anything except
the JSON named by --out (the blend is never saved):

  1. vertex/face counts and mesh islands (main shell share; every other island's faces, area, height);
  2. every boundary loop (verts, centre as height fraction + lateral offset, mean radius, roundness,
     best-fit plane normal);
  3. opening classification in the garment's own frame: hem (lowest large torso loop), collar (highest
     central loop), two cuffs (lateral loops), everything else `other` with a reason, and
     `openings_correct` = exactly one of each with radius > 3% of garment height;
  4. authored arm pose: sleeve angle below horizontal from the estimated shoulder (top-lateral extreme
     where the torso-to-sleeve cross-section becomes thin) to each cuff centre;
  5. collar top height above the shoulder line, plus `collar_type` low/high at a 3 cm threshold;
  6. double-wall share and median wall gap (ray cast +/- face normal, 3% of height window);
  7. with --body: faces whose normal points into the body, and nearest-body distance max/p95.

The frame assumption is world +Z up, +X lateral, +Y forward. It is reported in the JSON so a garment
authored in another frame is visible rather than silently mis-classified.
"""

import argparse
import json
import math
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

UP = Vector((0.0, 0.0, 1.0))
SIDE_NAMES = {1: "left", -1: "right"}
CENTRAL_BAND = 0.30      # fraction of garment X width treated as "around the torso"
MIN_OPENING_FRAC = 0.03  # an opening's mean radius must exceed 3% of garment height
COLLAR_LOW_M = 0.03      # collar_type threshold above the shoulder line
WALL_WINDOW_FRAC = 0.03  # survey method: another face within 3% of garment height along the normal


def _args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Read-only garment feature probe (world space).")
    parser.add_argument("--object", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--body", default=None, help="UMA body object for fitted-output checks")
    return parser.parse_args(argv)


def _r(value, digits=6):
    return None if value is None else round(float(value), digits)


def _eval_mesh(obj):
    """World-space verts, face index tuples and world face normals of the evaluated mesh."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    matrix = ev.matrix_world.copy()
    verts = [matrix @ v.co for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    normal_matrix = matrix.to_3x3().inverted().transposed()
    normals = [(normal_matrix @ p.normal).normalized() for p in mesh.polygons]
    ev.to_mesh_clear()
    return verts, polys, normals


def _find_body(name):
    obj = bpy.data.objects.get(name)
    if obj is not None and obj.type == "MESH":
        return obj
    for candidate in bpy.data.objects:
        if candidate.type == "MESH" and name.lower() in candidate.name.lower():
            return candidate
    return None


def _poly_area(points, poly):
    if len(poly) < 3:
        return 0.0
    a = points[poly[0]]
    total = 0.0
    for i in range(1, len(poly) - 1):
        total += (points[poly[i]] - a).cross(points[poly[i + 1]] - a).length * 0.5
    return total


def _components(edges):
    """Connected components of an undirected edge list, as vertex-index sets."""
    neighbours = {}
    for i, j in edges:
        neighbours.setdefault(i, set()).add(j)
        neighbours.setdefault(j, set()).add(i)
    seen, out = set(), []
    for start in neighbours:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in neighbours[v]:
                if n not in seen:
                    seen.add(n)
                    stack.append(n)
        out.append(sorted(comp))
    return out


def _boundary_edges(polys):
    use = {}
    for poly in polys:
        for a in range(len(poly)):
            i, j = poly[a], poly[(a + 1) % len(poly)]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    return [edge for edge, count in use.items() if count == 1]


def _islands(verts, polys):
    edges = []
    for poly in polys:
        for a in range(len(poly)):
            i, j = poly[a], poly[(a + 1) % len(poly)]
            edges.append((i, j) if i < j else (j, i))
    rows = []
    for comp in _components(edges):
        members = set(comp)
        faces = 0
        area = 0.0
        centre = Vector((0.0, 0.0, 0.0))
        for poly in polys:
            if poly and poly[0] in members:
                faces += 1
                area += _poly_area(verts, poly)
                for i in poly:
                    centre += verts[i]
        if faces:
            centre /= max(1, sum(len(p) for p in polys if p and p[0] in members))
        rows.append({"verts": len(comp), "faces": faces, "area_m2": _r(area), "centre": centre})
    rows.sort(key=lambda row: row["faces"], reverse=True)
    return rows


def _plane_fit(points):
    """In-plane centre, mean/min/max radius and the plane normal (smallest PCA axis)."""
    if len(points) < 3:
        centre = sum(points, Vector()) / len(points)
        return centre, 0.0, 0.0, 0.0, Vector((0.0, 0.0, 1.0))
    arr = np.array([[p.x, p.y, p.z] for p in points])
    centre = Vector(arr.mean(axis=0))
    centred = arr - arr.mean(axis=0)
    _u, _s, vh = np.linalg.svd(centred, full_matrices=False)
    normal = Vector(vh[2]).normalized()
    axis_u = Vector(vh[0]).normalized()
    axis_v = normal.cross(axis_u).normalized()
    radii = []
    for p in points:
        d = p - centre
        radii.append(math.hypot(d.dot(axis_u), d.dot(axis_v)))
    return centre, float(np.mean(radii)), float(min(radii)), float(max(radii)), normal


def _loop_rows(verts, polys, min_z, height, centre_xy):
    loops = []
    for comp in _components(_boundary_edges(polys)):
        points = [verts[i] for i in comp]
        centre, mean_r, min_r, max_r, normal = _plane_fit(points)
        if mean_r > 1e-9:
            roundness = min_r / max_r if max_r > 1e-9 else 0.0
        else:
            roundness = 0.0
        lateral = math.hypot(centre.x - centre_xy.x, centre.y - centre_xy.y)
        loops.append({
            "verts": len(comp),
            "_indices": comp,
            "centre": [_r(c) for c in centre],
            "centre_z": _r(centre.z),
            "z_frac": _r((centre.z - min_z) / height) if height > 0 else None,
            "signed_x": _r(centre.x - centre_xy.x),
            "lateral_offset_m": _r(lateral),
            "mean_radius_m": _r(mean_r),
            "min_radius_m": _r(min_r),
            "max_radius_m": _r(max_r),
            "radius_frac_of_height": _r(mean_r / height) if height > 0 else None,
            "roundness": _r(roundness),
            "normal": [_r(c) for c in normal],
            "top_z": _r(max(point.z for point in points)),
        })
    loops.sort(key=lambda row: row["centre_z"])
    for i, row in enumerate(loops):
        row["index"] = i
    return loops


def _classify(loops, width, height):
    """Assign hem/collar/cuffs, keep every other loop as `other` with a reason."""
    band = CENTRAL_BAND * width
    half = width * 0.5
    min_r = MIN_OPENING_FRAC * height
    usable = [row for row in loops
              if row["verts"] >= 8 and row["mean_radius_m"] >= min_r]
    central = [row for row in usable if row["lateral_offset_m"] <= band]
    lateral = [row for row in usable if row["lateral_offset_m"] > band]
    hem_pool = [row for row in central if row["z_frac"] is not None and row["z_frac"] <= 0.30]
    hem = min(hem_pool, key=lambda row: row["centre_z"]) if hem_pool else None
    collar_pool = [row for row in central if row is not hem
                   and row["z_frac"] is not None and row["z_frac"] >= 0.75]
    collar = max(collar_pool, key=lambda row: row["centre_z"]) if collar_pool else None
    cuffs = []
    cuff_pool = [row for row in lateral if row["lateral_offset_m"] >= 0.65 * half]
    for side in (1, -1):
        pool = [row for row in cuff_pool if row["signed_x"] * side > 0]
        if pool:
            cuffs.append(max(pool, key=lambda row: abs(row["signed_x"])))
    chosen = {id(hem), id(collar)} | {id(row) for row in cuffs}
    for row in loops:
        row["class"] = "other"
        if row is hem:
            row["class"] = "hem"
        elif row is collar:
            row["class"] = "collar"
        elif row in cuffs:
            row["class"] = "cuff"
        elif row["verts"] < 8:
            row["reason"] = "tiny (<8 verts)"
        elif row["mean_radius_m"] < min_r:
            row["reason"] = "radius below 3% of height"
        elif row["lateral_offset_m"] <= band:
            row["reason"] = "central loop outside the hem/collar height window"
        else:
            row["reason"] = "lateral loop outside the cuff band"
        row["_chosen"] = id(row) in chosen
    missing = []
    if hem is None:
        missing.append("hem")
    if collar is None:
        missing.append("collar")
    for side in (1, -1):
        if not any(row["signed_x"] * side > 0 for row in cuffs):
            missing.append("%s cuff" % SIDE_NAMES[side])
    extra = [{"index": i, "reason": row.get("reason", "extra")}
             for i, row in enumerate(loops) if not row.get("_chosen")]
    return {
        "hem": hem["index"] if hem is not None else None,
        "collar": collar["index"] if collar is not None else None,
        "cuffs": [row["index"] for row in cuffs],
        "missing": missing,
        "extra": extra,
        "openings_correct": (hem is not None and collar is not None and len(cuffs) == 2
                             and not missing and not extra),
    }


def _shoulder(verts, side, max_x, cx, exclude):
    """Arm-axis proxy in the outer sleeve band, plus the shoulder-line point.

    `axis` is the centre of the sleeve cross-section in the 60-75% |x| band (the tube centre, not its
    top surface - the top sits half a sleeve radius above the joint and biases the angle downward).
    `top` is the mean of the top 1 cm of the torso on that side, collar-loop vertices excluded; that
    is the shoulder line used for the collar height comparison.
    """
    inner, outer = 0.60 * max_x, 0.75 * max_x
    band = [v for v in verts
            if (v.x - cx) * side > 0 and inner <= abs(v.x - cx) <= outer]
    if not band:
        return None
    ys = [v.y for v in band]
    zs = [v.z for v in band]
    axis = Vector((sum(v.x for v in band) / len(band),
                   (min(ys) + max(ys)) * 0.5, (min(zs) + max(zs)) * 0.5))
    radius = (max(zs) - min(zs)) * 0.5
    torso = [v for i, v in enumerate(verts)
             if (v.x - cx) * side > 0 and abs(v.x - cx) <= 0.45 * max_x and i not in exclude]
    if not torso:
        torso = [v for v in verts if (v.x - cx) * side > 0 and abs(v.x - cx) <= 0.45 * max_x]
    top_z = max(v.z for v in torso)
    top_pts = [v for v in torso if v.z >= top_z - 0.01]
    return {"x": axis.x, "axis": axis, "top": sum(top_pts, Vector()) / len(top_pts),
            "radius": radius}


def _arms(verts, loops, classification):
    cuffs = classification["cuffs"]
    by_side = {}
    for index in cuffs:
        row = loops[index]
        by_side[1 if row["signed_x"] > 0 else -1] = row
    cx = (min(v.x for v in verts) + max(v.x for v in verts)) * 0.5
    max_x = max((abs(v.x - cx) for v in verts), default=0.0)
    excluded = set()
    if classification["collar"] is not None:
        excluded = set(loops[classification["collar"]]["_indices"])
    arms = {}
    tops = []
    for side in (1, -1):
        cuff = by_side.get(side)
        row = {"cuff_index": cuff["index"] if cuff is not None else None}
        shoulder = _shoulder(verts, side, max_x, cx, excluded)
        if shoulder is not None:
            tops.append(shoulder["top"])
            row["shoulder_top_point"] = [_r(c) for c in shoulder["top"]]
            row["shoulder_axis_point"] = [_r(c) for c in shoulder["axis"]]
            row["shoulder_x_from_centre_m"] = _r(abs(shoulder["x"] - cx))
            row["sleeve_radius_at_armhole_m"] = _r(shoulder["radius"])
        if cuff is None:
            row["angle_below_horizontal_deg"] = None
            row["error"] = "no cuff loop on this side"
            arms[SIDE_NAMES[side]] = row
            continue
        if shoulder is None:
            row["angle_below_horizontal_deg"] = None
            row["error"] = "no shoulder point"
            arms[SIDE_NAMES[side]] = row
            continue
        cuff_centre = Vector(cuff["centre"])
        joint = shoulder["axis"]
        dx = abs(cuff_centre.x - joint.x)
        dz = joint.z - cuff_centre.z
        row.update({
            "cuff_centre": cuff["centre"],
            "rise_over_run": _r(dz / dx) if dx > 1e-6 else None,
            "angle_below_horizontal_deg": _r(math.degrees(math.atan2(dz, dx))) if dx > 1e-6 else None,
        })
        arms[SIDE_NAMES[side]] = row
    return {
        "method": ("shoulder joint = centre of the sleeve cross-section in the 60-75% |x| band (the "
                   "outer sleeve, clear of the torso), which is the arm axis at the armhole; angle = "
                   "atan2(shoulder_axis_z-cuff_centre_z, |cuff_x-shoulder_axis_x|). shoulder_top_point "
                   "is the shoulder line used for collar height."),
        "shoulder_line_z": _r(sum(tops, Vector()).z / len(tops)) if tops else None,
        "sides": arms,
    }


def _wall(verts, polys, normals, height):
    if not polys:
        return {"sampled_faces": 0, "double_faces": 0, "double_wall_share": None,
                "median_gap_m": None}
    bvh = BVHTree.FromPolygons(verts, polys, all_triangles=False)
    window = WALL_WINDOW_FRAC * height
    stride = max(1, len(polys) // 1200)
    faces = [set(poly) for poly in polys]
    gaps = []
    for index in range(0, len(polys), stride):
        poly = polys[index]
        centre = sum((verts[i] for i in poly), Vector()) / len(poly)
        normal = normals[index]
        best = None
        for direction in (normal, -normal):
            hit = bvh.ray_cast(centre + direction * 5e-4, direction, window)
            if hit[0] is None or hit[3] is None or hit[3] <= 1e-5:
                continue
            if hit[2] is not None and (hit[2] == index or faces[hit[2]] & faces[index]):
                continue
            best = hit[3] if best is None else min(best, hit[3])
        if best is not None:
            gaps.append(best)
    sampled = len(range(0, len(polys), stride))
    return {
        "sampled_faces": sampled,
        "double_faces": len(gaps),
        "double_wall_share": _r(len(gaps) / sampled) if sampled else None,
        "median_gap_m": _r(float(np.median(gaps))) if gaps else None,
        "window_m": _r(window),
    }


def _body_checks(verts, polys, normals, body):
    body_verts, body_polys, _bn = _eval_mesh(body)
    bvh = BVHTree.FromPolygons(body_verts, body_polys, all_triangles=False)
    distances = []
    for p in verts:
        loc, _n, _i, dist = bvh.find_nearest(p)
        if loc is not None:
            distances.append(dist)
    distances.sort()
    into = 0
    checked = 0
    for poly, normal in zip(polys, normals):
        centre = sum((verts[i] for i in poly), Vector()) / len(poly)
        loc, hit_normal, _i, _d = bvh.find_nearest(centre)
        if loc is None:
            continue
        checked += 1
        if normal.dot(hit_normal) < 0.0:
            into += 1
    return {
        "body_object": body.name,
        "faces_checked": checked,
        "faces_normal_into_body": into,
        "max_vertex_to_body_m": _r(distances[-1]) if distances else None,
        "p95_vertex_to_body_m": _r(distances[int(0.95 * (len(distances) - 1))]) if distances else None,
    }


def main():
    opts = _args()
    obj = bpy.data.objects.get(opts.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("object %r is not a mesh in %s" % (opts.object, bpy.data.filepath))
    verts, polys, normals = _eval_mesh(obj)
    xs = [v.x for v in verts]
    ys = [v.y for v in verts]
    zs = [v.z for v in verts]
    min_z, max_z = min(zs), max(zs)
    height = max_z - min_z
    width = max(xs) - min(xs)
    centre_xy = Vector(((min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5, 0.0))

    islands = _islands(verts, polys)
    total_faces = sum(row["faces"] for row in islands) or 1
    island_rows = []
    for row in islands[1:]:
        island_rows.append({
            "verts": row["verts"], "faces": row["faces"], "area_m2": row["area_m2"],
            "centroid_z_frac": _r((row["centre"].z - min_z) / height) if height > 0 else None,
        })
    loops = _loop_rows(verts, polys, min_z, height, centre_xy)
    classification = _classify(loops, width, height)
    arms = _arms(verts, loops, classification)
    collar_index = classification["collar"]
    collar_top = None
    if collar_index is not None:
        collar_top = loops[collar_index]["top_z"]
    shoulder_z = arms["shoulder_line_z"]
    above = (collar_top - shoulder_z) if (collar_top is not None and shoulder_z is not None) else None
    collar = {
        "loop_index": collar_index,
        "centre_z": _r(collar_top),
        "shoulder_line_z": _r(shoulder_z),
        "above_shoulder_m": _r(above),
        "collar_type": (None if above is None else ("low" if above <= COLLAR_LOW_M else "high")),
        "threshold_m": COLLAR_LOW_M,
    }
    wall = _wall(verts, polys, normals, height)

    result = {
        "blend": bpy.data.filepath,
        "object": obj.name,
        "world_space": True,
        "frame": {"up": "+Z", "lateral": "+X", "forward": "+Y"},
        "verts": len(verts),
        "faces": len(polys),
        "height_m": _r(height),
        "width_m": _r(width),
        "bbox_min": [_r(min(xs)), _r(min(ys)), _r(min_z)],
        "bbox_max": [_r(max(xs)), _r(max(ys)), _r(max_z)],
        "islands": {
            "count": len(islands),
            "main_faces": islands[0]["faces"] if islands else 0,
            "main_share": _r(islands[0]["faces"] / total_faces) if islands else None,
            "others": island_rows,
        },
        "boundary_loops": loops,
        "openings": classification,
        "arms": arms,
        "collar": collar,
        "wall": wall,
        "body": None,
    }
    if opts.body:
        body = _find_body(opts.body)
        if body is None:
            result["body"] = {"error": "body object %r not found" % opts.body}
        else:
            result["body"] = _body_checks(verts, polys, normals, body)

    for row in result["boundary_loops"]:
        row.pop("_indices", None)
        row.pop("_chosen", None)

    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(result, handle, indent=2)

    side_angles = [arms["sides"][s]["angle_below_horizontal_deg"] for s in ("left", "right")]
    print("ANALYSE object=%s verts=%d faces=%d islands=%d main_share=%s loops=%d openings_correct=%s "
          "hem=%s collar=%s cuffs=%d missing=%s extras=%d angleL=%s angleR=%s collar_above=%s type=%s "
          "wall_share=%s wall_gap=%s"
          % (obj.name, len(verts), len(polys), len(islands), result["islands"]["main_share"],
             len(loops), classification["openings_correct"], classification["hem"],
             classification["collar"], len(classification["cuffs"]),
             ",".join(classification["missing"]) or "-", len(classification["extra"]),
             side_angles[0], side_angles[1], collar["above_shoulder_m"], collar["collar_type"],
             wall["double_wall_share"], wall["median_gap_m"]))
    for i, row in enumerate(loops):
        print("ANALYSE_LOOP i=%d n=%d class=%s zfrac=%.4f lat=%.4f r=%.4f rfrac=%.4f round=%.3f "
              "normal=(%.2f,%.2f,%.2f) reason=%s"
              % (i, row["verts"], row["class"], row["z_frac"] or 0.0, row["lateral_offset_m"],
                 row["mean_radius_m"], row["radius_frac_of_height"] or 0.0, row["roundness"],
                 row["normal"][0], row["normal"][1], row["normal"][2], row.get("reason", "")))
    if result["body"] and "error" not in result["body"]:
        print("ANALYSE_BODY body=%s into=%d checked=%d max=%s p95=%s"
              % (result["body"]["body_object"], result["body"]["faces_normal_into_body"],
                 result["body"]["faces_checked"], result["body"]["max_vertex_to_body_m"],
                 result["body"]["p95_vertex_to_body_m"]))
    print("ANALYSE_DONE %s" % opts.out)


if __name__ == "__main__":
    main()
