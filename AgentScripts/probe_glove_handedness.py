r"""Are the two glove shells a MIRROR pair or two copies of the same hand?

  blender -b <file.blend> --python AgentScripts\probe_glove_handedness.py -- --object "Swat Gloves"

Three distances decide it:
  copy    - shell B translated onto shell A. ~0 means the pair is two copies of ONE hand, so any rigid
            placement puts one of them on the wrong hand.
  mirror  - shell B mirrored about the plane half way between the two centroids. ~0 means a proper pair.
  both    - if copy and mirror are both large, the two shells are unrelated shapes.

Prints `HAND|` lines.
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves")


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
ob = bpy.data.objects.get(NAME)
if ob is None:
    raise SystemExit("no %r" % NAME)
ob.hide_set(False)
ob.hide_viewport = False
bpy.context.view_layer.update()

dg = bpy.context.evaluated_depsgraph_get()
ev = ob.evaluated_get(dg)
me = ev.to_mesh()
mw = ev.matrix_world
pts = [mw @ v.co for v in me.vertices]
ev.to_mesh_clear()

bm = bmesh.new()
bm.from_mesh(ob.data)
bm.verts.ensure_lookup_table()
seen, comps = set(), []
for v in bm.verts:
    if v.index in seen:
        continue
    stack, comp = [v], []
    seen.add(v.index)
    while stack:
        cur = stack.pop()
        comp.append(cur.index)
        for e in cur.link_edges:
            nxt = e.other_vert(cur)
            if nxt.index not in seen:
                seen.add(nxt.index)
                stack.append(nxt)
    comps.append(comp)
bm.free()
comps.sort(key=len, reverse=True)
if len(comps) < 2:
    raise SystemExit("only %d shell(s)" % len(comps))

A = [pts[i] for i in comps[0]]
B = [pts[i] for i in comps[1]]
ca = sum(A, Vector()) / len(A)
cb = sum(B, Vector()) / len(B)
plane_x = (ca.x + cb.x) * 0.5
print("HAND|%s|shells=%d|A=%d verts B=%d verts|centroids A=(%.3f,%.3f,%.3f) B=(%.3f,%.3f,%.3f)"
      % (ob.name, len(comps), len(A), len(B), ca.x, ca.y, ca.z, cb.x, cb.y, cb.z))


def median_nn(source, target):
    """Median nearest-neighbour distance, source -> target. Small means the shapes coincide."""
    ds = []
    step = max(1, len(source) // 300)
    for p in source[::step]:
        ds.append(min((p - q).length for q in target))
    ds.sort()
    return ds[len(ds) // 2], ds[-1]


shift = cb - ca
copy_d, copy_max = median_nn([p - shift for p in A], B)
mirror_d, mirror_max = median_nn([Vector((2.0 * plane_x - p.x, p.y, p.z)) for p in A], B)
print("HAND|%s|copy median=%.4f max=%.4f m | mirror about x=%.3f median=%.4f max=%.4f m"
      % (ob.name, copy_d, copy_max, plane_x, mirror_d, mirror_max))
verdict = "MIRROR PAIR" if mirror_d < copy_d else "SAME HAND (two copies)"
print("HAND|%s|verdict=%s" % (ob.name, verdict))
print("HAND_END")
