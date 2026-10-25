"""Signed clearance from a glove object to the hand it is worn on.

`clearance` here is the same quantity the fit gates on: distance to the nearest point of the BODY SURFACE,
signed by that surface's normal, so negative means the cloth is inside the skin.

    blender --background <blend> --python AgentScripts/probe_glove_clearance.py -- [object] [body]
"""
import sys

import bpy
from mathutils.bvhtree import BVHTree


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    return (args[0] if len(args) > 0 else "Swat_Gloves_M",
            args[1] if len(args) > 1 else "UMA_Human_Male")


def main():
    name, body_name = argv()
    obj = bpy.data.objects.get(name)
    body = bpy.data.objects.get(body_name)
    if obj is None or body is None:
        raise SystemExit("missing %r or %r" % (name, body_name))

    body_matrix = body.matrix_world
    points = [body_matrix @ v.co for v in body.data.vertices]
    polygons = [tuple(p.vertices) for p in body.data.polygons]
    tree = BVHTree.FromPolygons(points, polygons, all_triangles=False)

    matrix = obj.matrix_world
    distances = []
    for vertex in obj.data.vertices:
        point = matrix @ vertex.co
        location, normal, _index, _distance = tree.find_nearest(point, 1.0)
        if location is None:
            continue
        offset = point - location
        distances.append(offset.length * (1.0 if normal.dot(offset) >= 0.0 else -1.0))
    distances.sort()
    inside = sum(1 for d in distances if d < 0.0)
    print("CLEAR %-18s verts=%4d median=%.4f p05=%.4f p95=%.4f min=%.4f max=%.4f inside=%d"
          % (name, len(obj.data.vertices), distances[len(distances) // 2],
             distances[int(len(distances) * 0.05)], distances[int(len(distances) * 0.95)],
             distances[0], distances[-1], inside))


main()
