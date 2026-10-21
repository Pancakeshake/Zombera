"""Copy the source trousers into a working file and inspect the panel structure that is already there.

The master must not be modified, so the source is copied out. Before adding geometry, this asks whether the mesh
already carries a four-panel cut in its UV layout: if the UVs are split into front/back/left/right islands, the
island borders ARE the seams, and marking them costs no topology change - which matters because new vertices would
invalidate every weight and every index-based field downstream.

Run:
  blender --background <master.blend> --python AgentScripts/BuildPanelledPants.py -- `
      <out.blend> [source-name]
"""

import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_path = args[0] if args else r"A:\Zombera\clothes-fit\pants-source.blend"
source = args[1] if len(args) > 1 else "Camo_Pants"

src = bpy.data.objects.get(source)
if src is None:
    raise SystemExit("%s missing" % source)

obj = src.copy()
obj.data = src.data.copy()
obj.name = source + "_WORK"
obj.data.name = source + "_WORK"
bpy.context.scene.collection.objects.link(obj)
if obj.parent is not None:
    obj.parent = None
obj.matrix_world = src.matrix_world.copy()

me = obj.data
print("=" * 96)
print("%s copy: %d verts, %d edges, %d faces" % (source, len(me.vertices), len(me.edges), len(me.polygons)))
print("=" * 96)

uv = me.uv_layers.active
if uv is None:
    print("  NO UV LAYER - texturing is not in the mesh at all")
else:
    print("  uv layer: %s" % uv.name)
    counts = {}
    for loop in me.loops:
        key = (round(uv.data[loop.index].uv.x, 4), round(uv.data[loop.index].uv.y, 4))
        counts[key] = counts.get(key, 0) + 1
    print("  distinct UV coords: %d  (a welded panel layout has far fewer than %d loops)"
          % (len(counts), len(me.loops)))

    # UV islands: faces connected through shared UV coordinates
    face_uvs = []
    for poly in me.polygons:
        face_uvs.append(tuple((round(uv.data[li].uv.x, 4), round(uv.data[li].uv.y, 4))
                              for li in poly.loop_indices))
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
    for fi, coords in enumerate(face_uvs):
        for c in coords:
            by_uv.setdefault(c, []).append(fi)
    for faces in by_uv.values():
        first = faces[0]
        for other in faces[1:]:
            union(first, other)
    roots = {}
    for fi in range(len(me.polygons)):
        roots.setdefault(find(fi), []).append(fi)
    sizes = sorted((len(v) for v in roots.values()), reverse=True)
    print("  UV islands: %d   face counts: %s" % (len(roots), sizes[:8]))

# existing marked seams, if any
seams = sum(1 for e in me.edges if e.use_seam)
print("  edges already marked as seam: %d" % seams)

# is it one closed shell or two leg tubes plus a body?
edge_use = {}
for poly in me.polygons:
    vs = list(poly.vertices)
    k = len(vs)
    for a in range(k):
        i, j = vs[a], vs[(a + 1) % k]
        key = (i, j) if i < j else (j, i)
        edge_use[key] = edge_use.get(key, 0) + 1
boundary = sum(1 for c in edge_use.values() if c == 1)
print("  boundary edges: %d  (3 rings = waist plus two ankles)" % boundary)

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
print("SAVED %s" % out_path)
print("PROBE_DONE")
