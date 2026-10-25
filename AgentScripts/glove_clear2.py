"""Move the glove vertices that are genuinely INSIDE the body to the nearest position that is verifiably outside.

    blender -b clothes-fit\\gloves\\perfect-glove-unwrapped.blend --python AgentScripts\\glove_clear.py -- --apply 1

WHY RAY PARITY AND NOT A NORMAL. The obvious test - "is this vertex inside?" - is `(p - nearest).dot(face_normal)`,
and on this body it is wrong: UMA ships custom split normals, so the sign disagrees with the geometry over large
areas. Measured: that test flagged every one of the 596 vertices, and pushing them all outward inflated the glove
uniformly, made the signed minimum worse and added a new bare patch on the palm.

So the test here is containment by RAY PARITY against the closed body mesh, and the fix is a search: for each
vertex that really is inside, try directions at increasing distance until one is both outside the body and at
least the clearance away from it. Every move is then confirmed by the same test that found the problem, which is
what makes it safe to run on a delivered mesh - the UV layer and the topology are untouched.
"""

import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def body_tree(body):
    matrix = body.matrix_world
    points = [matrix @ v.co for v in body.data.vertices]
    tris = []
    for poly in body.data.polygons:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
    return BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)


AXES = [Vector((x, y, z)) for x in (-1, 0, 1) for y in (-1, 0, 1) for z in (-1, 0, 1)
        if (x, y, z) != (0, 0, 0)]


def inside_by_parity(tree, point, reach=2.0, max_hits=24):
    """Containment in a CLOSED mesh: cast one long ray and count the crossings.

    A ray from a point inside a closed surface must cross it an odd number of times. An odd count here means
    inside; the test needs no normals, so it cannot be fooled the way the signed-distance test was.
    """
    direction = Vector((0.0, 0.0, 1.0))
    origin = point.copy()
    hits = 0
    for _ in range(max_hits):
        hit = tree.ray_cast(origin, direction, reach)
        if hit[0] is None:
            break
        hits += 1
        origin = hit[0] + direction * 1e-4
    return hits % 2 == 1


def distance_to_body(tree, point, limit=0.05):
    hit = tree.find_nearest(point, limit)
    if hit[0] is None:
        return limit
    return (point - hit[0]).length


def main(argv):
    box = options(argv, {"apply": "0", "clearance": "0.003", "search": "0.012", "step": "0.0005"})
    clearance = float(box["clearance"])
    search = float(box["search"])
    step = float(box["step"])

    for suffix, body_name in (("M", "UMA_Human_Male"), ("F", "UMA_Human_Female")):
        glove = bpy.data.objects.get("Swat Gloves_" + suffix)
        body = bpy.data.objects.get(body_name)
        if glove is None or body is None:
            say("SKIP %s" % suffix)
            continue
        tree = body_tree(body)
        matrix = glove.matrix_world
        points = [matrix @ v.co for v in glove.data.vertices]
        inside = [index for index, point in enumerate(points) if inside_by_parity(tree, point)]
        signed = sorted(distance_to_body(tree, point) * (-1.0 if index in set(inside) else 1.0)
                        for index, point in enumerate(points))
        median = signed[len(signed) // 2]
        say("MEASURE %s vertices_inside=%d of %d  median_gap=%.4f  min=%.4f"
            % (suffix, len(inside), len(points), median, signed[0]))
        if not inside:
            continue
        moved, failed = 0, []
        for index in inside:
            point = points[index]
            best = None
            distance = step
            while distance <= search and best is None:
                for axis in AXES:
                    candidate = point + axis.normalized() * distance
                    if inside_by_parity(tree, candidate):
                        continue
                    if distance_to_body(tree, candidate) < clearance:
                        continue
                    best = candidate
                    break
                distance += step
            if best is None:
                failed.append(index)
                continue
            points[index] = best
            moved += 1
        say("MOVED %s moved=%d failed=%d of %d inside" % (suffix, moved, len(failed), len(inside)))
        remaining = [index for index, point in enumerate(points) if inside_by_parity(tree, point)]
        say("VERIFY %s vertices_inside_after=%d" % (suffix, len(remaining)))
        if box["apply"] == "1":
            inverse = matrix.inverted()
            for vertex, point in zip(glove.data.vertices, points):
                vertex.co = inverse @ point
            glove.data.update()
            say("APPLIED %s" % suffix)

    if box["apply"] == "1":
        out = os.path.abspath(os.path.join("clothes-fit", "gloves", "perfect-glove-final.blend"))
        bpy.ops.wm.save_as_mainfile(filepath=out)
        say("SAVED %s (%.2f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
