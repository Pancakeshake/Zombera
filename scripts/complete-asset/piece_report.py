"""WHAT THE REMESH HAD TO SPEND ITS QUADS ON: every loose piece, its area, and its size in quad widths.

    blender -b <padded blend> --python scripts/complete-asset/piece_report.py -- \
        --item "Swat Armour" --source "Swat Armour_source" [--budget 1500]

WHY. A remesh target is a FACE COUNT, so it is spent in proportion to surface area. A garment is mostly large
panels with a few small hard props on it - a radio, an antenna, a buckle - and those props are exactly the
detail that reads as missing when they go. Measured on the SWAT armour: the rendered retopo is clean and
uniform and has no radio, because a 1500-quad budget over 2.5 m2 of slightly-double-sided cloth is a ~4 cm
quad, and the radio is 3.

Reporting each piece's area AND its bounding-box extent against the quad size the budget buys says which
pieces cannot survive at that budget, before a render has to show it.
"""

import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"item": "Swat Armour", "source": "Swat Armour_source", "budget": "1500"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def pieces(points, polys):
    components = cut_report.surface_components(polys)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    rows = []
    for component in components:
        corners = [points[vertex] for face in component for vertex in polys[face]]
        low = Vector((min(p.x for p in corners), min(p.y for p in corners), min(p.z for p in corners)))
        high = Vector((max(p.x for p in corners), max(p.y for p in corners), max(p.z for p in corners)))
        out = high - low
        rows.append({"faces": len(component), "area": sum(areas[i] for i in component),
                     "low": low, "high": high, "size": out,
                     "centre": (low + high) * 0.5,
                     "flattest": min(out.x, out.y, out.z)})
    return sorted(rows, key=lambda row: row["area"], reverse=True)


def report(label, object_name, budget, points, polys):
    rows = pieces(points, polys)
    surface = sum(row["area"] for row in rows)
    quad = (surface / budget) ** 0.5 if budget else 0.0
    say("PIECE %-26s pieces=%-3d faces=%-5d surface=%.3f m2  budget=%d -> quad edge %.3f m"
        % (label, len(rows), len(polys), surface, budget, quad))
    for index, row in enumerate(rows):
        size = row["size"]
        say("PIECE_ROW %-12s %2d f=%-4d area=%.4f (%.1f%%) size=(%.3f,%.3f,%.3f) "
            "quads_wide=%.1f CENTRE=(%+.3f,%+.3f,%+.3f)"
            % (label, index, row["faces"], row["area"], 100.0 * row["area"] / max(1e-9, surface),
               size.x, size.y, size.z, row["flattest"] / quad if quad else 0.0,
               row["centre"].x, row["centre"].y, row["centre"].z))


def main(argv):
    box = options(argv)
    budget = int(box["budget"])
    for key, label in (("item", "retopo"), ("source", "source")):
        obj = bpy.data.objects.get(box[key])
        if obj is None:
            say("PIECE_SKIP no object %r" % box[key])
            continue
        report(label, obj.name, budget, cut_report.world_points(obj), cut_report.faces(obj))
        say("")
    say("PIECE_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
