"""A/B the retopo: how far is each candidate from the authored surface, and is it really a quad field?

    blender -b <out.blend> --python scripts/complete-asset/symtry_probe.py -- \
        --reference "Swat Armour_source_source" --candidates "Retopo_Swat Armour_source,Swat Armour"

The CLI's own names are not trustworthy: the FBX round trip splits vertices at every UV seam, so the authored
528-vertex mesh arrives at the engine as 1,620 vertices and the objects in the output blend are named by whichever
copy Blender saw first. Quad fraction is what tells a remesh from a copy - QuadRemesher emits quads, a source does
not, and both can carry the same vertex count.
"""

import os
import sys

import bpy
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(message=""):
    print(message, flush=True)


def quad_fraction(obj):
    counts = {}
    for poly in obj.data.polygons:
        counts[len(poly.vertices)] = counts.get(len(poly.vertices), 0) + 1
    return counts


def deviation(obj, reference_tree):
    points = cut_report.world_points(obj)
    distances = []
    for point in points:
        _location, _normal, _face, distance = reference_tree.find_nearest(point)
        distances.append(distance if distance is not None else 0.0)
    distances.sort()
    if not distances:
        return None
    return {"count": len(distances),
            "median": distances[len(distances) // 2],
            "p90": distances[int(len(distances) * 0.9)],
            "max": distances[-1],
            "over_1cm": sum(1 for value in distances if value > 0.01),
            "over_5cm": sum(1 for value in distances if value > 0.05)}


def main(argv):
    box = {"reference": "", "candidates": ""}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    reference = bpy.data.objects.get(box["reference"])
    if reference is None:
        say("SYMTRY_FAIL no reference %r" % box["reference"])
        return
    reference_points = cut_report.world_points(reference)
    tree = BVHTree.FromPolygons(reference_points, cut_report.faces(reference), all_triangles=False)
    say("SYMTRY reference=%s verts=%d polys=%d" % (reference.name, len(reference_points), len(reference.data.polygons)))

    for name in [n.strip() for n in box["candidates"].split(",") if n.strip()]:
        obj = bpy.data.objects.get(name)
        if obj is None:
            say("SYMTRY_SKIP %r not in this file" % name)
            continue
        faces = quad_fraction(obj)
        stats = deviation(obj, tree)
        say("SYMTRY %-32s verts=%4d polys=%4d quads=%4d tris=%4d median=%.4f p90=%.4f max=%.4f >1cm=%d >5cm=%d"
            % (obj.name, len(obj.data.vertices), len(obj.data.polygons),
               faces.get(4, 0), faces.get(3, 0),
               stats["median"], stats["p90"], stats["max"], stats["over_1cm"], stats["over_5cm"]))
    say("SYMTRY_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
