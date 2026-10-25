"""List the closing patches `cut` would seal on the authored armour, with their world position.

`cut_transfer.decide_source` cannot be imported (it runs its own main), so this repeats the one rule that
decides a seal - `find_closing_patches` with verdict 'cut' and roundness >= CUT_MIN_ROUNDNESS - and prints
each patch's ring centre, normal, radius, area and where it sits relative to the garment.
"""
import os
import sys

import bpy
from mathutils import Vector

REPO = r"A:\Zombera"
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))

import cut_report  # noqa: E402

PADDED = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"
OUT = r"A:\Zombera\clothes-fit\sleeve-probe\armour-seals.txt"

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


bpy.ops.wm.open_mainfile(filepath=PADDED)
obj = bpy.data.objects.get("Swat Armour_source")
if obj is None:
    raise SystemExit("no Swat Armour_source")

matrix = obj.matrix_world
points = [matrix @ v.co for v in obj.data.vertices]
polys = [list(p.vertices) for p in obj.data.polygons]
say("=" * 96)
say("ARMOUR SEALS  -  closing patches the cut deletes")
say("=" * 96)
say("object %s  %d verts %d faces  matrix_world translation %s"
    % (obj.name, len(points), len(polys), tuple(round(v, 4) for v in matrix.translation)))

low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
centre = (low + high) * 0.5
say("bbox %.3f..%.3f x  %.3f..%.3f y  %.3f..%.3f z   centre (%.3f, %.3f, %.3f)"
    % (low.x, high.x, low.y, high.y, low.z, high.z, centre.x, centre.y, centre.z))

patches = cut_report.find_closing_patches(points, polys)
say("")
say("closing patches found: %d   (CUT_MIN_ROUNDNESS %.2f)" % (len(patches), cut_report.CUT_MIN_ROUNDNESS))
for patch in patches:
    ring = patch["ring"]
    mean_r = sum((points[i] - patch["centre"]).length for i in ring) / len(ring)
    verdict = "CUT" if (patch["verdict"] == "cut" and patch["roundness"] >= cut_report.CUT_MIN_ROUNDNESS) else "keep"
    say("  %s %-4s faces=%3d ring=%2d  centre (%.3f, %.3f, %.3f)  normal (%.2f, %.2f, %.2f)  r %.4f  area %.4f  round %.2f  along %.2f  interior %s"
        % (patch["id"], verdict, patch["face_count"], len(ring), patch["centre"].x, patch["centre"].y,
           patch["centre"].z, patch["normal"].x, patch["normal"].y, patch["normal"].z, mean_r,
           patch["area"], patch["roundness"], patch["along"], patch["interior"]))

say("")
say("reading: a sleeve end sits far out on |x| with a ring radius near the cuff (~0.06 m);")
say("         a hem sits at the bottom of the torso and is large; a neck sits high and centred.")

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("WROTE", OUT, flush=True)
