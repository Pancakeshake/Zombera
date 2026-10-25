"""Topology report for the rebuilt glove: what the mesh actually is before deciding how to retopo it.

  blender -b clothes-fit\gloves\perfect-glove.blend --python AgentScripts\probe_glove_topology.py
"""
import bmesh
import bpy

bpy.context.view_layer.update()

for ob in sorted((o for o in bpy.data.objects if o.type == "MESH" and "glove" in o.name.lower()),
                 key=lambda o: o.name):
    me = ob.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    tris = sum(1 for f in bm.faces if len(f.verts) == 3)
    quads = sum(1 for f in bm.faces if len(f.verts) == 4)
    ngons = sum(1 for f in bm.faces if len(f.verts) > 4)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    nonmanifold = sum(1 for e in bm.edges if len(e.link_faces) > 2)
    loose = sum(1 for v in bm.verts if not v.link_faces)

    # connected shells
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
    comps.sort(key=len, reverse=True)

    # valence histogram is the quickest read on whether this is a hand-me-down grid or a remesh
    val = {}
    for v in bm.verts:
        n = len(v.link_edges)
        val[n] = val.get(n, 0) + 1

    print("TOPO|%s|verts=%d|faces=%d|tris=%d|quads=%d|ngons=%d|boundary=%d|nonmanifold=%d|loose=%d|islands=%d"
          % (ob.name, len(bm.verts), len(bm.faces), tris, quads, ngons, boundary, nonmanifold, loose, len(comps)))
    print("TOPO|%s|valence=%s" % (ob.name, ", ".join("%d:%d" % kv for kv in sorted(val.items()))))
    print("TOPO|%s|uv_layers=%s|materials=%s|modifiers=%s|parent=%s"
          % (ob.name, [uv.name for uv in me.uv_layers], [m.name if m else None for m in me.materials],
             [(m.name, m.type) for m in ob.modifiers], ob.parent.name if ob.parent else "-"))
    for i, comp in enumerate(comps[:6]):
        pts = [bm.verts[j].co for j in comp]
        lo = (min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts))
        hi = (max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts))
        print("TOPO|%s|island%d|verts=%d|bbox=(%.3f,%.3f,%.3f)..(%.3f,%.3f,%.3f)"
              % (ob.name, i, len(comp), lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]))
    bm.free()

print("TOPO_END")
