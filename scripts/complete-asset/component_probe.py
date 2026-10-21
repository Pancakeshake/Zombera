"""Is a garment's interior geometry a SEPARATE PIECE, or welded to its shell?

The sweep that hollows an opening deletes faces inside a prism. That over-cut the helmet - part of its mask went
with it, because the prism is a volume test and any surface crossing the column is inside it - and it under-cut
the armour, whose neck stayed filled because only the slice of the fill that happened to be inside the column was
removed.

If the interior geometry is its own connected piece, both errors go away with one rule: the sweep is only a PROBE,
and what it touches is a piece - delete the whole piece, but only when that piece has no exterior faces. So this
measures the pieces: how many faces, how much area, and what share of them are enclosed.
"""

import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")


def say(msg=""):
    print(msg, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def source_blend(name):
    for kind in ("baked", "padded"):
        path = os.path.join(ROOT, "%s-%s" % (kind, slug(name)), "%s_%s.blend" % (name, kind))
        if os.path.exists(path):
            return path
    return ""


def append_object(blend, object_name):
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj


argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items = []
i = 0
while i < len(tail):
    if tail[i] == "--items" and i + 1 < len(tail):
        items = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    else:
        i += 1

say("=" * 104)
say("COMPONENT PROBE  (report only)")
say("=" * 104)

for name in items:
    blend = source_blend(name)
    obj = append_object(blend, name + "_source") if blend else None
    if obj is None:
        say("COMPONENT_SKIP %-13s no source" % name)
        continue

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    surface = sum(areas)
    enclosed = cut_report.enclosed_faces(points, polys)
    components = cut_report.surface_components(polys)
    component_of = {}
    for index, component in enumerate(components):
        for face in component:
            component_of[face] = index

    body = sum(points, Vector((0.0, 0.0, 0.0))) / float(len(points))
    say("")
    say("ITEM %-13s %4d f  %d piece(s)  surface %.4f m2" % (name, len(polys), len(components), surface))
    for index, component in enumerate(sorted(components, key=lambda c: sum(areas[i] for i in c), reverse=True)):
        area = sum(areas[i] for i in component)
        inside = sum(1 for face in component if enclosed[face])
        share = 100.0 * inside / len(component)
        centre = sum((cut_report.face_centroid(points, polys[f]) for f in component),
                     Vector((0.0, 0.0, 0.0))) / len(component)
        say("  piece %-2d %4d f  %7.4f m2  enclosed %3d (%5.1f%%)  centre (%+.3f %+.3f %+.3f)"
            % (index, len(component), area, inside, share, centre.x, centre.y, centre.z))

    # Which piece does each qualifying sweep actually touch?
    _reachable, rows, _surface = cut_report.hollow_from_loops(points, polys)
    for row in rows:
        touched = defaultdict(int)
        for face in row["faces"]:
            touched[component_of[face]] += 1
        pieces = ", ".join("piece %d x%d" % (piece, count) for piece, count in
                           sorted(touched.items(), key=lambda kv: kv[1], reverse=True))
        say("  sweep opening %.4f m2 (%4.1f%%) dir (%+.2f %+.2f %+.2f) hits %d interior faces -> %s"
            % (row["opening"], 100.0 * row["share"], row["axis"].x, row["axis"].y, row["axis"].z,
               len(row["faces"]), pieces or "nothing"))

say("")
say("COMPONENT_DONE")
