"""Is a garment's gap a HOLE or an inside-out patch? Those look identical in a render.

A hole has a boundary edge whose neighbour face is missing, so the body shows through. An inside-out patch
has all its faces present and none of them visible, because the renderer culls its back face - and the body
behind it shows through exactly the same way. The two need opposite fixes, so this counts them separately:

  boundary    number of boundary edges (an edge used by one face) and the loops they form, with each loop's
              centroid and z range. A closed shell has ZERO; an open one has one loop per opening (hem, neck,
              cuff) and nowhere else.
  inward      faces whose normal points toward the body instead of away from it, reported per z-band, plus
              how many of them sit over the seat band (the region a render shows as a hole).

    blender --background <fitted.blend> --python AgentScripts\\probe_garment_gaps.py -- \
        --body UMA_Human_Male --object "Swat Pants_M" [--band 0.80,1.10]
"""
import sys

import bpy
from mathutils import Vector


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"body": "UMA_Human_Male", "object": "", "band": [0.80, 1.10]}
    key = None
    for token in args:
        if token in ("--body", "--object", "--band"):
            key = token[2:]
            continue
        if key == "band":
            lo, hi = token.split(",")
            out["band"] = [float(lo), float(hi)]
        elif key:
            out[key] = token
        key = None
    return out


def main():
    opt = argv()
    obj = bpy.data.objects.get(opt["object"])
    body = bpy.data.objects.get(opt["body"])
    if obj is None or body is None:
        raise SystemExit("no object %r or body %r" % (opt["object"], opt["body"]))
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    tris = [tuple(p.vertices) for p in obj.data.polygons]
    print("OBJECT %s  %d verts  %d faces" % (obj.name, len(points), len(tris)))

    # ---- boundary edges: an edge used once instead of twice
    use = {}
    for tri in tris:
        for i in range(len(tri)):
            a, b = tri[i], tri[(i + 1) % len(tri)]
            key = (a, b) if a < b else (b, a)
            use[key] = use.get(key, 0) + 1
    border = [e for e, count in use.items() if count == 1]
    parent = {v: v for v in range(len(points))}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for a, b in border:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra
    loops = {}
    for a in [v for e in border for v in e]:
        loops.setdefault(find(a), set()).add(a)
    print("BOUNDARY %d edge(s) in %d loop(s)" % (len(border), len(loops)))
    for index, (_, verts) in enumerate(sorted(loops.items(), key=lambda kv: -len(kv[1]))):
        pts = [points[v] for v in verts]
        centre = sum(pts, Vector((0, 0, 0))) / float(len(pts))
        zs = [p.z for p in pts]
        print("  loop %d  %3d verts  centroid %7.4f %7.4f %7.4f  z %.4f..%.4f"
              % (index, len(verts), centre.x, centre.y, centre.z, min(zs), max(zs)))

    # ---- inward faces: compare the face normal with the direction away from the body's nearest vertex
    body_points = [body.matrix_world @ v.co for v in body.data.vertices]
    lo, hi = opt["band"]
    inside_band = [0, 0]
    inward_all = 0
    bands = {}
    for tri in tris:
        centre = sum((points[i] for i in tri), Vector((0, 0, 0))) / float(len(tri))
        edge1 = points[tri[1]] - points[tri[0]]
        edge2 = points[tri[2]] - points[tri[0]]
        normal = edge1.cross(edge2)
        if normal.length < 1e-12:
            continue
        normal.normalize()
        nearest = min(body_points, key=lambda p: (p - centre).length_squared)
        outward = centre - nearest
        if outward.length < 1e-9:
            continue
        if normal.dot(outward.normalized()) < 0.0:
            inward_all += 1
            bands[int(centre.z * 10)] = bands.get(int(centre.z * 10), 0) + 1
            if lo <= centre.z <= hi:
                inside_band[0] += 1
    print("INWARD %d of %d faces point toward the body" % (inward_all, len(tris)))
    for tenth in sorted(bands):
        print("  z %.1f..%.1f  %d" % (tenth / 10.0, tenth / 10.0 + 0.1, bands[tenth]))
    print("INWARD in band z %.2f..%.2f : %d" % (lo, hi, inside_band[0]))


main()
