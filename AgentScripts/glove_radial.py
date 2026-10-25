"""Is there glove cloth OUTSIDE each hand-skin vertex? Radial test, robust to the cuff opening.

    blender -b <blend> --python AgentScripts\glove_radial.py

The ray tests both have a blind spot. The vertex-normal ray trusts normals this body does not have reliably;
the parity ray can exit through the cuff opening and call an enclosed point "outside". This one asks the
question directly in the coordinates a glove is built in: take the vertex's own nearest bone point Q, and
compare its distance from Q with the distance of the nearest glove point from the same Q. Cloth outside means
the glove is farther from the bone than the skin at that vertex.
"""

import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "..", "scripts", "complete-asset"))
import glove_probe as probe  # noqa: E402


def bone_segments(arm, side):
    mw = arm.matrix_world
    bones = arm.data.bones
    prefix = side[:-4] if side.endswith("Hand") else side
    out = []
    names = [side] + [n for n in bones.keys() if n.startswith(prefix + "HandFinger")]
    for name in names:
        out.append((mw @ bones[name].head_local, mw @ bones[name].tail_local))
    return out


def main():
    depsgraph = bpy.context.evaluated_depsgraph_get()
    for body_name, glove_name in (("UMA_Human_Male", "Swat Gloves_M"), ("UMA_Human_Female", "Swat Gloves_F")):
        body = bpy.data.objects.get(body_name)
        glove = bpy.data.objects.get(glove_name)
        if body is None or glove is None:
            continue
        body_points, _normals, _polys = probe.evaluated(body, depsgraph)
        glove_points, _gn, glove_polys = probe.evaluated(glove, depsgraph)
        glove_bvh = BVHTree.FromPolygons([tuple(p) for p in glove_points], probe.triangulate(glove_polys),
                                         all_triangles=True, epsilon=0.0)
        arm = next((m.object for m in body.modifiers if m.type == "ARMATURE" and m.object), None)
        for side in ("LeftHand", "RightHand"):
            segments = bone_segments(arm, side)
            skin = probe.hand_skin(body_points, arm, side)
            wrist = probe.bone_head(arm, side)
            bone = arm.data.bones.get(side)
            direction = ((arm.matrix_world @ bone.tail_local) - wrist).normalized()
            covered = 0
            finger_covered = finger_total = 0
            gaps = []
            for index in skin:
                point = body_points[index]
                best = None
                for a, b in segments:
                    ab = b - a
                    denom = ab.dot(ab)
                    t = 0.0 if denom < 1e-12 else max(0.0, min(1.0, (point - a).dot(ab) / denom))
                    q = a + ab * t
                    distance = (point - q).length
                    if best is None or distance < best[1]:
                        best = (q, distance)
                q, r_skin = best
                hit = glove_bvh.find_nearest(point, 0.25)
                if hit[0] is None:
                    gaps.append(1.0)
                    continue
                r_glove = (hit[0] - q).length
                ok = r_glove >= r_skin - 0.0005
                if ok:
                    covered += 1
                else:
                    gaps.append(r_skin - r_glove)
                if (point - wrist).dot(direction) >= 0.12:
                    finger_total += 1
                    if ok:
                        finger_covered += 1
            print("RADIAL %-18s %-9s covered %d/%d (%.1f%%)  fingers %d/%d (%.1f%%)  worst gap %.2f mm"
                  % (glove_name, side, covered, len(skin), 100.0 * covered / max(1, len(skin)),
                     finger_covered, finger_total, 100.0 * finger_covered / max(1, finger_total),
                     (max(gaps) * 1000.0) if gaps else 0.0), flush=True)


main()
