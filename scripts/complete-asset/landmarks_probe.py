"""THE GARMENT'S OWN NATURAL POINTS: collar, hem, and the two cuffs, measured as boundary loops.

    blender -b <cut blend> --python scripts/complete-asset/landmarks_probe.py -- \
        --item "Swat Armour" [--axis-radius 0.30]

WHY LANDMARKS INSTEAD OF A WEIGHT FIELD. The current fit moves sleeves by weighting on proximity to the body's
arm axis, which needs the sleeve to already be near that axis. A garment authored A-pose has its sleeve pointing
DOWN, so the far end is nowhere near a horizontal arm, its weight is ~0, and nothing rotates - measured on the
armour, 5% of the shell was within 8 cm of an arm bone. Trying to fix that by selecting sleeve vertices on
|x| instead (route_sleeves) also caught the torso's side panels and produced a cape.

Landmarks sidestep both: a garment has exactly four places that mean something anatomical - the collar sits on the
neck, the hem sits over the torso, and the two cuffs end the arms - and all four are BOUNDARY LOOPS, which is a
testable property rather than a distance threshold. The sleeve between its armhole and its cuff is then a
one-dimensional parameter, and mapping that parameter onto the arm's own stations (shoulder / elbow / wrist) is a
reparameterisation: it cannot rotate the torso into a sheet, because it never selects torso at all.

This probe only measures and prints them. It writes nothing.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"item": "Swat Armour", "axis_radius": "0.30"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def loop_centre(points, loop):
    return sum((points[i] for i in loop), Vector()) / len(loop)


def mean_radius(points, loop, centre):
    return sum((points[i] - centre).length for i in loop) / len(loop)


def main(argv):
    box = options(argv)
    obj = bpy.data.objects.get(box["item"])
    if obj is None:
        say("LANDMARK_FAIL no object %r" % box["item"])
        return
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    loops = [loop for loop in cut_report.ordered_loops(cut_report.boundary_edges(polys)) if len(loop) >= 3]
    low_z = min(p.z for p in points)
    high_z = max(p.z for p in points)
    say("LANDMARK item=%s verts=%d faces=%d loops=%d z=%.3f..%.3f"
        % (obj.name, len(points), len(polys), len(loops), low_z, high_z))

    rows = []
    # THE GARMENT IS NOT CENTRED ON x=0. The cut stage lays objects out along X (this one sits at +0.479), so an
    # `abs(centre.x) < 0.10` test for "round the body axis" found nothing and the first run reported the hem as
    # the collar. Everything below is measured from the garment's own centroid instead.
    centre_x = sum(p.x for p in points) / len(points)
    say("LANDMARK centroid_x=%+.4f" % centre_x)
    for index, loop in enumerate(loops):
        centre = loop_centre(points, loop)
        area = cut_report.polygon_area(points, loop)
        rows.append({"index": index, "verts": len(loop), "centre": centre,
                     "radius": mean_radius(points, loop, centre), "area": area,
                     "x": abs(centre.x - centre_x), "z": centre.z})
        say("LANDMARK_LOOP %2d verts=%-3d centre=(%+.3f,%+.3f,%+.3f) radius=%.4f area=%.5f |dx|=%.3f"
            % (index, len(loop), centre.x, centre.y, centre.z,
               rows[-1]["radius"], area, rows[-1]["x"]))

    if not rows:
        say("LANDMARK_FAIL no boundary loops")
        return

    span = high_z - low_z
    # Round the body: within 15% of the garment's own radius, and small enough to be a neck or a waist.
    upright = [row for row in rows if row["x"] < 0.10 and row["radius"] < 0.25]
    collar = max(upright, key=lambda row: row["z"]) if upright else None
    hem = min(upright, key=lambda row: row["z"]) if upright else None
    # Cuffs: far out along x FROM THE CENTROID - the sleeve ends, one per side.
    cuffs = {}
    for side, sign in (("left", 1.0), ("right", -1.0)):
        candidates = [row for row in rows
                      if (row["centre"].x - centre_x) * sign > 0.0 and row["x"] > 0.30
                      and row["radius"] < 0.15]
        if candidates:
            cuffs[side] = max(candidates, key=lambda row: row["x"])

    if collar is not None:
        say("LANDMARK_COLLAR loop=%d centre=(%+.3f,%+.3f,%+.3f) radius=%.4f area=%.5f"
            % (collar["index"], collar["centre"].x, collar["centre"].y, collar["centre"].z,
               collar["radius"], collar["area"]))
    if hem is not None:
        say("LANDMARK_HEM loop=%d centre=(%+.3f,%+.3f,%+.3f) radius=%.4f area=%.5f"
            % (hem["index"], hem["centre"].x, hem["centre"].y, hem["centre"].z,
               hem["radius"], hem["area"]))
    for side, row in cuffs.items():
        say("LANDMARK_CUFF %-5s loop=%d centre=(%+.3f,%+.3f,%+.3f) radius=%.4f area=%.5f |x|=%.3f"
            % (side, row["index"], row["centre"].x, row["centre"].y, row["centre"].z,
               row["radius"], row["area"], row["x"]))
        if collar is not None:
            span_vec = row["centre"] - collar["centre"]
            flat = Vector((span_vec.x, span_vec.y, 0.0))
            drop = math.degrees(math.atan2(abs(span_vec.z), flat.length)) if span_vec.length else 0.0
            say("LANDMARK_AXIS %-5s collar->cuff length=%.4f m  direction=(%+.2f,%+.2f,%+.2f)  "
                "drop below horizontal=%.1f deg"
                % (side, span_vec.length, *(span_vec.normalized()), drop))
    say("LANDMARK_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
