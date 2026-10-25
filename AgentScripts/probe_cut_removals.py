"""What does `cut` actually remove from the SLEEVE? Match padded-retopo faces to cut-retopo faces.

Face centroids are compared with a 2 mm tolerance, because the cut also SNAPS rim vertices (measured: 104 of them),
which shifts any face touching a rim. Faces with no match inside 2 mm are removals; they are then clustered by
position so the answer is "the end cap" or "a band", not a face count.

    blender -b --factory-startup --python AgentScripts/probe_cut_removals.py
"""
import os

import bpy
from mathutils import Vector

PADDED = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"
CUT = r"A:\Zombera\clothes-fit\build76\steps\02-cut\cut-armour.blend"
OUT = r"A:\Zombera\clothes-fit\markers\cut-removals.txt"

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def centroids(obj):
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    out = []
    for poly in obj.data.polygons:
        centre = Vector((0.0, 0.0, 0.0))
        for index in poly.vertices:
            centre += points[index]
        out.append(centre / len(poly.vertices))
    return out


bpy.ops.wm.open_mainfile(filepath=PADDED)
padded = bpy.data.objects["Swat Armour"]
before = centroids(padded)

with bpy.data.libraries.load(CUT, link=False) as (source, target):
    target.objects = ["Swat Armour"]
cut = target.objects[0]
after = centroids(cut)

say("=" * 88)
say("CUT REMOVALS  -  padded %d faces, cut %d faces" % (len(before), len(after)))
say("=" * 88)

missing = []
for centre in before:
    nearest = min((centre - other).length for other in after)
    if nearest > 0.002:
        missing.append(centre)

say("faces with no counterpart within 2 mm: %d" % len(missing))

# cluster by proximity so the report says WHERE, not just how many
clusters = []
for centre in missing:
    for cluster in clusters:
        if (centre - cluster["centre"]).length <= 0.09:
            cluster["points"].append(centre)
            cluster["centre"] = sum(cluster["points"], Vector()) / len(cluster["points"])
            break
    else:
        clusters.append({"centre": centre, "points": [centre]})

say("")
say("%-6s %6s  %-26s %s" % ("id", "faces", "centroid", "extent"))
for number, cluster in enumerate(sorted(clusters, key=len if False else lambda c: -len(c["points"]))):
    pts = cluster["points"]
    low = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    high = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    say("%-6d %6d  (%7.4f,%7.4f,%7.4f)  %.3f x %.3f x %.3f"
        % (number, len(pts), cluster["centre"].x, cluster["centre"].y, cluster["centre"].z,
           high.x - low.x, high.y - low.y, high.z - low.z))

open(OUT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("WROTE", OUT)
