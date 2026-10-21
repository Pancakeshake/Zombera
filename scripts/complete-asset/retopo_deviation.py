"""WHERE THE RETOPO DOES NOT FOLLOW THE AUTHORED SURFACE, vertex by vertex.

    blender -b <padded blend> --python scripts/complete-asset/retopo_deviation.py -- \
        --item "Swat Armour" [--worst 12]

`compare_meshes.py` gives the distribution; this gives the addresses. The distinction matters because a median of
0.6 mm says the remesh followed the surface and hides the fact that six vertices are 7 cm out - which is a collar
being collapsed, not a mesh being wrong, and the fix for one is not the fix for the other.
"""

import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(message=""):
    print(message, flush=True)


def main(argv):
    box = {"item": "Swat Armour", "worst": "12"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    retopo = bpy.data.objects.get(box["item"])
    source = bpy.data.objects.get(box["item"] + "_source")
    if retopo is None or source is None:
        say("RETOPO_DEV_FAIL need %r and %r_source in this file: found %s"
            % (box["item"], box["item"], ", ".join(o.name for o in bpy.data.objects if o.type == "MESH")))
        return

    source_points = cut_report.world_points(source)
    tree = BVHTree.FromPolygons(source_points, cut_report.faces(source), all_triangles=False)
    points = cut_report.world_points(retopo)

    rows = []
    for index, point in enumerate(points):
        location, _normal, _face, distance = tree.find_nearest(point)
        rows.append((distance if distance is not None else 0.0, index, point))
    rows.sort(reverse=True)

    say("RETOPO_DEV item=%s retopo_verts=%d source_verts=%d worst_listed=%s"
        % (box["item"], len(points), len(source_points), box["worst"]))
    worst = int(box["worst"])
    for distance, index, point in rows[:worst]:
        say("RETOPO_DEV_WORST vert=%4d distance=%.4f at=(%+.3f,%+.3f,%+.3f)"
            % (index, distance, point.x, point.y, point.z))

    # A height profile, because "the collar" is a height band and the numbers above are only addresses.
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    for step in range(8):
        bottom = low + (high - low) * step / 8.0
        top = low + (high - low) * (step + 1) / 8.0
        band = [(distance, point) for distance, _index, point in rows if bottom <= point.z < top]
        if not band:
            continue
        say("RETOPO_DEV_BAND z=%.3f..%.3f verts=%4d median=%.4f max=%.4f over_1cm=%d"
            % (bottom, top, len(band), sorted(d for d, _p in band)[len(band) // 2],
               max(d for d, _p in band), sum(1 for d, _p in band if d > 0.01)))
    say("RETOPO_DEV_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
