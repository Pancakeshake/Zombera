"""DOES THE PLACER'S X-MEDIAN SPLIT CUT THROUGH A GLOVE ISLAND?

`place_gloves` divides the source into two halves by sorting every vertex on X and taking the median:

    order = sorted(range(len(points)), key=lambda i: points[i].x)
    clusters = [order[:half], order[half:]]

That is only correct when the two gloves are separated along X with a gap at the median - i.e. one glove entirely
left of it and the other entirely right. If an island straddles the median, the split cuts ONE glove in half, sends
each half to a different hand, and the faces that used to be interior become metres-long edges between the hands.
That is a band/spike across the pair, and it is not the cut's doing: the source shell is clean.

This prints, per connected island, the X range and how many of its vertices fall on each side of the global median,
so an island that the split severs is named rather than inferred. `--object` matches the FITTED object too
(`Fire_Mans_Gloves_M`), where the same test shows which island carries the long edges afterwards.

    blender --background <blend> --python AgentScripts/probe_glove_split.py -- --object Fire_Mans_Gloves
"""
import argparse
import collections
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--top", type=int, default=3, help="longest edges to print per island")
opt = parser.parse_args(argv)


def report(ob):
    mw = ob.matrix_world
    pts = [mw @ v.co for v in ob.data.vertices]
    if not pts:
        return
    adj = collections.defaultdict(set)
    for e in ob.data.edges:
        a, b = e.vertices
        adj[a].add(b)
        adj[b].add(a)
    seen, islands = set(), []
    for start in adj:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        islands.append(sorted(comp))

    xs = sorted(p.x for p in pts)
    median = xs[len(xs) // 2]
    lo_n = sum(1 for x in xs if x < median)
    print("%s: %d verts, %d island(s), global median X %+.4f m (%d below / %d above)"
          % (ob.name, len(pts), len(islands), median, lo_n, len(xs) - lo_n))

    total_cut = 0
    for n, comp in enumerate(sorted(islands, key=len, reverse=True), start=1):
        if len(comp) < 8:
            continue
        cxs = sorted(pts[i].x for i in comp)
        below = sum(1 for x in cxs if x < median)
        above = len(cxs) - below
        cut = below > 0 and above > 0
        total_cut += 1 if cut else 0
        edges = sorted(((pts[a] - pts[b]).length, a, b) for a in comp for b in adj[a] if a < b)
        worst = edges[-1] if edges else (0.0, -1, -1)
        lmed = edges[len(edges) // 2][0] if edges else 0.0
        print("  island %d: %d verts, X %+.4f .. %+.4f m, %d below median / %d above%s"
              % (n, len(comp), cxs[0], cxs[-1], below, above,
                 "   <-- THE SPLIT SEVERS THIS ISLAND" if cut else ""))
        print("             longest local edge %.1f mm (%.1fx its median %.1f mm) between verts %d-%d"
              % (worst[0] * 1000, worst[0] / max(lmed, 1e-9), lmed * 1000, worst[1], worst[2]))
        for length, a, b in reversed(edges[-min(opt.top, len(edges)):]):
            print("             %8.1f mm  vert %3d X%+.3f  ->  vert %3d X%+.3f"
                  % (length * 1000, a, pts[a].x, b, pts[b].x))
    if total_cut:
        print("  VERDICT: %d island(s) straddle the global median - the X-median split cuts them in half."
              % total_cut)
    else:
        print("  VERDICT: no island straddles the median - the X-median split follows the gap between gloves.")


for ob in bpy.data.objects:
    if ob.type == "MESH" and opt.object in ob.name:
        report(ob)
