"""Inventory the glove source, the fitted pair and the hand it must cover. READ-ONLY.

    blender -b clothes-fit/build27.blend --python AgentScripts\glove_inventory.py

Answers the three questions the fit's report cannot:
  1. Where is each glove's WRIST in its own source coordinates (the flat cap, not "nearest the body wrist")?
  2. Which way do the glove's fingers point, and which way is its palm?
  3. What shape is the body's hand - separate fingers or a mitt - and what frame does the hand bone give?
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts", "complete-asset"))


def say(message=""):
    print(message, flush=True)


def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices]


def bbox(points):
    return (Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points))),
            Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points))))


def main():
    say("=" * 92)
    for name in ("Swat Gloves", "Swat Gloves_M", "Swat Gloves_F", "UMA_Human_Male", "UMA_Human_Female"):
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            say("MISSING %s" % name)
            continue
        pts = world_points(obj)
        low, high = bbox(pts)
        say("OBJECT %-18s verts=%-5d groups=%-3d bbox=(%+.3f,%+.3f,%+.3f)..(%+.3f,%+.3f,%+.3f) size=(%.3f,%.3f,%.3f)"
            % (name, len(pts), len(obj.vertex_groups), low.x, low.y, low.z, high.x, high.y, high.z,
               high.x - low.x, high.y - low.y, high.z - low.z))

    src = bpy.data.objects.get("Swat Gloves")
    if src is not None:
        pts = world_points(src)
        xs = sorted(p.x for p in pts)
        # the gap between the two gloves: largest jump in sorted x
        gap, cut = 0.0, 0
        for i in range(1, len(xs)):
            if xs[i] - xs[i - 1] > gap:
                gap, cut = xs[i] - xs[i - 1], i
        say("SOURCE x gap=%.4f at x=%.4f (split index %d of %d) -> L=%d R=%d"
            % (gap, (xs[cut - 1] + xs[cut]) * 0.5, cut, len(xs), cut, len(xs) - cut))
        split = (xs[cut - 1] + xs[cut]) * 0.5
        for side, sel in (("L", [p for p in pts if p.x > split]), ("R", [p for p in pts if p.x <= split])):
            low, high = bbox(sel)
            say("SOURCE_%s n=%d bbox=(%+.3f,%+.3f,%+.3f)..(%+.3f,%+.3f,%+.3f) size=(%.3f,%.3f,%.3f)"
                % (side, len(sel), low.x, low.y, low.z, high.x, high.y, high.z,
                   high.x - low.x, high.y - low.y, high.z - low.z))
            # the wrist cap: the flattest cluster of 4+ coplanar vertices near the glove's low-x end.
            # Rather than guess, report the extents so the direction of the fingers is unambiguous.
            say("SOURCE_%s centroid=(%+.3f,%+.3f,%+.3f)" % (side,
                sum(p.x for p in sel) / len(sel), sum(p.y for p in sel) / len(sel), sum(p.z for p in sel) / len(sel)))

    for body_name, arm_name in (("UMA_Human_Male", "Hips"), ("UMA_Human_Female", "Hips_Female")):
        body = bpy.data.objects.get(body_name)
        arm = bpy.data.objects.get(arm_name)
        if body is None or arm is None:
            say("MISSING body/arm %s %s" % (body_name, arm_name))
            continue
        say("-" * 92)
        say("BODY %s verts=%d" % (body_name, len(body.data.vertices)))
        for stem in ("LeftHand", "RightHand"):
            bone = arm.data.bones.get(stem)
            if bone is None:
                say("HAND %-9s missing" % stem)
                continue
            matrix = arm.matrix_world @ bone.matrix_local
            head = matrix.translation
            axes = [matrix.to_3x3() @ Vector(v) for v in ((1, 0, 0), (0, 1, 0), (0, 0, 1))]
            say("HAND %-9s head=(%+.4f,%+.4f,%+.4f) X=(%+.2f,%+.2f,%+.2f) Y=(%+.2f,%+.2f,%+.2f) Z=(%+.2f,%+.2f,%+.2f)"
                % (stem, head.x, head.y, head.z, *axes[0], *axes[1], *axes[2]))
        fingers = [b for b in arm.data.bones if any(k in b.name.lower() for k in ("fing", "thumb", "index", "middle", "ring", "pinky"))]
        say("FINGER_BONES %d: %s" % (len(fingers), ", ".join(b.name for b in fingers[:12])))
        for stem in ("LeftHand", "RightHand"):
            if stem not in [b.name for b in arm.data.bones]:
                continue
            hand_head = (arm.matrix_world @ arm.data.bones[stem].matrix_local).translation
            near = [p for p in world_points(body) if (p - hand_head).length <= 0.10]
            if near:
                low, high = bbox(near)
                say("HAND_SKIN %-9s n=%d bbox=(%+.3f,%+.3f,%+.3f)..(%+.3f,%+.3f,%+.3f) size=(%.3f,%.3f,%.3f)"
                    % (stem, len(near), low.x, low.y, low.z, high.x, high.y, high.z,
                       high.x - low.x, high.y - low.y, high.z - low.z))
    say("INVENTORY_DONE")


main()
