"""HOW MUCH COLLAR IS LEFT, angle by angle round the neck.

    blender -b <blend> --python scripts/complete-asset/neck_gap.py -- --object "Swat Armour" \
        --axis 0.4594,-0.0039 --radius 0.1032

The close-up showed the new rim and the collar's top edge CROSSING at the front, which reads as a tear but is not a
count. Both loops are rings about the same axis, so they can be compared by azimuth: at each angle, the rim's
height against the collar's. Where the rim is higher than the collar's top edge, the cut has gone through the
collar and there is no collar at that angle at all.

A NECK HOLE AND A COLLAR ARE THE SAME RING. Which is why this is worth printing rather than judging: the answer is
a height per angle, and a single mean would hide a collar that is 9 cm tall at the back and zero at the front.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

SECTORS = 12


def say(message=""):
    print(message, flush=True)


def planar(points, loop, centre):
    return [(points[index] - centre).length for index in loop]


def mean_radius(points, loop, centre, axis):
    values = []
    for index in loop:
        offset = points[index] - centre
        values.append((offset - axis * offset.dot(axis)).length)
    return sum(values) / len(values) if values else 0.0


def by_sector(points, loop, centre, axis):
    """{sector: [z, ...]} - the loop's vertices binned by the angle they sit at."""
    bins = {}
    for index in loop:
        offset = points[index] - centre
        side = offset - axis * offset.dot(axis)
        angle = math.atan2(side.y, side.x)
        sector = int(((angle + math.pi) / (2.0 * math.pi)) * SECTORS) % SECTORS
        bins.setdefault(sector, []).append(points[index].z)
    return bins


def main(argv):
    box = {"object": "Swat Armour", "axis": "0,0", "radius": "0.1"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    obj = bpy.data.objects.get(box["object"])
    if obj is None:
        say("NECK_GAP_FAIL no object %r" % box["object"])
        return
    ax, ay = [float(part) for part in box["axis"].split(",")]
    radius = float(box["radius"])
    centre = Vector((ax, ay, 0.0))
    axis = Vector((0.0, 0.0, 1.0))

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    loops = [loop for loop in cut_report.ordered_loops(cut_report.boundary_edges(polys)) if len(loop) >= 3]
    if len(loops) < 2:
        say("NECK_GAP_FAIL needs two loops, found %d" % len(loops))
        return

    # WHICH LOOP IS WHICH IS NAMED, NOT GUESSED. Two attempts to pick the collar automatically got it wrong in
    # different ways - first the hem (26 vertices at r 0.194, because a radius about the neck axis says nothing about
    # what a ring is), then a 10-vertex sliver at r 0.1065. `neck_probe.py` prints every loop with its area and
    # centre, so the two rings round the neck can be named once and measured from then on.
    indexed = {"rim": None, "collar": None}
    if "rim" in box and "collar" in box:
        try:
            indexed["rim"] = loops[int(box["rim"])]
            indexed["collar"] = loops[int(box["collar"])]
        except (ValueError, IndexError):
            say("NECK_GAP_FAIL --rim/--collar must be loop indices from neck_probe.py (0..%d)" % (len(loops) - 1))
            return
    if indexed["rim"] is not None:
        rim, collar = indexed["rim"], indexed["collar"]
    else:
        scored = sorted(loops, key=lambda loop: abs(mean_radius(points, loop, centre, axis) - radius))
        rim = scored[0]
        rim_z = sum(points[index].z for index in rim) / len(rim)
        outer = [loop for loop in loops
                 if loop is not rim
                 and radius * 1.02 <= mean_radius(points, loop, centre, axis) <= radius * 1.8
                 and abs(sum(points[index].z for index in loop) / len(loop) - rim_z) < 0.12]
        if not outer:
            say("NECK_GAP_FAIL nothing sits outside the rim - there is no collar left")
            return
        collar = min(outer, key=lambda loop: mean_radius(points, loop, centre, axis))

    say("NECK_GAP object=%s rim_verts=%d rim_radius=%.4f collar_verts=%d collar_radius=%.4f"
        % (obj.name, len(rim), mean_radius(points, rim, centre, axis),
           len(collar), mean_radius(points, collar, centre, axis)))

    rim_bins = by_sector(points, rim, centre, axis)
    collar_bins = by_sector(points, collar, centre, axis)
    cut_through = 0
    covered = 0
    for sector in range(SECTORS):
        low = -180.0 + sector * 360.0 / SECTORS
        high = low + 360.0 / SECTORS
        rim_z = rim_bins.get(sector)
        collar_z = collar_bins.get(sector)
        if not rim_z or not collar_z:
            say("NECK_SECTOR %6.0f..%+.0f deg  rim=%s collar=%s  (no vertex)"
                % (low, high, "yes" if rim_z else "-", "yes" if collar_z else "-"))
            continue
        top_of_rim, bottom_of_collar = max(rim_z), min(collar_z)
        height = bottom_of_collar - top_of_rim
        if height <= 0.0:
            cut_through += 1
            verdict = "COLLAR CUT THROUGH"
        else:
            covered += 1
            verdict = "%.3f m of collar" % height
        say("NECK_SECTOR %6.0f..%+.0f deg  rim_top=%.3f collar_bottom=%.3f  %s"
            % (low, high, top_of_rim, bottom_of_collar, verdict))
    say("NECK_GAP_SUMMARY sectors=%d with_collar=%d cut_through=%d" % (SECTORS, covered, cut_through))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
