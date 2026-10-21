"""Census the edge rings (topological "loops") in a generated quad garment mesh.

WHY THIS EXISTS. The garments here come out of Quad Remesher, so they have no authored edge loops - the flow
follows curvature, not anatomy. Before writing anything that "cuts a logical loop" it is worth knowing what
rings the mesh already contains, because the two possible worlds need completely different work:

  * If closed, near-planar rings exist at the stations anatomy cares about (cuff, hem, collar, waist, ankle),
    then cutting is nearly free: an existing ring can be cut with NO new vertices, no UV work, and no risk of
    the fraying that a plane bisect produces.
  * If they do not exist, the cut has to create them, which is the bisect problem already documented - and a
    bisect leaves a planar edge that reads stiff, which is what `--recut-cuff` shipped.

HOW RINGS ARE FOUND. In a quad grid each edge has at most two adjacent faces, and each of those names exactly
one "opposite" edge. So the pairing (edge <-> its opposite across a face) gives every edge a degree of at most
two, and the connected components of that pairing are exactly the edge rings - each a path or a cycle. A
triangle contributes no pair, which physically breaks the ring, so non-quads are accounted for rather than
hidden.

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_edge_rings.py -- \
      --objects "Swat Helmet,Swat Armour,Swat Pants,Swat Boots,Swat Gloves" [--max-planarity 4]
"""

import argparse
import sys

import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="probe_edge_rings")
p.add_argument("--objects", required=True)
p.add_argument("--max-planarity", dest="max_planarity", type=float, default=4.0,
               help="report rings whose vertices all lie within this many mm of their own best-fit plane")
p.add_argument("--show", type=int, default=10, help="how many rings to print per object")
opts = p.parse_args(args)


def ring_census(me):
    """Return (rings, nonquad_faces). A ring is a dict of edges/verts stats."""
    n_edges = len(me.edges)
    edge_verts = [tuple(e.vertices) for e in me.edges]
    # edge index lookup, keyed by sorted vertex pair
    key_to_edge = {}
    for i, (a, b) in enumerate(edge_verts):
        key_to_edge[(a, b) if a < b else (b, a)] = i

    pairs = {}          # edge -> set of opposite edges (within some quad)
    nonquad = 0
    for poly in me.polygons:
        vs = list(poly.vertices)
        if len(vs) != 4:
            nonquad += 1
            continue
        # the four edges, in loop order
        es = []
        ok = True
        for k in range(4):
            a, b = vs[k], vs[(k + 1) % 4]
            e = key_to_edge.get((a, b) if a < b else (b, a))
            if e is None:
                ok = False
                break
            es.append(e)
        if not ok or len(set(es)) != 4:
            nonquad += 1
            continue
        # opposite pairs: edges 0-2 and 1-3
        for x, y in ((es[0], es[2]), (es[1], es[3])):
            pairs.setdefault(x, set()).add(y)
            pairs.setdefault(y, set()).add(x)

    seen = set()
    rings = []
    for start in range(n_edges):
        if start in seen:
            continue
        # walk the connected component
        stack = [start]
        comp = []
        seen.add(start)
        while stack:
            e = stack.pop()
            comp.append(e)
            for nb in pairs.get(e, ()):
                if nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        # a ring of one edge is degenerate; skip
        if len(comp) < 4:
            continue
        deg = [len(pairs.get(e, ())) for e in comp]
        closed = all(d == 2 for d in deg)
        verts = sorted({v for e in comp for v in edge_verts[e]})
        pts = [me.vertices[v].co.copy() for v in verts]
        if len(pts) < 4:
            continue
        centre = sum(pts, Vector((0, 0, 0))) / len(pts)
        arr = np.array([[q.x, q.y, q.z] for q in pts]) - np.array([centre.x, centre.y, centre.z])
        # best-fit plane: the eigenvector of the smallest eigenvalue
        _, vecs = np.linalg.eigh(arr.T @ arr)
        normal = Vector(vecs[:, 0])
        planarity = max(abs((q - centre).dot(normal)) for q in pts) * 1000.0
        length = sum((me.vertices[edge_verts[e][0]].co - me.vertices[edge_verts[e][1]].co).length for e in comp)
        ends = [e for e, d in zip(comp, deg) if d < 2]
        rings.append({
            "edges": len(comp), "verts": len(pts), "closed": closed, "ends": len(ends),
            "planarity_mm": planarity, "length_m": length,
            "centre": (round(centre.x, 3), round(centre.y, 3), round(centre.z, 3)),
            "normal": (round(abs(normal.x), 2), round(abs(normal.y), 2), round(abs(normal.z), 2)),
        })
    return rings, nonquad


print("PROBE %s" % bpy.data.filepath)
for name in [n.strip() for n in opts.objects.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("  %-14s MISSING" % name)
        continue
    me = obj.data
    rings, nonquad = ring_census(me)
    closed = [r for r in rings if r["closed"]]
    planar = [r for r in closed if r["planarity_mm"] <= opts.max_planarity]
    print("")
    print("  %-14s %4d v %4d f  non-quads %2d   rings %3d (closed %3d)  closed+planar<=%.0fmm: %d"
          % (name, len(me.vertices), len(me.polygons), nonquad, len(rings), len(closed),
             opts.max_planarity, len(planar)))
    # A ring worth cutting is closed, reasonably planar, and big enough to be a limb cross-section.
    ranked = sorted(closed, key=lambda r: (r["planarity_mm"], -r["edges"]))
    for r in ranked[:opts.show]:
        print("      %3d edges  %5.1f mm off-plane  len %.3f m  centre %s  |n| %s"
              % (r["edges"], r["planarity_mm"], r["length_m"], r["centre"], r["normal"]))
    if len(closed) > opts.show:
        worst = max(closed, key=lambda r: r["planarity_mm"])
        print("      ... %d more closed rings, least planar %.1f mm" % (len(closed) - opts.show, worst["planarity_mm"]))
print("DONE_EDGE_RINGS")
