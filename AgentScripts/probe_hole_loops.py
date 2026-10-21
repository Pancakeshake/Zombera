import bpy, bmesh
from mathutils import Vector
o = bpy.data.objects["pants_09"]
bm = bmesh.new(); bm.from_mesh(o.data)
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
# group boundary edges into loops
adj = {}
for e in boundary:
    for v in e.verts:
        adj.setdefault(v, set()).add(e)
seen = set()
loops = []
for e in boundary:
    if e in seen:
        continue
    stack = [e]; seen.add(e); comp = [e]
    while stack:
        cur = stack.pop()
        for v in cur.verts:
            for nb in adj[v]:
                if nb not in seen:
                    seen.add(nb); comp.append(nb); stack.append(nb)
    verts = {v for e in comp for v in e.verts}
    centre = sum((v.co for v in verts), Vector((0,0,0))) / len(verts)
    loops.append((len(comp), len(verts), centre))
loops.sort(key=lambda t: -t[0])
print("pants_09 boundary loops:", len(loops))
for edges, verts, c in loops:
    print("  %3d edges %3d verts  centre (%+.3f, %+.3f, %+.3f)" % (edges, verts, c.x, c.y, c.z))
# length of the rim edges, to see if they are long enough to need refining
lens = sorted(e.calc_length() for e in boundary)
print("rim edge length: min %.4f  median %.4f  max %.4f" % (lens[0], lens[len(lens)//2], lens[-1]))
bm.free()
print("PROBE_DONE")
