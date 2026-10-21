"""Measure a skinned body mesh's topology to judge whether a garment shell can be cut FROM it.

A garment built from the body's own faces inherits the body's edge loops (neck, arm holes, hem)
and its vertex weights *exactly* -- which is the only way to get "arms in the loops, neck in the
loops, body in the bottom loop" without an automatic remesher guessing. This script reports the
numbers that decide whether that is possible: quad ratio, loose parts, boundary / non-manifold
edges, where the body's natural horizontal ring loops sit, and which vertex groups own which verts.

Usage:
    blender --background --factory-startup --python probe_body_topology.py -- <file.blend>
        [--obj UMA_Human_Male] [--bands 60] [--group-report 0.0]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--obj NAME] [--bands N]")


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


PATH = args[0]
OBJ = opt("--obj", "UMA_Human_Male")
BANDS = int(opt("--bands", "60"))

bpy.ops.wm.open_mainfile(filepath=PATH)

ob = bpy.data.objects.get(OBJ)
if ob is None or ob.type != "MESH":
    found = [o.name for o in bpy.data.objects if o.type == "MESH"]
    raise SystemExit("no mesh object %r. meshes present: %s" % (OBJ, found))

me = ob.data
mw = ob.matrix_world
print("BODY file=%s obj=%s" % (PATH, ob.name))
print("BODY obj.matrix_world scale=%s loc=%s" % (tuple(round(v, 4) for v in ob.matrix_world.to_scale()),
                                                 tuple(round(v, 4) for v in ob.matrix_world.to_translation())))

tris = sum(len(p.vertices) - 2 for p in me.polygons)
quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
tri_f = sum(1 for p in me.polygons if len(p.vertices) == 3)
ngons = sum(1 for p in me.polygons if len(p.vertices) > 4)
print("BODY verts=%d edges=%d faces=%d tris=%d | quads=%d(%.0f%%) tris=%d(%.0f%%) ngons=%d"
      % (len(me.vertices), len(me.edges), len(me.polygons), tris,
         quads, 100.0 * quads / max(1, len(me.polygons)),
         tri_f, 100.0 * tri_f / max(1, len(me.polygons)), ngons))
print("BODY uv_layers=%s materials=%s vgroups=%d"
      % ([uv.name for uv in me.uv_layers],
         [s.material.name if s.material else None for s in ob.material_slots],
         len(ob.vertex_groups)))

# ---- world-space bounds -----------------------------------------------------
wco = [mw @ v.co for v in me.vertices]
mn = Vector((min(c.x for c in wco), min(c.y for c in wco), min(c.z for c in wco)))
mx = Vector((max(c.x for c in wco), max(c.y for c in wco), max(c.z for c in wco)))
print("BODY world bbox min=(%.3f, %.3f, %.3f) max=(%.3f, %.3f, %.3f) size=(%.3f, %.3f, %.3f)"
      % (mn.x, mn.y, mn.z, mx.x, mx.y, mx.z, mx.x - mn.x, mx.y - mn.y, mx.z - mn.z))

# ---- topology census --------------------------------------------------------
bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()

boundary = [e for e in bm.edges if len(e.link_faces) == 1]
nonman = [e for e in bm.edges if len(e.link_faces) > 2]
wire = [e for e in bm.edges if len(e.link_faces) == 0]
print("BODY boundary_edges=%d non_manifold_edges=%d wire_edges=%d" % (len(boundary), len(nonman), len(wire)))

# loose parts (islands) by face connectivity
seen = set()
islands = []
for f in bm.faces:
    if f.index in seen:
        continue
    stack = [f]
    seen.add(f.index)
    comp = []
    while stack:
        cur = stack.pop()
        comp.append(cur)
        for e in cur.edges:
            for nf in e.link_faces:
                if nf.index not in seen:
                    seen.add(nf.index)
                    stack.append(nf)
    islands.append(comp)
islands.sort(key=len, reverse=True)
print("BODY islands=%d  sizes(top8)=%s" % (len(islands), [len(i) for i in islands[:8]]))
for i, comp in enumerate(islands[:8]):
    vs = {v for f in comp for v in f.verts}
    zs = [(mw @ v.co).z for v in vs]
    xs = [(mw @ v.co).x for v in vs]
    print("BODY   island[%d] faces=%-5d verts=%-5d z=[%.3f..%.3f] x=[%.3f..%.3f]"
          % (i, len(comp), len(vs), min(zs), max(zs), min(xs), max(xs)))

# ---- horizontal ring census: where are the body's natural loops? ------------
# A ring loop around the torso is a cycle of edges that are ~horizontal. Bucketing horizontal
# edges by height shows the rings directly, because one ring contributes N edges at one z.
HZ_TOL = 0.004
rings = {}
for e in bm.edges:
    a = mw @ e.verts[0].co
    b = mw @ e.verts[1].co
    if abs(a.z - b.z) > HZ_TOL:
        continue
    if (a - b).length < 0.004:
        continue
    key = round(((a.z + b.z) * 0.5) / 0.01) * 0.01
    rings.setdefault(key, []).append(((a + b) * 0.5))

buckets = sorted(rings.items(), key=lambda kv: -len(kv[1]))[:BANDS]
print("BODY --- horizontal edge rings (top %d by edge count) ---" % BANDS)
for z, pts in sorted(buckets, key=lambda kv: kv[0]):
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    # a torso ring spans both sides of x=0; a limb ring does not
    span = "torso-spanning" if (min(xs) < -0.02 and max(xs) > 0.02) else "one-sided"
    print("BODY   z=%.3f  hedges=%-4d x=[%+.3f..%+.3f] y=[%+.3f..%+.3f]  %s"
          % (z, len(pts), min(xs), max(xs), min(ys), max(ys), span))

# ---- vertex groups: which bones own the torso? ------------------------------
gi = {g.index: g.name for g in ob.vertex_groups}
dominant = {}
for v in me.vertices:
    if not v.groups:
        continue
    best = max(v.groups, key=lambda g: g.weight)
    if best.weight <= 0.0:
        continue
    dominant[gi[best.group]] = dominant.get(gi[best.group], 0) + 1
print("BODY --- dominant vertex groups (top 24 by vert count) ---")
for name, n in sorted(dominant.items(), key=lambda kv: -kv[1])[:24]:
    print("BODY   %-28s verts=%d" % (name, n))
print("BODY dominant_group_count=%d  verts_with_no_group=%d"
      % (len(dominant), sum(1 for v in me.vertices if not v.groups)))

print("DONE_BODY")
