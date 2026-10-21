"""Diff one object between two .blend files, by position, and name what changed.

WHY BY POSITION. Face and vertex INDICES are not stable across an edit - deleting 6 vertices renumbers everything
after them - so comparing index lists reports "everything moved". Comparing rounded positions reports exactly what
a hand edit did: which vertices are gone, which are new, which shifted, and what area of surface went with them.

    blender -b --factory-startup --python scripts/complete-asset/diff_blends.py -- \
        --a clothes-fit/cut-applied4.blend --b <autosave.blend> --object "Swat Armour"
"""

import hashlib
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(msg=""):
    print(msg, flush=True)


def load(blend, object_name):
    """Append one object and return it. Tracked by identity, because appending the same name twice renames it."""
    before = {id(item) for item in bpy.data.objects}
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None
        target.objects = [object_name]
    for item in bpy.data.objects:
        if id(item) not in before:
            return item
    return None


def key(point, places=4):
    return (round(point.x, places), round(point.y, places), round(point.z, places))


def describe(points, polys, faces):
    if not faces:
        return "none"
    subset = [points[i] for face in faces for i in polys[face]]
    low = Vector((min(p.x for p in subset), min(p.y for p in subset), min(p.z for p in subset)))
    high = Vector((max(p.x for p in subset), max(p.y for p in subset), max(p.z for p in subset)))
    area = sum(cut_report.polygon_area(points, polys[i]) for i in faces)
    return ("%d face(s)  %.4f m2  extent %.3f x %.3f x %.3f  centre (%+.3f %+.3f %+.3f)"
            % (len(faces), area, high.x - low.x, high.y - low.y, high.z - low.z,
               (low.x + high.x) / 2.0, (low.y + high.y) / 2.0, (low.z + high.z) / 2.0))


argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

path_a, path_b, object_name = "", "", ""
i = 0
while i < len(tail):
    if tail[i] == "--a" and i + 1 < len(tail):
        path_a = tail[i + 1]
        i += 2
    elif tail[i] == "--b" and i + 1 < len(tail):
        path_b = tail[i + 1]
        i += 2
    elif tail[i] == "--object" and i + 1 < len(tail):
        object_name = tail[i + 1]
        i += 2
    else:
        i += 1

say("=" * 104)
say("DIFF  %s" % object_name)
say("  A  %s" % os.path.basename(path_a))
say("  B  %s" % os.path.basename(path_b))
say("=" * 104)

obj_a = load(path_a, object_name)
obj_b = load(path_b, object_name)
if obj_a is None or obj_b is None:
    say("DIFF_FAIL missing object  A=%s B=%s" % (bool(obj_a), bool(obj_b)))
    raise SystemExit(1)

# LOCAL coordinates: an object moved by the row layout would otherwise report every vertex as changed.
points_a = [vertex.co.copy() for vertex in obj_a.data.vertices]
points_b = [vertex.co.copy() for vertex in obj_b.data.vertices]
polys_a = cut_report.faces(obj_a)
polys_b = cut_report.faces(obj_b)

set_a = {key(p) for p in points_a}
set_b = {key(p) for p in points_b}
removed_points = set_a - set_b
added_points = set_b - set_a
say("")
say("A: %d v %d f" % (len(points_a), len(polys_a)))
say("B: %d v %d f" % (len(points_b), len(polys_b)))
say("vertices removed %d, added %d  (moved cannot show as a delta in position alone)"
    % (len(removed_points), len(added_points)))

if removed_points:
    low = Vector((min(p[0] for p in removed_points), min(p[1] for p in removed_points),
                  min(p[2] for p in removed_points)))
    high = Vector((max(p[0] for p in removed_points), max(p[1] for p in removed_points),
                   max(p[2] for p in removed_points)))
    say("  removed vertices occupy extent %.3f x %.3f x %.3f  centre (%+.3f %+.3f %+.3f)"
        % (high.x - low.x, high.y - low.y, high.z - low.z,
           (low.x + high.x) / 2.0, (low.y + high.y) / 2.0, (low.z + high.z) / 2.0))

# Faces by centroid, so a face that merely renumberd still matches and only real removals show.
centroids_b = {key(cut_report.face_centroid(points_b, face)) for face in polys_b}
gone = [index for index, face in enumerate(polys_a)
        if key(cut_report.face_centroid(points_a, face)) not in centroids_b]
centroids_a = {key(cut_report.face_centroid(points_a, face)) for face in polys_a}
new = [index for index, face in enumerate(polys_b)
       if key(cut_report.face_centroid(points_b, face)) not in centroids_a]

say("")
say("faces removed in B: %s" % describe(points_a, polys_a, gone))
say("faces new in B    : %s" % describe(points_b, polys_b, new))
if gone:
    mask = [index in set(gone) for index in range(len(polys_a))]
    say("  by connectivity: %d region(s)" % len(cut_report.connected_patches(polys_a, mask)))
    for rank, group in enumerate(sorted(cut_report.connected_patches(polys_a, mask), key=len, reverse=True),
                                 start=1):
        say("    region %d  %s" % (rank, describe(points_a, polys_a, group)))

say("")
say("A openings: %d   B openings: %d"
    % (len(cut_report.ordered_loops(cut_report.boundary_edges(polys_a))),
       len(cut_report.ordered_loops(cut_report.boundary_edges(polys_b)))))
for label, points, polys in (("A", points_a, polys_a), ("B", points_b, polys_b)):
    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    for rank, ring in enumerate(sorted(loops, key=len, reverse=True)[:6], start=1):
        metres = cut_report.measure(points, ring)
        say("  %s loop %d  %2d verts  area %.4f  centre (%+.3f %+.3f %+.3f)"
            % (label, rank, len(ring), metres["area"], metres["centre"].x, metres["centre"].y,
               metres["centre"].z))

say("")
say("DIFF_DONE")
