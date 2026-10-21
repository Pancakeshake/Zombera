"""Mark the four-panel trouser seams on the working copy, along the UV island borders.

The source mesh measures: 507 verts, 992 edges, 484 faces, a UVMap with 22 islands whose four largest hold 342 of
the 484 faces (99, 85, 82, 76). Those four are the front/back and left/right panels - the four-panel cut is
already in the UV layout - so the seams real trousers have are the island borders that are already there.

Marking seams changes NO geometry: vertex count, vertex order, skin weights and every index-based displacement
field survive intact, which is why this is safe where cutting new edge loops would not be.

Run:
  blender --background <pants-source.blend> --python AgentScripts/MarkPanelSeams.py -- [panel-count]
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
panels = int(args[0]) if args else 4

obj = next((o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith("Camo_Pants")), None)
if obj is None:
    raise SystemExit("no Camo_Pants mesh in this file")
me = obj.data
uv = me.uv_layers.active
if uv is None:
    raise SystemExit("no UV layer")

# UV island per face, union-find over shared UV coordinates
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
print("islands: %d, largest face counts %s" % (len(ordered), [len(x) for x in ordered[:8]]))

face_island = {}
for idx, faces in enumerate(ordered):
    for fi in faces:
        face_island[fi] = idx

# an edge is a seam if it separates two different islands, or lies on a panel border
edge_faces = {}
for poly in me.polygons:
    vs = list(poly.vertices)
    k = len(vs)
    for a in range(k):
        i, j = vs[a], vs[(a + 1) % k]
        key = (i, j) if i < j else (j, i)
        edge_faces.setdefault(key, []).append(poly.index)

seam_edges = 0
panel_set = set(range(min(panels, len(ordered))))
for (i, j), faces in edge_faces.items():
    isl = {face_island[f] for f in faces}
    if len(isl) > 1 and (isl & panel_set):
        seam_edges += 1
    elif len(isl) == 1 and next(iter(isl)) in panel_set:
        # keep panel interiors unmarked; the border case above is what matters
        pass

for edge in me.edges:
    a, b = edge.vertices
    key = (a, b) if a < b else (b, a)
    faces = edge_faces.get(key, [])
    isl = {face_island[f] for f in faces}
    edge.use_seam = len(isl) > 1 and bool(isl & panel_set)

marked = sum(1 for e in me.edges if e.use_seam)
print("marked %d of %d edges as four-panel seams (was 0)" % (marked, len(me.edges)))
print("vertex count unchanged: %d" % len(me.vertices))

bpy.ops.wm.save_mainfile()
print("SAVED %s" % bpy.data.filepath)
print("PROBE_DONE")
