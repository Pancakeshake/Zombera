"""Retopologise + re-UV the trousers SOURCE, so the crotch has geometry instead of a flat bridge.

Why this exists: measuring the fitted trousers against their source showed max edge stretch 4.47x with 57 edges
over 2x, and the worst three on the centreline at z 0.73-0.80 - the crotch. Capping stretch against the source
brought that to 1.88x and zero edges over 2x, but the render still showed a flat V-shaped shelf across the crotch,
because the source spans it with a handful of large triangles. That is a topology problem and a cap cannot fix it:
3,480 edge clamps were fighting a shape the mesh could not express.

So this stage refines the source itself:

  1. find edges much longer than the mesh median (the sparse bridging faces, not the whole garment);
  2. subdivide those edges in bmesh, which INTERPOLATES the loop UV data - so the camo texture stays continuous
     across the new vertices instead of needing a re-unwrap;
  3. re-derive the four-panel seam flags from the UV islands, because subdivision changes which edges exist;
  4. report before/after counts and refuse to save if the UV layer or the seams did not survive.

Run:
  blender --background clothes-fit/pants-source.blend --python scripts/blender/RetopoPantsSource.py -- `
      <out.blend> [source-name] [passes] [factor]
"""

import os
import sys

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_path = args[0] if args else r"A:\Zombera\clothes-fit\pants-source-retopo.blend"
source = args[1] if len(args) > 1 else "Camo_Pants"
passes = int(args[2]) if len(args) > 2 else 2
factor = float(args[3]) if len(args) > 3 else 1.6

obj = bpy.data.objects.get(source)
if obj is None:
    raise SystemExit("%s missing" % source)
me = obj.data
if me.uv_layers.active is None:
    raise SystemExit("no UV layer - subdivision would have nothing to interpolate")

before = (len(me.vertices), len(me.edges), len(me.polygons))
uv_name = me.uv_layers.active.name

bm = bmesh.new()
bm.from_mesh(me)
uv_layer = bm.loops.layers.uv.get(uv_name)
if uv_layer is None:
    raise SystemExit("bmesh lost the UV layer")

subdivided = 0
for p in range(passes):
    lengths = sorted(e.calc_length() for e in bm.edges)
    if not lengths:
        break
    median = lengths[len(lengths) // 2]
    threshold = median * factor
    targets = [e for e in bm.edges if e.calc_length() > threshold]
    if not targets:
        print("  pass %d: nothing over %.2fx median (%.4f m)" % (p + 1, factor, median))
        break
    bmesh.ops.subdivide_edges(bm, edges=targets, cuts=1, use_grid_fill=True)
    subdivided += len(targets)
    print("  pass %d: median edge %.4f m, subdivided %d edges over %.4f m"
          % (p + 1, median, len(targets), threshold))

bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(me)
bm.free()
me.update()

after = (len(me.vertices), len(me.edges), len(me.polygons))
print("  vertices %d -> %d, edges %d -> %d, faces %d -> %d"
      % (before[0], after[0], before[1], after[1], before[2], after[2]))

uv = me.uv_layers.get(uv_name)
if uv is None:
    raise SystemExit("UV layer did not survive")

# re-derive four-panel seams from the UV islands, since subdivision created new edges
face_uv = [tuple((round(uv.data[li].uv.x, 5), round(uv.data[li].uv.y, 5)) for li in poly.loop_indices)
           for poly in me.polygons]
parent = list(range(len(me.polygons)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


by_uv = {}
for fi, coords in enumerate(face_uv):
    for c in coords:
        by_uv.setdefault(c, []).append(fi)
for faces in by_uv.values():
    for other in faces[1:]:
        union(faces[0], other)

islands = {}
for fi in range(len(me.polygons)):
    islands.setdefault(find(fi), []).append(fi)
ordered = sorted(islands.values(), key=len, reverse=True)
face_island = {}
for idx, faces in enumerate(ordered):
    for fi in faces:
        face_island[fi] = idx
panel_set = set(range(min(4, len(ordered))))

edge_faces = {}
for poly in me.polygons:
    vs = list(poly.vertices)
    k = len(vs)
    for a in range(k):
        i, j = vs[a], vs[(a + 1) % k]
        key = (i, j) if i < j else (j, i)
        edge_faces.setdefault(key, []).append(poly.index)

for edge in me.edges:
    a, b = edge.vertices
    key = (a, b) if a < b else (b, a)
    isl = {face_island[f] for f in edge_faces.get(key, [])}
    edge.use_seam = len(isl) > 1 and bool(isl & panel_set)

seams = sum(1 for e in me.edges if e.use_seam)
degenerate = 0
for poly in me.polygons:
    if poly.area < 1e-9:
        degenerate += 1

print("  UV islands: %d (largest %s)" % (len(ordered), [len(x) for x in ordered[:6]]))
print("  four-panel seams: %d   degenerate faces: %d" % (seams, degenerate))
if seams == 0:
    raise SystemExit("seams lost - refusing to save")

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
print("SAVED %s" % out_path)
print("PROBE_DONE")
