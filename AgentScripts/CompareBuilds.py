"""Compare every garment object between two .blend builds, vertex by vertex.

The check that answers "did this change touch anything it was not meant to touch?". Both files are opened in
one process - `bpy.ops.wm.open_mainfile` resets the scene, so collecting from the first before opening the
second is fine - and positions are compared in WORLD space, through each object's own matrix.

An object present in one file only, or with a different vertex count, is reported as such rather than skipped:
a topology change is the thing a per-index comparison cannot describe, and silently ignoring it is how "0 of
481" gets quoted about a garment that was rebuilt.

  blender --background --factory-startup --python AgentScripts/CompareBuilds.py -- \
      --a build16.blend --b build17.blend --objects White_Shirt_M,White_Shirt_F,Camo_Pants_M
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--a", required=True)
p.add_argument("--b", required=True)
p.add_argument("--objects", default="",
               help="comma list; empty = every MESH object in file A that is not a body")
p.add_argument("--tolerance", type=float, default=1e-6)
opts = p.parse_args(args)


def collect(path, names):
    bpy.ops.wm.open_mainfile(filepath=path)
    out = {}
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            out[name] = None
            continue
        mw = obj.matrix_world
        out[name] = [tuple(mw @ v.co) for v in obj.data.vertices]
    return out


bpy.ops.wm.open_mainfile(filepath=opts.a)
if opts.objects:
    names = [s.strip() for s in opts.objects.split(",") if s.strip()]
else:
    names = sorted(o.name for o in bpy.data.objects
                   if o.type == "MESH" and not o.name.startswith("UMA_"))
print("BUILDS comparing %d object(s)" % len(names))

A = collect(opts.a, names)
B = collect(opts.b, names)

for name in names:
    a, b = A.get(name), B.get(name)
    if a is None or b is None:
        print("BUILDS %-16s MISSING in %s" % (name, opts.a if a is None else opts.b))
        continue
    if len(a) != len(b):
        # A topology change makes an index comparison meaningless, but "how far did the SHAPE move" is still a fair
        # question: for every vertex of B, the distance to the nearest vertex of A. Reported as p50/p95/max so one
        # stray vertex cannot stand in for the whole garment.
        dists = []
        for pb in b:
            best = 1e9
            for pa in a:
                d = (pa[0] - pb[0]) ** 2 + (pa[1] - pb[1]) ** 2 + (pa[2] - pb[2]) ** 2
                if d < best:
                    best = d
            dists.append(best ** 0.5)
        dists.sort()
        n = len(dists)
        print("BUILDS %-16s TOPOLOGY: %d vs %d vertices; shape moved p50 %.1f mm, p95 %.1f mm, max %.1f mm"
              % (name, len(a), len(b), dists[n // 2] * 1000.0, dists[int(n * 0.95)] * 1000.0,
                 dists[-1] * 1000.0))
        continue
    worst, count = 0.0, 0
    for pa, pb in zip(a, b):
        d = ((pa[0] - pb[0]) ** 2 + (pa[1] - pb[1]) ** 2 + (pa[2] - pb[2]) ** 2) ** 0.5
        if d > opts.tolerance:
            count += 1
            worst = max(worst, d)
    verdict = "identical" if count == 0 else "%d DIFFER" % count
    print("BUILDS %-16s %4d verts  %-14s worst %.4f mm" % (name, len(a), verdict, worst * 1000.0))
print("BUILDS done")
