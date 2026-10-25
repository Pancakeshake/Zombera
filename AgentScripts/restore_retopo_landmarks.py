"""Restore the hand-placed retopo markers, then snap each to the nearest surface. NO L/R averaging.

The positions below are the ones read back from the blend at 16:57, before the clean step moved anything. They are
hard-coded here rather than re-derived, because they are the user's judgement and the point of restoring them is to
get exactly those numbers back.

    blender -b clothes-fit/markers/retopo-landmarks.blend --python AgentScripts/restore_retopo_landmarks.py
"""
import json

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

OUT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.blend"
JSON_OUT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.json"
REPORT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks-restore.txt"
OBJECT = "Swat Armour"

HAND = {
    "armpit_L":    (0.2466, 0.0341, -0.0010),
    "armpit_R":    (-0.2420, 0.0282, 0.0031),
    "pelvis":      (0.0206, -0.1394, -0.2754),
    "lower_back":  (0.0003, 0.2194, -0.1938),
    "neck_front":  (0.0020, -0.1036, 0.2333),
    "elbow_L":     (0.3476, 0.1474, -0.0519),
    "neck_back":   (-0.0002, 0.1097, 0.3657),
    "upper_arm_L": (0.3940, 0.0454, 0.1677),
    "elbow_R":     (-0.3657, 0.1468, -0.0440),
    "upper_arm_R": (-0.3746, 0.0454, 0.1572),
    "forearm_L":   (0.4729, 0.0285, -0.2870),
    "upper_back":  (0.0009, 0.1928, 0.2540),
    "shoulder_R":  (-0.2418, 0.0167, 0.3087),
    "forearm_R":   (-0.4711, 0.0285, -0.2652),
    "chest_L":     (0.1271, -0.1581, 0.1041),
    "shoulder_L":  (0.2194, 0.0167, 0.3224),
    "chest_R":     (-0.1028, -0.1583, 0.1043),
    "hem":         (-0.0005, 0.0141, -0.4076),
    "wrist_R":     (-0.3848, 0.0363, -0.4404),
    "wrist_L":     (0.3839, 0.0363, -0.4404),
}

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


obj = bpy.data.objects[OBJECT]
matrix = obj.matrix_world.copy()
points = [matrix @ v.co for v in obj.data.vertices]
tree = BVHTree.FromPolygons(points, [list(p.vertices) for p in obj.data.polygons], all_triangles=False)

say("=" * 88)
say("RESTORE + SNAP ONLY  -  no L/R averaging")
say("=" * 88)

data = {}
for name, hand in sorted(HAND.items()):
    mark = bpy.data.objects.get(name)
    if mark is None:
        say("  %-13s MISSING from the file" % name)
        continue
    hand_point = Vector(hand)
    location, _normal, _index, _distance = tree.find_nearest(hand_point)
    snapped = location if location is not None else hand_point
    mark.location = snapped
    data[name] = [round(v, 5) for v in snapped]
    say("  %-13s hand (%7.4f,%7.4f,%7.4f)  snap %6.4f m  -> (%7.4f,%7.4f,%7.4f)"
        % (name, hand_point.x, hand_point.y, hand_point.z, (snapped - hand_point).length,
           snapped.x, snapped.y, snapped.z))

say("")
for side in ("L", "R"):
    pass
centre_x = (min(p.x for p in points) + max(p.x for p in points)) / 2.0
for pair in ("shoulder", "upper_arm", "elbow", "forearm", "wrist", "chest", "armpit"):
    left = data.get(pair + "_L")
    right = data.get(pair + "_R")
    if left is None or right is None:
        continue
    gap = (Vector(left) - Vector((2.0 * centre_x - right[0], right[1], right[2]))).length
    say("  %-12s kept as placed: mirror gap %6.4f m" % (pair, gap))

open(JSON_OUT, "w", encoding="utf-8").write(json.dumps(data, indent=2, sort_keys=True))
say("")
say("wrote %s" % JSON_OUT)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)
open(REPORT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("DONE", flush=True)
