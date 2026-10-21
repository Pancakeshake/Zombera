"""WHICH PIECES OF A FITTED GARMENT ARE ON THE ARM, and which are only near it.

    blender -b <fitted.blend> --python scripts/complete-asset/arm_probe.py -- \
        --item "Swat Armour_M" [--rig Hips] [--reach 0.10]

WHY. "The sleeves hang beside the torso" is a picture, not a measurement, and the fit's own gate cannot see it:
every sleeve vertex can be 2 mm from the body surface and still be 20 cm from the arm, because the distance a
garment check measures is to whatever body surface is nearest - the ribs, when the sleeve is beside them.

So this measures each loose piece against the ARM AXIS, bone segment by bone segment, and reports the shortest
distance from the piece's vertices to that line. A sleeve is a piece whose vertices sit within an arm radius of
the arm line; anything outboard of that is hanging in space regardless of what it is close to.
"""

import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

ARM_BONES = ("LeftShoulder", "LeftArm", "LeftForeArm", "LeftForearm", "LeftHand",
             "RightShoulder", "RightArm", "RightForeArm", "RightForearm", "RightHand")
TORSO_BONES = ("Hips", "Spine", "Spine1", "Spine2", "Chest")


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"item": "Swat Armour_M", "rig": "", "reach": "0.10", "pieces": "12"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def segment_distance(point, head, tail):
    span = tail - head
    length = span.length_squared
    if length < 1e-12:
        return (point - head).length
    t = max(0.0, min(1.0, (point - head).dot(span) / length))
    return (point - (head + span * t)).length


def rig_of(name):
    if name:
        obj = bpy.data.objects.get(name)
        return obj if obj is not None and obj.type == "ARMATURE" else None
    return next((obj for obj in bpy.data.objects if obj.type == "ARMATURE"), None)


def bone_segments(rig, names):
    segments = []
    for bone in rig.pose.bones:
        if bone.name not in names:
            continue
        head = rig.matrix_world @ bone.head
        tail = rig.matrix_world @ bone.tail
        segments.append((bone.name, head, tail))
    return segments


def main(argv):
    box = options(argv)
    item = bpy.data.objects.get(box["item"])
    if item is None:
        say("ARM_FAIL no object %r" % box["item"])
        return
    rig = rig_of(box["rig"])
    if rig is None:
        say("ARM_FAIL no armature")
        return

    arms = bone_segments(rig, ARM_BONES)
    torso = bone_segments(rig, TORSO_BONES)
    say("ARM_RIG %r bones=%d arm_segments=%d" % (rig.name, len(rig.pose.bones), len(arms)))
    for name, head, tail in arms:
        say("ARM_BONE %-14s head=(%+.3f,%+.3f,%+.3f) tail=(%+.3f,%+.3f,%+.3f) length=%.3f"
            % (name, head.x, head.y, head.z, tail.x, tail.y, tail.z, (tail - head).length))
    if not arms:
        say("ARM_FAIL none of %s are bones on %r; bones are %s"
            % (list(ARM_BONES), rig.name, sorted(b.name for b in rig.pose.bones)[:40]))
        return

    points = cut_report.world_points(item)
    polys = cut_report.faces(item)
    components = cut_report.surface_components(polys)
    reach = float(box["reach"])

    rows = []
    for component in components:
        verts = {v for face in component for v in polys[face]}
        corners = [points[v] for v in verts]
        centroid = sum(corners, Vector()) / len(corners)
        area = sum(cut_report.polygon_area(points, polys[face]) for face in component)
        arm = min((segment_distance(point, head, tail), name)
                  for point in corners for name, head, tail in arms)
        near = sum(1 for point in corners
                   if min(segment_distance(point, head, tail) for _n, head, tail in arms) <= reach)
        body = min(segment_distance(point, head, tail) for point in corners
                   for _n, head, tail in torso) if torso else 9.9
        rows.append({"faces": len(component), "verts": len(verts), "area": area, "centroid": centroid,
                     "arm": arm[0], "bone": arm[1], "torso": body, "near": near, "corners": len(corners),
                     "low": Vector((min(p.x for p in corners), min(p.y for p in corners),
                                    min(p.z for p in corners))),
                     "high": Vector((max(p.x for p in corners), max(p.y for p in corners),
                                     max(p.z for p in corners)))})
    rows.sort(key=lambda row: row["area"], reverse=True)

    total = 0.0
    for row in rows:
        inside = row["arm"] <= reach
        total += row["area"] if inside else 0.0
        size = row["high"] - row["low"]
        say("ARM_PIECE %-9s faces=%-4d area=%.4f centroid=(%+.3f,%+.3f,%+.3f) size=(%.3f,%.3f,%.3f) "
            "arm=%.4f (%s) near=%-4d/%-4d (%.0f%%) torso=%.4f"
            % ("ON ARM" if inside else "DETACHED", row["faces"], row["area"],
               row["centroid"].x, row["centroid"].y, row["centroid"].z,
               size.x, size.y, size.z, row["arm"], row["bone"],
               row["near"], row["corners"], 100.0 * row["near"] / max(1, row["corners"]), row["torso"]))
    surface = sum(row["area"] for row in rows)
    detached = [row for row in rows if row["arm"] > reach]
    say("ARM_SUMMARY item=%s pieces=%d reach=%.3f on_arm_area=%.4f (%.1f%%) detached_area=%.4f (%.1f%%) "
        "detached_pieces=%d"
        % (item.name, len(rows), reach, total, 100.0 * total / max(1e-9, surface),
           surface - total, 100.0 * (surface - total) / max(1e-9, surface), len(detached)))
    say("ARM_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
