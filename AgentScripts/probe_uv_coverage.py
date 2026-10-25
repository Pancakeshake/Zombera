"""UV coverage + island count of an object, to tell an overlapping ATLAS from an overlapping TRANSFER.

  blender -b clothes-fit\build74.blend --python AgentScripts\probe_uv_coverage.py -- --object "Swat Gloves_M"
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves_M")


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
ob = bpy.data.objects[NAME]
ob.hide_set(False)
ob.hide_viewport = False
bpy.context.view_layer.update()

uv = ob.data.uv_layers.active
if uv is None:
    raise SystemExit("%s has no UV layer" % NAME)

covered = 0.0
lo = [1e9, 1e9]
hi = [-1e9, -1e9]
for poly in ob.data.polygons:
    uvs = [uv.data[i].uv for i in poly.loop_indices]
    for u in uvs:
        lo[0] = min(lo[0], u.x)
        lo[1] = min(lo[1], u.y)
        hi[0] = max(hi[0], u.x)
        hi[1] = max(hi[1], u.y)
    for k in range(1, len(uvs) - 1):
        covered += abs((uvs[k].x - uvs[0].x) * (uvs[k + 1].y - uvs[0].y)
                       - (uvs[k + 1].x - uvs[0].x) * (uvs[k].y - uvs[0].y)) * 0.5

# island count
loops = ob.data.loops
parent = list(range(len(loops)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


for poly in ob.data.polygons:
    idx = list(poly.loop_indices)
    for i in idx[1:]:
        union(idx[0], i)
by_key = {}
for i, loop in enumerate(loops):
    u = uv.data[i].uv
    by_key.setdefault((loop.vertex_index, round(u[0], 6), round(u[1], 6)), []).append(i)
for group in by_key.values():
    for i in group[1:]:
        union(group[0], i)
islands = len({find(i) for i in range(len(loops))})

print("UV|%s|verts=%d faces=%d|islands=%d|coverage=%.1f%%|bounds=x[%.2f..%.2f] y[%.2f..%.2f]"
      % (NAME, len(ob.data.vertices), len(ob.data.polygons), islands, 100.0 * covered,
         lo[0], hi[0], lo[1], hi[1]))
print("UV_END")
