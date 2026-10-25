"""Where is a fitted glove, per island, against the hand it is supposed to be on?

A glove is the one item the fit does not place: its geometry IS its fit, so `--glove-prefitted` skips
`place_gloves` and only weights and parents it. That makes its position inherited entirely from the source
object - and the source is PER BODY (a rebuilt glove is generated from one body's own hand). So the question
this answers is not "did the fit move it" but "is this source even the right hand's":

    per island: verts, centroid, distance to the nearest BODY vertex, and the distance from that island's
    centroid to each hand bone head.

A glove that is on the hand reads a few centimetres from its own hand bone and under 1 cm from body skin; a
glove from the other race's rebuild reads far from the hand and from the skin at the same time.

    blender --background <fitted.blend> --python AgentScripts\\probe_glove_place.py -- \
        --body UMA_Human_Male --rig Hips --gloves "Swat Gloves_M" [--gloves "Swat Gloves_F"]
"""
import math
import sys

import bpy
from mathutils import Vector


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"body": "UMA_Human_Male", "rig": "Hips", "gloves": []}
    key = None
    for token in args:
        if token in ("--body", "--rig", "--gloves"):
            key = token[2:]
            continue
        if key == "gloves":
            out["gloves"].append(token)
            key = None
        elif key:
            out[key] = token
            key = None
    return out


def islands(points, tris):
    """Connected components of the mesh's own triangles. A pair of gloves is 2."""
    parent = list(range(len(points)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for tri in tris:
        a = find(tri[0])
        for other in tri[1:]:
            b = find(other)
            if a != b:
                parent[b] = a
    groups = {}
    for index in range(len(points)):
        groups.setdefault(find(index), []).append(index)
    return list(groups.values())


def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices], [list(p.vertices) for p in obj.data.polygons]


def nearest(point, candidates):
    best = (1e9, None)
    for other in candidates:
        d = (other - point).length
        if d < best[0]:
            best = (d, other)
    return best


def main():
    opt = argv()
    body = bpy.data.objects.get(opt["body"])
    rig = bpy.data.objects.get(opt["rig"])
    if body is None or rig is None:
        raise SystemExit("no body %r or rig %r in this file" % (opt["body"], opt["rig"]))
    body_points, _ = world_points(body)
    heads = {b.name: rig.matrix_world @ b.head for b in rig.data.bones
             if b.name in ("LeftHand", "RightHand", "LeftArm", "RightArm")}
    print("BODY %s  %d verts" % (body.name, len(body_points)))
    for name, point in sorted(heads.items()):
        print("  bone %-10s %8.4f %8.4f %8.4f" % (name, point.x, point.y, point.z))
    for name in opt["gloves"]:
        obj = bpy.data.objects.get(name)
        if obj is None:
            print("GLOVE %s  ABSENT" % name)
            continue
        points, tris = world_points(obj)
        groups = islands(points, tris)
        print("GLOVE %s  %d verts  %d island(s)" % (name, len(points), len(groups)))
        for index, group in enumerate(sorted(groups, key=len, reverse=True)):
            centre = Vector((0.0, 0.0, 0.0))
            for i in group:
                centre += points[i]
            centre /= float(len(group))
            skin, _ = nearest(centre, body_points)
            sides = " ".join("%s %.3f" % (b[:5], (centre - p).length) for b, p in sorted(heads.items()))
            print("  island %d  %4d verts  centroid %7.4f %7.4f %7.4f  skin %.4f m  hand: %s"
                  % (index, len(group), centre.x, centre.y, centre.z, skin, sides))
        # The glove's own tip-to-tip length: a pair on two hands spans roughly the shoulder width.
        far = max((nearest(p, body_points)[0] for p in points[::max(1, len(points) // 60)]))
        print("  worst sampled distance to skin %.4f m" % far)


main()
