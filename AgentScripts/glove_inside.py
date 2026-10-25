"""Is a hand-skin point INSIDE the glove shell? Ray parity, which does not trust vertex normals.

    blender -b <fitted.blend> --python AgentScripts\glove_inside.py

The coverage ray-cast used by `glove_probe.py` shoots along the body's own vertex normal. On a low-poly hand
those normals are unreliable, so it reports bare skin where the glove is 6 mm away and cannot be the final
word. Parity is: cast along +Z and count crossings; odd means inside the closed glove shell.
"""

import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts", "complete-asset"))
import glove_probe as probe  # noqa: E402


def main():
    depsgraph = bpy.context.evaluated_depsgraph_get()
    for body_name, glove_name in (("UMA_Human_Male", "Swat Gloves_M"), ("UMA_Human_Female", "Swat Gloves_F")):
        body = bpy.data.objects.get(body_name)
        glove = bpy.data.objects.get(glove_name)
        if body is None or glove is None:
            continue
        body_points, _normals, _polys = probe.evaluated(body, depsgraph)
        glove_points, _gn, glove_polys = probe.evaluated(glove, depsgraph)
        bvh = BVHTree.FromPolygons([tuple(p) for p in glove_points], probe.triangulate(glove_polys),
                                   all_triangles=True, epsilon=0.0)
        arm = next((m.object for m in body.modifiers if m.type == "ARMATURE" and m.object), None)
        for side in ("LeftHand", "RightHand"):
            skin = probe.hand_skin(body_points, arm, side)
            inside = 0
            tested = 0
            finger_inside = 0
            finger_total = 0
            body_inside = 0
            body_total = 0
            wrist = probe.bone_head(arm, side)
            bone = arm.data.bones.get(side)
            direction = ((arm.matrix_world @ bone.tail_local) - wrist).normalized()
            for index in skin:
                point = body_points[index]
                origin = point.copy()
                crossings, distance = 0, 0.0
                hit = bvh.ray_cast(origin, Vector((0.0, 0.0, 1.0)), 0.30)
                while hit[0] is not None and crossings < 20:
                    crossings += 1
                    step = (hit[0] - origin).length
                    distance += step + 1e-4
                    origin = hit[0] + Vector((0.0, 0.0, 1e-4))
                    hit = bvh.ray_cast(origin, Vector((0.0, 0.0, 1.0)), 0.30 - distance)
                tested += 1
                is_inside = crossings % 2 == 1
                if is_inside:
                    inside += 1
                if 0.045 <= (point - wrist).dot(direction) < 0.12:
                    body_total += 1
                    if is_inside:
                        body_inside += 1
                if (point - wrist).dot(direction) >= 0.12:
                    finger_total += 1
                    if is_inside:
                        finger_inside += 1
            print("INSIDE %-18s %-9s %d/%d (%.0f%%)  palm %d/%d (%.0f%%)  fingers %d/%d (%.0f%%)"
                  % (glove_name, side, inside, tested, 100.0 * inside / max(1, tested),
                     body_inside, body_total, 100.0 * body_inside / max(1, body_total),
                     finger_inside, finger_total, 100.0 * finger_inside / max(1, finger_total)), flush=True)


main()
