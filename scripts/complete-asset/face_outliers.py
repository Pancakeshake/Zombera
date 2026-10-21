"""LONG THIN FACES: find the geometry that renders as a needle.

    blender -b clothes-fit/build27.blend --python scripts/complete-asset/face_outliers.py -- --match "Swat"

A stray sliver does not show up in any count - the fit's 80 checks pass with it present - and in a render it is a
one-pixel line that reads as a scratch on the image rather than as geometry. It is found by shape: a quad can be
long and thin (a cylinder's side) or large and square, and the thing to look for is the ratio between the longest
edge and what the area says the shape could be. Sorting by longest edge alone ranks the garment's own big panels
first, so both are reported.
"""

import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(message=""):
    print(message, flush=True)


def longest_edge(points, face):
    best = 0.0
    for slot in range(len(face)):
        first = points[face[slot]]
        second = points[face[(slot + 1) % len(face)]]
        best = max(best, (first - second).length)
    return best


def main(argv):
    match, top = "Swat", 5
    i = 0
    while i < len(argv):
        if argv[i] == "--match" and i + 1 < len(argv):
            match = argv[i + 1]
            i += 2
        elif argv[i] == "--top" and i + 1 < len(argv):
            top = int(argv[i + 1])
            i += 2
        else:
            i += 1

    targets = [obj for obj in bpy.data.objects
               if obj.type == "MESH" and match.lower() in obj.name.lower()]
    if not targets:
        say("FACE_OUTLIERS_FAIL no mesh matching %r" % match)
        return
    say("FACE_OUTLIERS file=%s objects=%d" % (os.path.basename(bpy.data.filepath), len(targets)))
    for obj in sorted(targets, key=lambda item: item.name):
        points = cut_report.world_points(obj)
        polys = cut_report.faces(obj)
        if not polys:
            continue
        rows = []
        for index, face in enumerate(polys):
            area = cut_report.polygon_area(points, face)
            span = longest_edge(points, face)
            # THINNESS: a face's longest edge against the edge a SQUARE of the same area would have. 1.0 is a
            # square; a needle is tens.
            square = area ** 0.5 if area > 0 else 1e-9
            rows.append((span / square if square else 1e9, span, area, index))
        rows.sort(reverse=True)
        for ratio, span, area, index in rows[:top]:
            centre = cut_report.face_centroid(points, polys[index])
            say("FACE_THIN %-16s face=%4d thinness=%7.1f edge=%.4f area=%.6f centre=(%+.3f,%+.3f,%+.3f)"
                % (obj.name, index, ratio, span, area, centre.x, centre.y, centre.z))
    say("FACE_OUTLIERS_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
