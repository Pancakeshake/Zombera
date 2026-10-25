"""Read-only dimensional probe for a fitted White_Shirt build.

Run:
    blender --background <build.blend> --python AgentScripts/probe_shirt_dims.py -- --out <json>

For `White_Shirt_M` and `White_Shirt_F` it measures, on the WORLD-SPACE evaluated mesh:

  1. hem height - mean Z of the lowest boundary loop, plus its min/max Z;
  2. every boundary loop and its vertex count (the source shirt has four: hem, two cuffs, neck);
  3. hem height relative to the body - absolute Z, Z / body height, and the body's Hips bone head Z
     (the build has no easily readable crotch vertex, so the height fraction is the fallback the task
     allows);
  4. cuff loop centres, their world position, the nearest shoulder-joint bone head and the distance;
  5. collar loop radius and centre height;
  6. spike check - nearest body-surface distance for every shirt vertex: max, p99, five worst points;
  7. face-normal check - shirt faces whose normal has a negative dot with the nearest body normal.

Nothing is written except the JSON file named by --out. The script never saves the blend.
"""

import argparse
import json
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

def _body_for(garment):
    """The fitted object of each race and the body it was fitted to, e.g. White_Shirt_M -> UMA_Human_Male."""
    return {garment + "_M": "UMA_Human_Male", garment + "_F": "UMA_Human_Female"}


def _args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Probe a fitted shirt build (read-only).")
    parser.add_argument("--out", required=True, help="JSON output path")
    parser.add_argument("--garment", default="White_Shirt",
                        help="source name of the shirt; probes <garment>_M and <garment>_F")
    return parser.parse_args(argv)


def _evaluated_mesh(obj):
    """World-space vertices and polygon index tuples from the evaluated object."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    matrix = ev.matrix_world.copy()
    verts = [matrix @ v.co for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    normals = [p.normal.copy() for p in mesh.polygons]
    ev.to_mesh_clear()
    return verts, polys, normals, matrix


def _boundary_edges(polys):
    """Edges used by exactly one face: the real openings of a welded mesh."""
    use = {}
    for poly in polys:
        k = len(poly)
        for a in range(k):
            i, j = poly[a], poly[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    return [edge for edge, count in use.items() if count == 1]


def _loops(edges):
    """Connected components of the boundary-edge graph, as vertex-index lists."""
    neighbours = {}
    for i, j in edges:
        neighbours.setdefault(i, set()).add(j)
        neighbours.setdefault(j, set()).add(i)

    seen = set()
    loops = []
    for start in neighbours:
        if start in seen:
            continue
        stack = [start]
        seen.add(start)
        component = []
        while stack:
            v = stack.pop()
            component.append(v)
            for n in neighbours[v]:
                if n not in seen:
                    seen.add(n)
                    stack.append(n)
        loops.append(sorted(component))
    return loops


def _centroid(points, indices):
    acc = Vector((0.0, 0.0, 0.0))
    for i in indices:
        acc += points[i]
    return acc / len(indices)


def _radius(points, indices, centre, axes):
    total = 0.0
    for i in indices:
        delta = points[i] - centre
        if axes == "xy":
            delta = Vector((delta.x, delta.y, 0.0))
        total += delta.length
    return total / len(indices)


def _describe_loop(points, indices):
    centre = _centroid(points, indices)
    zs = [points[i].z for i in indices]
    return {
        "verts": len(indices),
        "centre": [round(c, 6) for c in centre],
        "centre_z": round(centre.z, 6),
        "mean_z": round(sum(zs) / len(zs), 6),
        "min_z": round(min(zs), 6),
        "max_z": round(max(zs), 6),
        "radius_3d": round(_radius(points, indices, centre, "3d"), 6),
        "radius_xy": round(_radius(points, indices, centre, "xy"), 6),
        "_indices": indices,
    }


def _bone_heads(rig, wanted):
    """World-space head positions of bones whose lower-case name contains any `wanted` token."""
    heads = {}
    if rig is None:
        return heads
    matrix = rig.matrix_world
    for bone in rig.data.bones:
        name = bone.name
        low = name.lower()
        for token in wanted:
            if token in low:
                heads[name] = matrix @ bone.head_local
    return heads


def _find_rig(body_obj):
    """The armature that actually deforms this body: its armature modifier, else the nearest rig.

    The female rig is parked ~1.8 m away in X, so picking "the first armature with LeftArm" reads the
    MALE rig and reports nonsense cuff distances for `White_Shirt_F`.
    """
    candidates = [m.object for m in body_obj.modifiers
                  if m.type == "ARMATURE" and m.object is not None]
    if candidates:
        return max(candidates, key=lambda rig: len(rig.data.bones))

    depsgraph = bpy.context.evaluated_depsgraph_get()
    body_centre = sum((body_obj.matrix_world @ v.co for v in body_obj.data.vertices),
                      Vector((0.0, 0.0, 0.0))) / max(1, len(body_obj.data.vertices))
    rigs = [obj for obj in bpy.data.objects if obj.type == "ARMATURE"]
    if not rigs:
        return None
    return min(rigs, key=lambda rig: (rig.matrix_world.translation - body_centre).length)


def _find_body(name):
    obj = bpy.data.objects.get(name)
    if obj is not None and obj.type == "MESH":
        return obj
    for candidate in bpy.data.objects:
        if candidate.type == "MESH" and name.lower() in candidate.name.lower():
            return candidate
    return None


def _nearest(bvh, point):
    loc, normal, _index, dist = bvh.find_nearest(point)
    if loc is None:
        return None
    return loc, normal, dist


def _worst_points(verts, bvh, count=5):
    scored = []
    for i, p in enumerate(verts):
        hit = _nearest(bvh, p)
        if hit is None:
            continue
        scored.append((hit[2], i, p))
    scored.sort(key=lambda item: item[0], reverse=True)
    worst = []
    for dist, index, p in scored[:count]:
        worst.append({
            "index": index,
            "dist": round(dist, 6),
            "pos": [round(c, 6) for c in p],
        })
    return scored, worst


def _face_normals_into_body(verts, polys, normals, matrix, bvh):
    normal_matrix = matrix.to_3x3().inverted().transposed()
    into = 0
    checkable = 0
    for poly, local_normal in zip(polys, normals):
        world_normal = (normal_matrix @ local_normal).normalized()
        centre = Vector((0.0, 0.0, 0.0))
        for i in poly:
            centre += verts[i]
        centre /= len(poly)
        hit = _nearest(bvh, centre)
        if hit is None:
            continue
        checkable += 1
        if world_normal.dot(hit[1]) < 0.0:
            into += 1
    return into, checkable


def _classify_loops(loops):
    """Split the four shirt openings by height: hem lowest, collar highest, two cuffs between."""
    hem = loops[0] if loops else None
    remaining = loops[1:]
    collar = max(remaining, key=lambda item: item["mean_z"]) if remaining else None
    cuffs = [loop for loop in remaining if loop is not collar]
    return hem, collar, cuffs


def _body_landmarks(body_verts, rig):
    """Body height/centre and the rig's shoulder and hip bone heads, in world space."""
    zs = [p.z for p in body_verts]
    min_z = min(zs)
    max_z = max(zs)

    shoulders = _bone_heads(rig, ("leftarm", "rightarm"))
    exact = {n: v for n, v in shoulders.items() if n.lower() in ("leftarm", "rightarm")}
    if exact:
        shoulders = exact

    hips = _bone_heads(rig, ("hips",))
    exact_hips = {n: v for n, v in hips.items() if n.lower() in ("hips", "hips_female")}
    if exact_hips:
        hips = exact_hips

    return {
        "min_z": min_z,
        "max_z": max_z,
        "height": max_z - min_z,
        "centre_x": sum(p.x for p in body_verts) / len(body_verts),
        "shoulders": shoulders,
        "hips_z": min(v.z for v in hips.values()) if hips else None,
    }


def _cuff_rows(cuffs, shoulders):
    """One row per cuff: centre, world position, nearest shoulder bone head and the distance."""
    rows = []
    for loop in cuffs:
        centre = Vector(loop["centre"])
        joint_name = None
        joint = None
        if shoulders:
            joint_name = min(shoulders, key=lambda n: abs(shoulders[n].x - centre.x))
            joint = shoulders[joint_name]
        rows.append({
            "centre": loop["centre"],
            "centre_z": loop["centre_z"],
            "shoulder_bone": joint_name,
            "shoulder_head": [round(c, 6) for c in joint] if joint is not None else None,
            "dist_to_shoulder": round((centre - joint).length, 6) if joint is not None else None,
        })
    return rows


def _collar_row(collar):
    if collar is None:
        return None
    return {
        "centre": collar["centre"],
        "centre_z": collar["centre_z"],
        "radius_3d": collar["radius_3d"],
        "radius_xy": collar["radius_xy"],
        "verts": collar["verts"],
    }


def _measure_shirt(obj, body_obj):
    verts, polys, normals, matrix = _evaluated_mesh(obj)
    body_verts, body_polys, _bn, _bm = _evaluated_mesh(body_obj)
    bvh = BVHTree.FromPolygons(body_verts, body_polys, all_triangles=False)

    loops = [_describe_loop(verts, indices) for indices in _loops(_boundary_edges(polys))]
    loops.sort(key=lambda item: item["mean_z"])
    for loop in loops:
        loop.pop("_indices", None)

    hem, collar, cuffs = _classify_loops(loops)
    landmarks = _body_landmarks(body_verts, _find_rig(body_obj))
    scored, worst = _worst_points(verts, bvh)
    distances = sorted(item[0] for item in scored)
    into, checkable = _face_normals_into_body(verts, polys, normals, matrix, bvh)

    hem_z = hem["mean_z"] if hem else None
    hips_z = landmarks["hips_z"]
    return {
        "object": obj.name,
        "body_object": body_obj.name,
        "verts": len(verts),
        "faces": len(polys),
        "hem_z": hem_z,
        "hem_min_z": hem["min_z"] if hem else None,
        "hem_max_z": hem["max_z"] if hem else None,
        "hem_verts": hem["verts"] if hem else None,
        "boundary_loops": len(loops),
        "loops": loops,
        "body_height": round(landmarks["height"], 6),
        "body_min_z": round(landmarks["min_z"], 6),
        "body_max_z": round(landmarks["max_z"], 6),
        "hem_frac_of_body_height": round((hem_z - landmarks["min_z"]) / landmarks["height"], 6) if hem_z is not None else None,
        "crotch_landmark": "not readable from the build; Hips bone head reported instead",
        "hips_bone_z": round(hips_z, 6) if hips_z is not None else None,
        "hem_vs_hips": round(hem_z - hips_z, 6) if (hem_z is not None and hips_z is not None) else None,
        "cuffs": _cuff_rows(cuffs, landmarks["shoulders"]),
        "collar": _collar_row(collar),
        "max_vertex_to_body": round(distances[-1], 6) if distances else None,
        "p99_vertex_to_body": round(distances[min(len(distances) - 1, int(0.99 * (len(distances) - 1)))], 6) if distances else None,
        "worst_vertices": worst,
        "normals_into_body": into,
        "faces_checked": checkable,
    }


def main():
    opts = _args()
    result = {"blend": bpy.data.filepath}
    for garment, body_name in _body_for(opts.garment).items():
        obj = bpy.data.objects.get(garment)
        body = _find_body(body_name)
        if obj is None or body is None:
            result[garment] = {"error": "missing object", "garment": obj is not None, "body": body is not None}
            print("PROBE %s MISSING garment=%s body=%s" % (garment, obj is not None, body is not None))
            continue
        try:
            data = _measure_shirt(obj, body)
        except Exception as exc:  # keep the probe read-only and never abort the pair
            result[garment] = {"error": "%s: %s" % (type(exc).__name__, exc)}
            print("PROBE %s ERROR %s" % (garment, exc))
            continue
        result[garment] = data
        print("PROBE %s hem_z=%.4f hem_min=%.4f hem_max=%.4f loops=%d max_dist=%.4f p99=%.4f normals_into=%d"
              % (garment, data["hem_z"], data["hem_min_z"], data["hem_max_z"], data["boundary_loops"],
                 data["max_vertex_to_body"], data["p99_vertex_to_body"], data["normals_into_body"]))
        print("  loops=%s" % [(loop["verts"], loop["mean_z"]) for loop in data["loops"]])
        print("  cuffs=%s" % data["cuffs"])
        print("  collar=%s" % data["collar"])
        print("  worst=%s" % data["worst_vertices"])

    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(result, handle, indent=2)
    print("PROBE_DONE %s" % opts.out)


if __name__ == "__main__":
    main()
