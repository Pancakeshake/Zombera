"""Is the body poking THROUGH a garment between its faces, or is the cloth just short of the body?

The pipeline's own check samples FACE CENTRES ("no body through the cloth"), so a body vertex that pushes
out between two of a garment's large quads is invisible to it: no face centre is inside, every vertex is
outside, and the render still shows skin. That is the boot heel's documented failure mode ("a face of the
body's foot through even when every vertex is inside"), and the fix there was `cover_faces`.

This measures it directly, from the other side: for every BODY vertex near the garment, take the nearest
point on the garment's surface and ask which side of that surface it is on.

    signed > 0  -> OUTSIDE the garment: visible skin, i.e. poke-through
    signed < 0  -> inside the garment, which is where a body is supposed to be

    blender --background <fitted.blend> --python AgentScripts\\probe_poke_through.py -- \
        --body UMA_Human_Male --object "Swat Pants_M" --band 0.75,1.10 [--near 0.12]
"""
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"body": "", "object": "", "band": [0.75, 1.10], "near": 0.12}
    key = None
    for token in args:
        if token in ("--body", "--object", "--band", "--near"):
            key = token[2:]
            continue
        if key == "band":
            lo, hi = token.split(",")
            out["band"] = [float(lo), float(hi)]
        elif key == "near":
            out["near"] = float(token)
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
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    polys = [tuple(p.vertices) for p in obj.data.polygons]
    tree = BVHTree.FromPolygons(points, polys, all_triangles=False, epsilon=0.0)

    lo, hi = opt["band"]
    body_matrix = body.matrix_world
    worst = []
    counted = 0
    outside = 0
    for vertex in body.data.vertices:
        co = body_matrix @ vertex.co
        if not (lo <= co.z <= hi):
            continue
        location, normal, index, distance = tree.find_nearest(co, opt["near"] + 0.05)
        if location is None or distance is None or distance > opt["near"]:
            continue
        counted += 1
        signed = (co - location).dot(normal)
        if signed > 0.0005:
            outside += 1
            worst.append((signed, co.copy(), distance))
    print("BODY %s vs %s" % (body.name, obj.name))
    print("  %d body vertex/vertices within %.3f m of the cloth in band z %.2f..%.2f"
          % (counted, opt["near"], lo, hi))
    print("  %d of them OUTSIDE the cloth surface (skin visible through it), %d inside"
          % (outside, counted - outside))
    worst.sort(reverse=True)
    for signed, co, distance in worst[:12]:
        print("    %+.4f m outside  at %7.4f %7.4f %7.4f   (%.4f m from a face)"
              % (signed, co.x, co.y, co.z, distance))
    if outside:
        print("  worst %+.4f m at z %.4f" % (worst[0][0], worst[0][1].z))


main()
