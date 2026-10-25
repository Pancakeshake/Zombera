"""Snap the retopo landmarks to the cloth and make each mirrored pair agree, then save.

TWO CLEAN-UPS, both asked for:
  1. EVERY MARKER TO THE NEAREST SURFACE POINT. Measured before this ran: hem 24 mm, upper_arm_L 19 mm,
     neck_front 18 mm, chest_L 14 mm and armpit_R 9 mm sat off the cloth.
  2. EACH L/R PAIR AVERAGED ACROSS THE MESH'S OWN CENTRE PLANE, so the left and right markers describe the same
     landmark. The pairs differed by 10-75 mm after the hand edits, and two of them disagree on which face of the
     sleeve they are on.

    blender -b clothes-fit/markers/retopo-landmarks.blend --python AgentScripts/clean_retopo_landmarks.py
"""
import json
import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

OUT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.blend"
JSON_OUT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.json"
REPORT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks-clean.txt"
OBJECT = "Swat Armour"

PAIRS = ("shoulder", "upper_arm", "elbow", "forearm", "wrist", "chest", "armpit")
SINGLES = ("hem", "neck_front", "neck_back", "upper_back", "lower_back", "pelvis")

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


obj = bpy.data.objects[OBJECT]
matrix = obj.matrix_world.copy()
points = [matrix @ v.co for v in obj.data.vertices]
polys = [list(p.vertices) for p in obj.data.polygons]
tree = BVHTree.FromPolygons(points, polys, all_triangles=False)

centre_x = (min(p.x for p in points) + max(p.x for p in points)) / 2.0

say("=" * 92)
say("CLEAN RETOPO LANDMARKS  -  to the surface, L/R averaged")
say("=" * 92)
say("object %s  centre plane x = %.4f" % (obj.name, centre_x))
say("")


def snap(point):
    location, _normal, _index, _distance = tree.find_nearest(point)
    return location if location is not None else point


before = {o.name: o.location.copy() for o in bpy.data.objects if o.name in PAIRS or o.name in SINGLES}

# ---- mirrored pairs: average the two after reflecting one through the centre plane
for pair in PAIRS:
    left = bpy.data.objects.get(pair + "_L")
    right = bpy.data.objects.get(pair + "_R")
    if left is None or right is None:
        say("  %-12s MISSING a side" % pair)
        continue
    left_reflected = Vector((2.0 * centre_x - left.location.x, left.location.y, left.location.z))
    mean = (left_reflected + right.location) * 0.5
    left_target = Vector((2.0 * centre_x - mean.x, mean.y, mean.z))
    right_target = mean
    for mark, target in ((left, left_target), (right, right_target)):
        snapped = snap(target)
        was = mark.location.copy()
        mark.location = snapped
        say("  %-12s %-3s moved %6.4f  (%7.4f,%7.4f,%7.4f) -> (%7.4f,%7.4f,%7.4f)"
            % (pair, mark.name[-1], (snapped - was).length, was.x, was.y, was.z,
               snapped.x, snapped.y, snapped.z))

for name in SINGLES:
    mark = bpy.data.objects.get(name)
    if mark is None:
        continue
    was = mark.location.copy()
    mark.location = snap(mark.location)
    say("  %-12s     moved %6.4f  (%7.4f,%7.4f,%7.4f) -> (%7.4f,%7.4f,%7.4f)"
        % (name, (mark.location - was).length, was.x, was.y, was.z,
           mark.location.x, mark.location.y, mark.location.z))

say("")
for pair in PAIRS:
    left = bpy.data.objects.get(pair + "_L")
    right = bpy.data.objects.get(pair + "_R")
    if left is None or right is None:
        continue
    mirror_gap = (left.location - Vector((2.0 * centre_x - right.location.x, right.location.y,
                                          right.location.z))).length
    say("  %-12s mirror gap %6.4f m   midpoint x %+.4f" % (pair, mirror_gap,
                                                           (left.location.x + right.location.x) / 2.0 - centre_x))

data = {}
for name, mark in ((o.name, o) for o in bpy.data.objects if o.type == "MESH" and o.name in before):
    data[name] = [round(v, 5) for v in mark.location]
open(JSON_OUT, "w", encoding="utf-8").write(json.dumps(data, indent=2, sort_keys=True))
say("")
say("wrote %s (%d markers)" % (JSON_OUT, len(data)))

bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)
open(REPORT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("DONE", flush=True)
