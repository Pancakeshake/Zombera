"""SPIKES AND STRETCH: does a cut shell carry edges far longer than its own local norm?

A cut that opens a cuff by deleting a cap can leave one long thin triangle spanning the opening. On its own that is
a sliver; once the placer moves the two halves apart, the sliver is the RIBBON the render shows between the hands,
and it reads as the whole glove stretching.

Per island this prints the edge-length distribution (median, p99, max), how many edges exceed a multiple of the
median, and the boundary loops with their lengths - a spike usually shows as one edge orders of magnitude over the
median, or as a boundary loop that is degenerate (few vertices spanning a long distance).

    blender --background <cut or padded blend> --python AgentScripts/probe_spikes.py -- \
        [--object Fire_Mans_Gloves] [--factor 5]
"""
import argparse
import collections
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", default="")
parser.add_argument("--factor", type=float, default=5.0, help="an edge longer than this x the median is a suspect")
parser.add_argument("--min", type=int, default=40)
parser.add_argument("--only", default="", help="exact object name; use when one garment must be attributed")
opt = parser.parse_args(argv)


def stats(ob):
    mw = ob.matrix_world
    pts = [mw @ v.co for v in ob.data.vertices]
    edges = [(e.vertices[0], e.vertices[1]) for e in ob.data.edges]
    if not edges:
        return
    lengths = sorted((pts[a] - pts[b]).length for a, b in edges)
    med = lengths[len(lengths) // 2]
    p99 = lengths[int(len(lengths) * 0.99)]
    worst = lengths[-1]

    adj = collections.defaultdict(set)
    for a, b in edges:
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
        islands.append(comp)

    use = collections.Counter()
    for poly in ob.data.polygons:
        vs = list(poly.vertices)
        for k in range(len(vs)):
            a, b = vs[k], vs[(k + 1) % len(vs)]
            use[(a, b) if a < b else (b, a)] += 1

    print("%s: %d verts, %d faces, %d edge(s)" % (ob.name, len(pts), len(ob.data.polygons), len(edges)))
    print("  edge length: median %.1f mm, p99 %.1f mm, max %.1f mm -> worst is %.1fx the median"
          % (med * 1000, p99 * 1000, worst * 1000, worst / max(med, 1e-9)))
    long_edges = [(a, b, (pts[a] - pts[b]).length) for a, b in edges
                  if (pts[a] - pts[b]).length > opt.factor * med]
    print("  %d edge(s) over %.1fx the median%s"
          % (len(long_edges), opt.factor,
             "" if not long_edges else ": longest %s at %.1f mm between verts %d-%d"
             % ("(one)" if len(long_edges) == 1 else "(several)", max(e[2] for e in long_edges) * 1000,
                max(long_edges, key=lambda e: e[2])[0], max(long_edges, key=lambda e: e[2])[1])))
    for n, comp in enumerate(sorted(islands, key=len, reverse=True), start=1):
        if len(comp) < opt.min:
            continue
        cset = set(comp)
        local = [length for (a, b), length in zip(edges, [(pts[a] - pts[b]).length for a, b in edges])
                 if a in cset and b in cset]
        if not local:
            continue
        local.sort()
        lmed = local[len(local) // 2]
        lmax = local[-1]
        boundary = [e for e, c in use.items() if c == 1 and e[0] in cset]
        span = 0.0
        if boundary:
            spans = [(pts[a] - pts[b]).length for a, b in boundary]
            span = max(spans) if spans else 0.0
        flag = "  <-- SUSPECT" if lmax > opt.factor * lmed else ""
        # Every line carries the object name: this probe runs over a whole assembled scene, and a per-island line
        # without it cannot be attributed to a garment once the output is filtered or grepped.
        print("  [%s] island %d: %d verts, median %.1f mm, max %.1f mm (%.1fx), %d boundary edge(s), widest %.1f mm%s"
              % (ob.name, n, len(comp), lmed * 1000, lmax * 1000, lmax / max(lmed, 1e-9),
                 len(boundary), span * 1000, flag))


for ob in bpy.data.objects:
    if ob.type != "MESH":
        continue
    if opt.only and ob.name != opt.only:
        continue
    if opt.object and opt.object not in ob.name:
        continue
    stats(ob)
