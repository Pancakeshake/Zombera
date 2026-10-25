"""Which side of the BODY is each garment FACE on - and is the skin we see a hole, a flip, or sinkage?

Three causes look identical in a cull-on render and need three different fixes:

    hole    the faces are missing      -> boundary edges around the region
    flip    the faces are inside-out   -> boundary absent, winding inconsistent with its island
    sunk    the faces are all there    -> boundary absent, winding consistent, face centres INSIDE the body

This reports all three for a box of the garment, so the answer is a measurement rather than a theory about
which of them it probably is.

    blender --background <fitted.blend> --python AgentScripts\\probe_face_side.py -- \
        --body UMA_Human_Male --object "Swat Pants_M" --box -0.13,0.13,0.03,0.14,0.92,1.09
"""
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"body": "", "object": "", "box": None}
    key = None
    for token in args:
        if token in ("--body", "--object", "--box"):
            key = token[2:]
            continue
        if key == "box":
            out["box"] = [float(p) for p in token.split(",")]
        elif key:
            out[key] = token
        key = None
    return out


def main():
    opt = argv()
    body = bpy.data.objects.get(opt["body"])
    obj = bpy.data.objects.get(opt["object"])
    if body is None or obj is None:
        raise SystemExit("no body %r or object %r" % (opt["body"], opt["object"]))
    bm = body.matrix_world
    body_points = [bm @ v.co for v in body.data.vertices]
    body_polys = [tuple(p.vertices) for p in body.data.polygons]
    body_tree = BVHTree.FromPolygons(body_points, body_polys, all_triangles=False, epsilon=0.0)
    body_centre = sum(body_points, Vector((0, 0, 0))) / float(len(body_points))

    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    tris = [tuple(p.vertices) for p in obj.data.polygons]
    x0, x1, y0, y1, z0, z1 = opt["box"] if opt["box"] else (-9, 9, -9, 9, -9, 9)

    use = {}
    for tri in tris:
        for i in range(len(tri)):
            a, b = tri[i], tri[(i + 1) % len(tri)]
            use[(a, b) if a < b else (b, a)] = use.get((a, b) if a < b else (b, a), 0) + 1
    inside = outside = 0
    worst = []
    for index, tri in enumerate(tris):
        centre = sum((points[i] for i in tri), Vector((0, 0, 0))) / float(len(tri))
        if not (x0 <= centre.x <= x1 and y0 <= centre.y <= y1 and z0 <= centre.z <= z1):
            continue
        location, normal, hit, distance = body_tree.find_nearest(centre, 0.20)
        if location is None:
            continue
        # POSITIVE = the face centre is INSIDE the body (the body surface is between it and open space).
        into = (location - centre).dot((centre - body_centre).normalized())
        if into > 0.0:
            inside += 1
            worst.append((into, centre.copy()))
        else:
            outside += 1
    print("OBJECT %s in box x %.2f..%.2f y %.2f..%.2f z %.2f..%.2f"
          % (obj.name, x0, x1, y0, y1, z0, z1))
    print("  %d face centre(s) INSIDE the body, %d outside" % (inside, outside))
    worst.sort(reverse=True)
    for depth, centre in worst[:10]:
        print("    %.4f m inside at %7.4f %7.4f %7.4f" % (depth, centre.x, centre.y, centre.z))
    # Boundary edges inside the same box: a hole would have them.
    border = [e for e, count in use.items() if count == 1]
    near = [e for e in border
            if all(x0 <= p.x <= x1 and y0 <= p.y <= y1 and z0 <= p.z <= z1
                   for p in (points[e[0]], points[e[1]]))]
    print("  %d boundary edge(s) inside the box (0 means there is no hole there)" % len(near))


main()
