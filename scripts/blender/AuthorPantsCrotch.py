"""Author a real crotch on the trousers source: a midline rise seam plus a crotch seam ring.

Why this and not another deformation. Three fitting-side attempts each moved the failure somewhere else:

  * pinch the inner walls apart  -> gap widened 8 mm to 43 mm, crotch still a large flat panel
  * gusset (subdivide the bridge) -> adds geometry but the patch still spans, because projection lands it on thigh
  * weld the bridge onto each leg -> matches a hand knife edit exactly (469 faces), but collapses to a hard SPIKE

The reason none of them work is that a ~500-vertex mesh with about thirteen triangles spanning the crotch cannot
represent one. Real trousers put a SEAM there: a centre-front / centre-back rise seam that runs down the midline
and meets at the crotch, joining two separate panels. That is a curve in the mesh, not a deformation of it.

So this cuts one, procedurally and only in the crotch region:

  1. find where the source stops being two separate legs (the lowest height whose midline is occupied);
  2. bisect only the faces in a small band around that point, on the midline plane, which inserts a genuine edge
     loop along the rise - front panel on one side, back panel on the other;
  3. optionally subdivide that band so the seam has enough resolution to curve rather than crease;
  4. re-derive the four-panel seam flags, and refuse to save if the UV layer or the seam set is lost.

UVs survive because this cuts Blender's own mesh data, which interpolates loop UVs onto the new vertices.

Run:
  blender --background clothes-fit/pants-source.blend --python scripts/blender/AuthorPantsCrotch.py -- `
      <out.blend> [source-name] [band-below] [band-above] [cuts]
"""

import os
import sys

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_path = args[0] if args else r"A:\Zombera\clothes-fit\pants-source-crotch.blend"
source = args[1] if len(args) > 1 else "Camo_Pants"
band_below = float(args[2]) if len(args) > 2 else 0.14
band_above = float(args[3]) if len(args) > 3 else 0.08
cuts = int(args[4]) if len(args) > 4 else 1

obj = bpy.data.objects.get(source)
if obj is None:
    raise SystemExit("%s missing" % source)
me = obj.data
if me.uv_layers.active is None:
    raise SystemExit("no UV layer")
uv_name = me.uv_layers.active.name
before = (len(me.vertices), len(me.edges), len(me.polygons))

bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
uv_layer = bm.loops.layers.uv.get(uv_name)
if uv_layer is None:
    raise SystemExit("bmesh lost the UV layer")

xs = [v.co.x for v in bm.verts]
centre_x = (min(xs) + max(xs)) * 0.5

# where the source stops being two separate legs: the lowest height with geometry near the midline
zs = sorted(v.co.z for v in bm.verts)
step = (zs[-1] - zs[0]) / 200.0
split_z = None
for k in range(200):
    z = zs[0] + step * k
    near = [v for v in bm.verts if abs(v.co.z - z) <= step and abs(v.co.x - centre_x) < 0.012]
    if near:
        split_z = z
        break
if split_z is None:
    raise SystemExit("could not find the leg split")
print("  centre x %.4f, legs join at z %.4f" % (centre_x, split_z))

lo = split_z - band_below
hi = split_z + band_above
geom_faces = [f for f in bm.faces
              if lo <= (sum(v.co.z for v in f.verts) / len(f.verts)) <= hi
              and max(abs(v.co.x - centre_x) for v in f.verts) < 0.16]
if not geom_faces:
    raise SystemExit("no faces in the crotch band")
print("  crotch band z %.3f .. %.3f : %d faces, %.1f%% of the mesh"
      % (lo, hi, len(geom_faces), 100.0 * len(geom_faces) / len(bm.faces)))

if cuts > 0:
    edges = set()
    for f in geom_faces:
        for e in f.edges:
            edges.add(e)
    bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=cuts, use_grid_fill=True)
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    print("  subdivided %d edges (cuts %d)" % (len(edges), cuts))
    geom_faces = [f for f in bm.faces
                  if lo - band_below <= (sum(v.co.z for v in f.verts) / len(f.verts)) <= hi + band_above
                  and max(abs(v.co.x - centre_x) for v in f.verts) < 0.16]

geom = []
seen_v, seen_e = set(), set()
for f in geom_faces:
    geom.append(f)
    for e in f.edges:
        if e.index not in seen_e:
            seen_e.add(e.index)
            geom.append(e)
    for v in f.verts:
        if v.index not in seen_v:
            seen_v.add(v.index)
            geom.append(v)

result = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6,
                                plane_co=(centre_x, 0.0, 0.0), plane_no=(1.0, 0.0, 0.0),
                                clear_inner=False, clear_outer=False)
cut = result.get("geom_cut", [])
cut_verts = [g for g in cut if isinstance(g, bmesh.types.BMVert)]
print("  rise seam: bisected the crotch band, %d new vertices on the midline" % len(cut_verts))

bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(me)
bm.free()
me.update()

after = (len(me.vertices), len(me.edges), len(me.polygons))
print("  vertices %d -> %d, edges %d -> %d, faces %d -> %d"
      % (before[0], after[0], before[1], after[1], before[2], after[2]))

uv = me.uv_layers.get(uv_name)
if uv is None:
    raise SystemExit("UV layer did not survive the cut")

# ---- re-derive the four-panel seams from the UV islands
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

seams = 0
for edge in me.edges:
    a, b = edge.vertices
    key = (a, b) if a < b else (b, a)
    isl = {face_island[f] for f in edge_faces.get(key, [])}
    edge.use_seam = len(isl) > 1 and bool(isl & panel_set)
    if edge.use_seam:
        seams += 1

degenerate = sum(1 for p in me.polygons if p.area < 1e-9)
print("  UV islands %d, seams %d, degenerate faces %d" % (len(ordered), seams, degenerate))
if seams == 0 or degenerate > 0:
    raise SystemExit("refusing to save: seams lost or degenerate faces created")

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
print("SAVED %s" % out_path)
print("PROBE_DONE")
