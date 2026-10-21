"""IS THE NECK ACTUALLY OPEN? Cast rays straight down the neck axis and count what they hit.

    blender -b <blend> --python scripts/complete-asset/neck_ray.py -- --object "Swat Armour" \
        --axis -0.0194,-0.0039 --radius 0.10

A rendered close-up shows a hole, but a hole in a shaded image can be an unlit inner surface - the same dark patch
reads identically. A ray either passes through or it does not, so this is the check the image cannot make.
"""

import math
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
    box = {"object": "Swat Armour", "axis": "0,0", "top": "0.60", "rings": "5", "radius": "0.10"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    obj = bpy.data.objects.get(box["object"])
    if obj is None:
        say("NECK_RAY_FAIL no object %r" % box["object"])
        return
    ax, ay = [float(part) for part in box["axis"].split(",")]
    top = float(box["top"])
    rings = int(box["rings"])
    radius = float(box["radius"])

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    tree = BVHTree.FromPolygons(points, polys, all_triangles=False)

    centre = Vector((ax, ay, 0.0))
    probes = 0
    hits_total = 0
    for ring in range(rings + 1):
        # A ring of probes at 0 is the axis itself; the rest are spread evenly out to the bore radius, so a lid that
        # is open in the middle but closed at the edge cannot pass.
        reach = radius * ring / max(rings, 1)
        count = max(1, 8 * ring)
        for k in range(count):
            angle = 2.0 * math.pi * k / count
            origin = centre + Vector((reach * math.cos(angle), reach * math.sin(angle), top))
            location, _normal, index, _distance = tree.ray_cast(origin, Vector((0.0, 0.0, -1.0)))
            probes += 1
            if location is None:
                say("NECK_RAY ring=%d reach=%.4f angle=%5.1f CLEAR" % (ring, reach, math.degrees(angle) % 360.0))
                continue
            hits_total += 1
            say("NECK_RAY ring=%d reach=%.4f angle=%5.1f HIT z=%.4f face=%d"
                % (ring, reach, math.degrees(angle) % 360.0, location.z, index))

    inside = [index for index, face in enumerate(polys)
              if any((Vector((points[v].x - ax, points[v].y - ay, 0.0)).length < radius
                      and 0.20 < points[v].z < 0.48) for v in face)]
    say("NECK_RAY_SUMMARY object=%s probes=%d hits=%d clear=%d faces_near_axis=%d"
        % (obj.name, probes, hits_total, probes - hits_total, len(inside)))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
