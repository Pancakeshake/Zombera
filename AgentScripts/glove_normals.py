"""Are the rebuilt glove's face normals consistent with the hand they were offset from?

    blender -b clothes-fit\\gloves\\dev\\r8.blend --python AgentScripts\\glove_normals.py
    blender -b clothes-fit\\gloves\\dev\\r8.blend --python AgentScripts\\glove_normals.py -- --fix

The rebuilt glove is built from the hand's own faces offset along the hand normals, so a correct face points
the same way as the hand face under it. `orient_outward` tested against a bone-RADIAL direction instead, which
is a different thing on a curled finger, and reported a disagreement it could not resolve (it flipped 166 of
268 flagged faces). Measuring against the hand's own face normal is the test that matches how the mesh was
made, and it is the one that decides whether a selected-to-active bake fires inward (black holes).
"""

import os
import sys

import bpy
from mathutils.bvhtree import BVHTree

def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--"):
            if i + 1 < len(argv) and not argv[i + 1].startswith("--"):
                box[argv[i][2:]] = argv[i + 1]
                i += 2
            else:
                box[argv[i][2:]] = "1"
                i += 1
        else:
            i += 1
    return box


def body_bvh(obj):
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    tris, tri_face = [], []
    for poly in obj.data.polygons:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
            tri_face.append(poly.index)
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)
    normals = [poly.normal.copy() for poly in obj.data.polygons]
    return bvh, normals, tri_face


def main(argv):
    box = options(argv, {"fix": "0"})
    fix = box["fix"] == "1"
    report = {}
    for suffix, body_name in (("M", "UMA_Human_Male"), ("F", "UMA_Human_Female")):
        glove = bpy.data.objects.get("Swat Gloves_" + suffix)
        body = bpy.data.objects.get(body_name)
        if glove is None or body is None:
            say("MISSING glove=%s body=%s" % (glove, body))
            continue
        bvh, normals, tri_face = body_bvh(body)
        matrix = glove.matrix_world
        agree = disagree = 0
        flipped = 0
        flips = []
        for poly in glove.data.polygons:
            centre = matrix @ poly.center
            world_normal = (matrix.to_3x3() @ poly.normal).normalized()
            hit = bvh.find_nearest(centre, 0.05)
            if hit[0] is None or hit[2] is None:
                agree += 1
                continue
            body_normal = (body.matrix_world.to_3x3() @ normals[tri_face[hit[2]]]).normalized()
            if world_normal.dot(body_normal) < 0.0:
                disagree += 1
                flips.append(poly.index)
            else:
                agree += 1
        report[suffix] = (agree, disagree)
        say("NORMALS %s: agree=%d disagree=%d (%.1f%% inward) faces=%d uv_layers=%s"
            % (glove.name, agree, disagree, 100.0 * disagree / max(1, agree + disagree),
               len(glove.data.polygons), [layer.name for layer in glove.data.uv_layers]))
        if fix and flips:
            for index in flips:
                glove.data.polygons[index].flip()
            glove.data.update()
            flipped = len(flips)
            # re-measure after the flip, with the same test
            agree2 = disagree2 = 0
            for poly in glove.data.polygons:
                centre = matrix @ poly.center
                world_normal = (matrix.to_3x3() @ poly.normal).normalized()
                hit = bvh.find_nearest(centre, 0.05)
                if hit[0] is None or hit[2] is None:
                    agree2 += 1
                    continue
                body_normal = (body.matrix_world.to_3x3() @ normals[tri_face[hit[2]]]).normalized()
                if world_normal.dot(body_normal) < 0.0:
                    disagree2 += 1
                else:
                    agree2 += 1
            say("NORMALS %s: flipped=%d  after: agree=%d disagree=%d (%.1f%% inward)"
                % (glove.name, flipped, agree2, disagree2, 100.0 * disagree2 / max(1, agree2 + disagree2)))

    if fix and any(count for _a, count in report.values()):
        path = bpy.data.filepath
        bpy.ops.wm.save_as_mainfile(filepath=path)
        say("SAVED %s" % path)


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
