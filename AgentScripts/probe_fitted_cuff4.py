import bpy
from mathutils import Vector
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\clothes-fit\keep-probe\rebuild-fitted4.blend")
rig = bpy.data.objects.get("Hips")
for obj in [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith("Swat Armour_M")]:
    m = obj.matrix_world
    pts = [m @ v.co for v in obj.data.vertices]
    polys = [list(p.vertices) for p in obj.data.polygons]
    use = {}
    for f in polys:
        for k in range(len(f)):
            a, b = f[k], f[(k + 1) % len(f)]
            use[(min(a, b), max(a, b))] = use.get((min(a, b), max(a, b)), 0) + 1
    adj = {}
    for (a, b), n in use.items():
        if n == 1:
            adj.setdefault(a, []).append(b); adj.setdefault(b, []).append(a)
    seen, loops = set(), []
    for s in list(adj):
        if s in seen: continue
        loop, cur, prev = [], s, None
        while cur is not None and cur not in seen:
            seen.add(cur); loop.append(cur)
            nxt = [n for n in adj[cur] if n != prev]
            prev, cur = cur, (nxt[0] if nxt else None)
        loops.append(loop)
    print("OBJ %s verts=%d loops=%d" % (obj.name, len(pts), len(loops)))
    for side in ("Left", "Right"):
        wrist = rig.matrix_world @ rig.data.bones[side + "Hand"].head_local
        elbow = rig.matrix_world @ rig.data.bones[side + "ForeArm"].head_local
        best = None
        for loop in loops:
            c = sum((pts[v] for v in loop), Vector()) / len(loop)
            d = (c - wrist).length
            if best is None or d < best[0]:
                best = (d, c, sum((pts[v] - c).length for v in loop) / len(loop), len(loop))
        print("  %s cuff->wrist %.4f m  cuff->elbow %.4f m  r %.4f  ring %d"
              % (side, best[0], (best[1] - elbow).length, best[2], best[3]))
