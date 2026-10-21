"""WHAT IS ACTUALLY MISSING around the neck: faces and area, banded by height along the bore axis.

    blender -b <blend> --python scripts/complete-asset/neck_bands.py -- --object "Swat Armour" \
        --axis -0.0194,-0.0039 --radius 0.1032

Comparing two renders of a collar answers "does it look different"; it does not answer "was fabric removed". A thin
sheet seen edge-on against the background reads as a flap whether or not it was ever attached, and a hole makes
surfaces visible that were previously behind a lid. Banding by z turns that into a count and an area per band, which
is a question the two files can answer about themselves.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

BANDS = [(0.14, 0.22), (0.22, 0.26), (0.26, 0.31), (0.31, 0.36), (0.36, 0.41), (0.41, 0.50)]


def say(message=""):
    print(message, flush=True)


def main(argv):
    box = {"object": "Swat Armour", "axis": "0,0", "radius": "0.1032"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    obj = bpy.data.objects.get(box["object"])
    if obj is None:
        say("NECK_BANDS_FAIL no object %r" % box["object"])
        return
    ax, ay = [float(part) for part in box["axis"].split(",")]
    radius = float(box["radius"])

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    say("NECK_BANDS object=%s faces=%d area=%.5f axis_radius=%.4f"
        % (obj.name, len(polys), sum(areas), radius))

    for low, high in BANDS:
        chosen = [index for index, face in enumerate(polys)
                  if low <= cut_report.face_centroid(points, face).z < high]
        if not chosen:
            say("NECK_BAND z=%.2f..%.2f faces=0 area=0.00000" % (low, high))
            continue
        reach = [(Vector((cut_report.face_centroid(points, polys[index]).x - ax,
                          cut_report.face_centroid(points, polys[index]).y - ay, 0.0)).length)
                 for index in chosen]
        say("NECK_BAND z=%.2f..%.2f faces=%3d area=%.5f wall_faces=%3d wall_area=%.5f r=%.3f..%.3f"
            % (low, high, len(chosen), sum(areas[index] for index in chosen),
               sum(1 for value in reach if value < radius * 1.15),
               sum(areas[index] for index, value in zip(chosen, reach) if value < radius * 1.15),
               min(reach), max(reach)))

    # The bore volume itself: what stood inside the cylinder that was cut.
    inside = [index for index, face in enumerate(polys)
              if (Vector((cut_report.face_centroid(points, face).x - ax,
                          cut_report.face_centroid(points, face).y - ay, 0.0)).length <= radius
                  and 0.22 <= cut_report.face_centroid(points, face).z <= 0.46)]
    say("NECK_BORE_VOLUME faces=%d area=%.5f" % (len(inside), sum(areas[index] for index in inside)))

    # A radial profile, so the collar's wall shows up as a peak and a missing wall shows up as a gap.
    steps = 12
    for step in range(steps):
        low = 0.02 + step * 0.025
        high = low + 0.025
        chosen = [Vector((cut_report.face_centroid(points, face).x - ax,
                          cut_report.face_centroid(points, face).y - ay, 0.0)).length for face in polys]
        count = sum(1 for value in chosen if low <= value < high)
        if count:
            say("NECK_RADIUS r=%.3f..%.3f faces=%3d" % (low, high, count))
    say("NECK_BANDS_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
