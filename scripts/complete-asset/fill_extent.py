"""IS THE COLLAR PART OF THE FILL PIECE, OR OF THE SHELL?

    blender -b <padded blend> --python scripts/complete-asset/fill_extent.py -- --object "Swat Armour" \
        --axis -0.0194,-0.0039 --radius 0.1032

The armour's neck is cut by a cylinder, and whether that is allowed to take the collar depends on one thing: whether
the collar is part of the piece being bored. On the authored mesh the neck is a SEPARATE PIECE - that is what makes
the fill findable at all - so its radial extent about the bore axis says which it is:

    fill stops at the bore radius   ->  the piece is the dish, and the collar is shell that the bore is not allowed
                                        to touch
    fill reaches well past it       ->  the piece IS the collar assembly, and removing it removes the collar

No render can answer this; it is a radius per face.
"""

import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

STEPS = 10


def say(message=""):
    print(message, flush=True)


def main(argv):
    box = {"object": "Swat Armour", "axis": "0,0", "radius": "0.1"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    source = bpy.data.objects.get(box["object"] + "_source")
    if source is None:
        say("FILL_EXTENT_FAIL no %s_source in this file" % box["object"])
        return
    ax, ay = [float(part) for part in box["axis"].split(",")]
    radius = float(box["radius"])

    points = cut_report.world_points(source)
    polys = cut_report.faces(source)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    enclosed = cut_report.enclosed_faces(points, polys)
    surface = sum(areas)
    say("FILL_EXTENT object=%s faces=%d area=%.5f bore_radius=%.4f" % (source.name, len(polys), surface, radius))

    for number, component in enumerate(cut_report.surface_components(polys)):
        share = sum(1 for face in component if enclosed[face]) / float(len(component))
        area = sum(areas[face] for face in component)
        if share < 0.60:
            continue
        reach = [Vector((cut_report.face_centroid(points, polys[face]).x - ax,
                         cut_report.face_centroid(points, polys[face]).y - ay, 0.0)).length
                 for face in component]
        heights = [cut_report.face_centroid(points, polys[face]).z for face in component]
        outside = sum(areas[face] for face, value in zip(component, reach) if value > radius)
        say("FILL_PIECE piece=%d faces=%d area=%.5f centre_z=%.3f enclosed=%.0f%% pieces_of_area_outside_bore=%.5f"
            % (number, len(component), area, sum(heights) / len(heights), share * 100.0, outside))
        say("FILL_PIECE r_min=%.4f r_mean=%.4f r_max=%.4f z=%.3f..%.3f"
            % (min(reach), sum(reach) / len(reach), max(reach), min(heights), max(heights)))
        for step in range(STEPS):
            low = radius * step / STEPS
            high = radius * (step + 1) / STEPS
            chosen = [face for face, value in zip(component, reach) if low <= value < high]
            if chosen:
                say("FILL_RING r=%.4f..%.4f faces=%3d area=%.5f"
                    % (low, high, len(chosen), sum(areas[face] for face in chosen)))
        beyond = [face for face, value in zip(component, reach) if value > radius]
        if beyond:
            say("FILL_RING r>%.4f faces=%3d area=%.5f" % (radius, len(beyond), sum(areas[face] for face in beyond)))
    say("FILL_EXTENT_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
