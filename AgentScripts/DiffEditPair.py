"""Diff an edited garment against its untouched twin, vertex for vertex.

Shirt_B was edited by hand; Shirt_A is the same geometry untouched, with the same topology and vertex order, so
(B - A) per vertex IS the intended change. This reports where the movement is, how big it is, and which part of
the garment it lands on, so the change can be turned into a pipeline stage rather than a one-off edit.

Run:
  blender --background <edit-pair.blend> --python AgentScripts/DiffEditPair.py -- Shirt_A Shirt_B
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else ["Shirt_A", "Shirt_B"]
ref_name, edited_name = args[0], args[1]


def mesh_of(name):
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("%s missing" % name)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


A, tris = mesh_of(ref_name)
B, _tris_b = mesh_of(edited_name)
if len(A) != len(B):
    raise SystemExit("topology differs: %d vs %d verts - cannot diff" % (len(A), len(B)))

# ---- boundary rings, to name the parts
use = {}
for tri in tris:
    k = len(tri)
    for a in range(k):
        i, j = tri[a], tri[(a + 1) % k]
        key = (i, j) if i < j else (j, i)
        use[key] = use.get(key, 0) + 1
adjacency = [set() for _ in range(len(A))]
for (i, j), count in use.items():
    adjacency[i].add(j)
    adjacency[j].add(i)
edge_adj = {}
for tri in tris:
    k = len(tri)
    for a in range(k):
        i, j = tri[a], tri[(a + 1) % k]
        edge_adj.setdefault(i, set()).add(j)
        edge_adj.setdefault(j, set()).add(i)
boundary = set()
for (i, j), count in use.items():
    if count == 1:
        boundary.add(i)
        boundary.add(j)

rings = []
seen = set()
for start in sorted(boundary):
    if start in seen:
        continue
    stack = [start]
    seen.add(start)
    comp = []
    while stack:
        v = stack.pop()
        comp.append(v)
        for nb in edge_adj[v]:
            if nb in boundary and nb not in seen:
                seen.add(nb)
                stack.append(nb)
    rings.append(sorted(comp))
ring_stats = []
for ring in rings:
    pts = [A[i] for i in ring]
    centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
    ring_stats.append((centre.z, centre, ring))
ring_stats.sort(key=lambda s: -s[0])

named = {}
if len(ring_stats) >= 4:
    named["collar"] = set(ring_stats[0][2])
    named["hem"] = set(ring_stats[-1][2])
    named["cuff_left"] = set(ring_stats[1][2])
    named["cuff_right"] = set(ring_stats[2][2])

# ---- graph distance from each named ring, so "near the cuff" can be reported
def distance_map(seeds, limit=6):
    dist = {i: 0 for i in seeds}
    frontier = list(seeds)
    for d in range(1, limit + 1):
        nxt = []
        for v in frontier:
            for nb in edge_adj[v]:
                if nb not in dist:
                    dist[nb] = d
                    nxt.append(nb)
        frontier = nxt
        if not frontier:
            break
    return dist

near = {}
for name, seeds in named.items():
    table = near.setdefault(name, {})
    for v, d in distance_map(seeds).items():
        if v not in table or d < table[v]:
            table[v] = d

raw = [B[i] - A[i] for i in range(len(A))]
# The two copies are placed side by side on purpose, so the letter-for-letter delta carries that placement
# offset. Take it out as a rigid translation (median per axis, robust to the edited vertices) before measuring
# anything, or the diff reports "every vertex moved 1.35 m in X" and hides the real change entirely.
def median(values):
    ordered = sorted(values)
    return ordered[len(ordered) // 2]

offset = Vector((median([d.x for d in raw]), median([d.y for d in raw]), median([d.z for d in raw])))
disp = [d - offset for d in raw]
mags = [d.length for d in disp]
moved = [i for i in range(len(A)) if mags[i] > 0.001]
mags_sorted = sorted(mags)

print("=" * 96)
print("diff %s -> %s   (%d verts)" % (ref_name, edited_name, len(A)))
print("=" * 96)
print("  placement offset removed: (%+.4f, %+.4f, %+.4f)" % (offset.x, offset.y, offset.z))
print("  moved >1 mm : %d of %d (%.1f%%)" % (len(moved), len(A), 100.0 * len(moved) / len(A)))
print("  median move : %.4f m" % mags_sorted[len(mags_sorted) // 2])
print("  p95 move    : %.4f m" % mags_sorted[int(0.95 * (len(mags_sorted) - 1))])
print("  max move    : %.4f m" % mags_sorted[-1])
if not moved:
    raise SystemExit("no movement detected - was the edit saved?")

# ---- where the movement is
labels = ["collar", "cuff_left", "cuff_right", "hem"]
covered = set()
print()
print("  %-22s %6s %8s %8s %8s" % ("region", "n", "mean", "max", "share"))
for name in labels:
    idx = [i for i in moved if near.get(name, {}).get(i, 99) <= 1]
    covered.update(idx)
    if not idx:
        print("  %-22s %6d" % (name + " (ring+1)", 0))
        continue
    vals = [mags[i] for i in idx]
    print("  %-22s %6d %8.4f %8.4f %7.1f%%"
          % (name + " (ring+1)", len(idx), sum(vals) / len(vals), max(vals),
             100.0 * len(idx) / len(moved)))
rest = [i for i in moved if i not in covered]
if rest:
    vals = [mags[i] for i in rest]
    print("  %-22s %6d %8.4f %8.4f %7.1f%%"
          % ("elsewhere", len(rest), sum(vals) / len(vals), max(vals),
             100.0 * len(rest) / len(moved)))

# ---- direction of the movement, in body terms
total = Vector((0.0, 0.0, 0.0))
for i in moved:
    total += disp[i]
mean_dir = total / len(moved)
print()
print("  mean displacement direction: (%+.3f, %+.3f, %+.3f), length %.4f m"
      % (mean_dir.x, mean_dir.y, mean_dir.z, mean_dir.length))
up = sum(1 for i in moved if disp[i].z > 0.001)
down = sum(1 for i in moved if disp[i].z < -0.001)
print("  moving up: %d   moving down: %d" % (up, down))

# ---- is it a smoothing? compare each moved vertex to its neighbours' average
residual = []
for i in moved:
    if not adjacency[i]:
        continue
    avg = Vector((0.0, 0.0, 0.0))
    for nb in adjacency[i]:
        avg += B[nb]
    avg = avg / len(adjacency[i])
    # how far B pulls the vertex toward its neighbours, compared with A
    before = (avg - A[i]).length
    after = (avg - B[i]).length
    residual.append(before - after)
if residual:
    positive = sum(1 for r in residual if r > 0.0005)
    print("  neighbours closer after edit: %d of %d (%.1f%%) - a smoothing signature"
          % (positive, len(residual), 100.0 * positive / len(residual)))

print()
print("  top movers:")
order = sorted(moved, key=lambda i: -mags[i])[:12]
for i in order:
    p = A[i]
    d = disp[i]
    print("    v%-4d (%+.3f, %+.3f, %+.3f)  moved %.4f m  dir (%+.2f, %+.2f, %+.2f)"
          % (i, p.x, p.y, p.z, mags[i], d.x / mags[i], d.y / mags[i], d.z / mags[i]))
print("PROBE_DONE")
