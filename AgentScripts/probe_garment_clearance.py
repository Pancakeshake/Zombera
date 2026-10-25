"""Every SWAT garment's clearance to the body that wears it, in one table.

This is the comparison that decides which of two files is "more accurate": for each `Swat*_M/_F` mesh,
the signed distance from its vertices to the body SURFACE (negative = inside the skin). Rendering hides
the difference between a garment 6 mm off the hand and one 13 mm off; this does not.

    blender --background <blend> --python AgentScripts/probe_garment_clearance.py
"""
import bpy
from mathutils.bvhtree import BVHTree

BODY = {"_M": "UMA_Human_Male", "_F": "UMA_Human_Female"}
PREFIX = "Swat"


def tree_for(body):
    matrix = body.matrix_world
    points = [matrix @ v.co for v in body.data.vertices]
    polygons = [tuple(p.vertices) for p in body.data.polygons]
    return BVHTree.FromPolygons(points, polygons, all_triangles=False)


def effective_matrix(obj, body):
    """The matrix the garment is MEANT to be in.

    A fit output can carry an identity object matrix while the body and rig keep the UMA 0.01 scale - the
    armature modifier still draws it correctly, but `matrix_world @ vertex` is then in the rig's local space,
    where the mesh data is centimetres. When the object's scale disagrees with the body's by more than 10x,
    the parent rig's matrix is the one the vertices were authored against.
    """
    world = obj.matrix_world.to_scale().x
    body_scale = body.matrix_world.to_scale().x
    if body_scale > 0 and (world / body_scale > 10.0 or body_scale / max(world, 1e-9) > 10.0):
        if obj.parent is not None and obj.parent.type == "ARMATURE":
            return obj.parent.matrix_world
    return obj.matrix_world


def clearance(obj, tree, matrix):
    distances = []
    for vertex in obj.data.vertices:
        point = matrix @ vertex.co
        location, normal, _index, _distance = tree.find_nearest(point, 2.0)
        if location is None:
            continue
        offset = point - location
        distances.append(offset.length * (1.0 if normal.dot(offset) >= 0.0 else -1.0))
    return distances


def main():
    trees = {}
    rows = []
    for obj in bpy.data.objects:
        if obj.type != "MESH" or not obj.name.startswith(PREFIX) or obj.name.endswith("_"):
            continue
        suffix = next((s for s in BODY if obj.name.endswith(s)), None)
        if suffix is None:
            continue
        body = bpy.data.objects.get(BODY[suffix])
        if body is None:
            continue
        if suffix not in trees:
            trees[suffix] = tree_for(body)
        distances = clearance(obj, trees[suffix], effective_matrix(obj, body))
        if not distances:
            print("CLEAR %-18s no samples (transform or position outside 2 m)" % obj.name)
            continue
        distances.sort()
        at = lambda p: distances[min(len(distances) - 1, int(len(distances) * p))]
        inside = sum(1 for d in distances if d < 0.0)
        rows.append((obj.name, len(distances), at(0.5), at(0.95), distances[0], inside))

    for name, count, median, p95, worst, inside in rows:
        print("CLEAR %-18s n=%4d median=%6.2f mm p95=%6.2f worst=%7.2f inside=%d"
              % (name, count, median * 1000.0, p95 * 1000.0, worst * 1000.0, inside))


main()
