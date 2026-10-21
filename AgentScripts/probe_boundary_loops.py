"""Enumerate the boundary loops of a mesh, so a torn hole can be told from a designed opening.

A shirt legitimately has a collar, a hem and two cuffs - all boundary loops. A tear is a boundary loop
too. They are separated by SIZE and by shape, so this prints both for every loop.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_boundary_loops.py -- White_Shirt
"""

import sys

import bpy

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt"]


def loops_of(mesh):
    """Walk boundary edges into closed loops. Returns a list of vertex-index lists."""
    edge_use = {}
    for poly in mesh.polygons:
        verts = list(poly.vertices)
        for a in range(len(verts)):
            i, j = verts[a], verts[(a + 1) % len(verts)]
            key = (i, j) if i < j else (j, i)
            edge_use[key] = edge_use.get(key, 0) + 1

    boundary_edges = [k for k, n in edge_use.items() if n == 1]
    if not boundary_edges:
        return []

    adjacency = {}
    for i, j in boundary_edges:
        adjacency.setdefault(i, []).append(j)
        adjacency.setdefault(j, []).append(i)

    seen = set()
    loops = []
    for start in adjacency:
        if start in seen:
            continue
        loop = [start]
        seen.add(start)
        current = start
        prev = None
        while True:
            nxt = None
            for cand in adjacency.get(current, []):
                if cand == prev:
                    continue
                if cand not in seen:
                    nxt = cand
                    break
            if nxt is None:
                break
            loop.append(nxt)
            seen.add(nxt)
            prev, current = current, nxt
        if len(loop) > 2:
            loops.append(loop)
    return loops


for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %s MISSING" % name)
        continue
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    loops = loops_of(obj.data)
    print("=" * 90)
    print("%s: %d verts, %d faces, %d boundary loops" % (name, len(obj.data.vertices),
                                                          len(obj.data.polygons), len(loops)))
    print("=" * 90)
    for k, loop in enumerate(sorted(loops, key=len, reverse=True)):
        perimeter = 0.0
        for a in range(len(loop)):
            perimeter += (pts[loop[a]] - pts[loop[(a + 1) % len(loop)]]).length
        zs = [pts[i].z for i in loop]
        xs = [pts[i].x for i in loop]
        ys = [pts[i].y for i in loop]
        print("  loop %d: %-4d edges  perimeter %.4f m  centre (%+.3f, %+.3f, %+.3f)"
              "  x span %.3f  z span %.3f"
              % (k, len(loop), perimeter,
                 (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2,
                 max(xs) - min(xs), max(zs) - min(zs)))
print("PROBE_DONE")
