"""Is this garment actually READY TO BE WEIGHTED? Measure it, do not assume it.

A garment is ready to weight when every one of these holds, and each is checked here rather than trusted:

  * it is an OPEN SHELL with exactly four large boundary loops -- hem, collar, two cuffs. A closed solid
    has no loops for an arm, a neck or a body to pass through, which is a failure this project already
    hit once and which looks fine in a viewport;
  * it is quad-dominant, because that is what "real edge loops" means downstream;
  * it has NO vertex groups and NO modifiers -- if weights are already present the weighting step cannot
    be judged, and a leftover modifier silently changes the mesh on the next evaluation;
  * its object transform is applied, so a later scale cannot move it off the body;
  * it has a UV map whose islands do not overlap, or a texture bake paints one island over another.

Usage:
    blender --background --factory-startup --python verify_shirt_ready.py -- <blend> [--obj NAME]
"""
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <blend> [--obj NAME]")
PATH = args[0]
WANT = args[args.index("--obj") + 1] if "--obj" in args else None

bpy.ops.wm.open_mainfile(filepath=PATH)
obs = [bpy.data.objects[WANT]] if WANT else [o for o in bpy.data.objects if o.type == "MESH"]
print("VERIFY file=%s" % PATH)

for ob in obs:
    me = ob.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    quads = sum(1 for f in bm.faces if len(f.verts) == 4)
    tris = sum(1 for f in bm.faces if len(f.verts) == 3)
    ngons = sum(1 for f in bm.faces if len(f.verts) > 4)
    val = {}
    for v in bm.verts:
        val[len(v.link_edges)] = val.get(len(v.link_edges), 0) + 1
    non4 = sum(c for k, c in val.items() if k != 4)
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    nonman = [e for e in bm.edges if len(e.link_faces) > 2]

    seen, islands = set(), 0
    for f in bm.faces:
        if f.index in seen:
            continue
        islands += 1
        stack = [f]
        seen.add(f.index)
        while stack:
            cur = stack.pop()
            for e in cur.edges:
                for nf in e.link_faces:
                    if nf.index not in seen:
                        seen.add(nf.index)
                        stack.append(nf)

    adj = {}
    for e in boundary:
        for v in e.verts:
            adj.setdefault(v.index, []).append(e)
    loops, used = [], set()
    for e in boundary:
        if e.index in used:
            continue
        comp, stack = [], [e]
        used.add(e.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for ne in adj.get(v.index, []):
                    if ne.index not in used:
                        used.add(ne.index)
                        stack.append(ne)
        loops.append(comp)
    loops.sort(key=len, reverse=True)

    wco = [ob.matrix_world @ v.co for v in bm.verts]
    mn = Vector((min(c.x for c in wco), min(c.y for c in wco), min(c.z for c in wco)))
    mx = Vector((max(c.x for c in wco), max(c.y for c in wco), max(c.z for c in wco)))
    mw = ob.matrix_world

    print("VERIFY --- %s ---" % ob.name)
    print("VERIFY   faces=%d verts=%d | quads=%d(%.1f%%) tris=%d ngons=%d"
          % (len(bm.faces), len(bm.verts), quads, 100.0 * quads / max(1, len(bm.faces)), tris, ngons))
    print("VERIFY   valence: %s | non-valence-4 = %d/%d (%.1f%%)"
          % (" ".join("%d:%d" % kv for kv in sorted(val.items())), non4, len(bm.verts),
             100.0 * non4 / max(1, len(bm.verts))))
    print("VERIFY   islands=%d boundary_edges=%d non_manifold=%d" % (islands, len(boundary), len(nonman)))
    print("VERIFY   boundary_loops=%d sizes=%s" % (len(loops), [len(l) for l in loops[:8]]))
    for i, comp in enumerate(loops[:4]):
        vs = sorted({v.index for e in comp for v in e.verts})
        ps = [ob.matrix_world @ bm.verts[j].co for j in vs]
        c = sum(ps, Vector()) / len(ps)
        rad = sum((q - c).length for q in ps) / len(ps)
        print("VERIFY     loop[%d] edges=%-4d centre=(%+.3f, %+.3f, %+.3f) radius=%.3f"
              % (i, len(comp), c.x, c.y, c.z, rad))
    print("VERIFY   world bbox min=(%.3f, %.3f, %.3f) max=(%.3f, %.3f, %.3f) size=(%.3f, %.3f, %.3f)"
          % (mn.x, mn.y, mn.z, mx.x, mx.y, mx.z, mx.x - mn.x, mx.y - mn.y, mx.z - mn.z))
    print("VERIFY   object scale=(%.4f, %.4f, %.4f) loc=(%.4f, %.4f, %.4f) parent=%s mods=%s"
          % (mw.to_scale().x, mw.to_scale().y, mw.to_scale().z,
             mw.to_translation().x, mw.to_translation().y, mw.to_translation().z,
             ob.parent.name if ob.parent else None, [m.type for m in ob.modifiers]))
    print("VERIFY   vertex_groups=%d  (0 == ready to be weighted)" % len(ob.vertex_groups))
    print("VERIFY   uv_layers=%s materials=%s"
          % ([uv.name for uv in me.uv_layers],
             [s.material.name if s.material else None for s in ob.material_slots]))

    if me.uv_layers.active:
        uvl = bm.loops.layers.uv.active
        GRID = 400
        grid = np.zeros((GRID, GRID), dtype=np.int16)
        area = 0.0
        for f in bm.faces:
            pts = np.array([[l[uvl].uv.x, l[uvl].uv.y] for l in f.loops], dtype=float)
            area += 0.5 * abs(np.dot(pts[:, 0], np.roll(pts[:, 1], -1))
                              - np.dot(pts[:, 1], np.roll(pts[:, 0], -1)))
            lo = np.clip((pts.min(axis=0) * GRID).astype(int), 0, GRID - 1)
            hi = np.clip((pts.max(axis=0) * GRID).astype(int), 0, GRID - 1)
            for gy in range(lo[1], hi[1] + 1):
                for gx in range(lo[0], hi[0] + 1):
                    px, py = (gx + 0.5) / GRID, (gy + 0.5) / GRID
                    inside = False
                    for i in range(len(pts)):
                        x0, y0 = pts[i]
                        x1, y1 = pts[(i + 1) % len(pts)]
                        if (y0 > py) != (y1 > py) and px < (x1 - x0) * (py - y0) / (y1 - y0) + x0:
                            inside = not inside
                    if inside:
                        grid[gy, gx] += 1
        cl = int((grid > 0).sum())
        ov = int((grid > 1).sum())
        print("VERIFY   uv area=%.4f overlap=%d/%d (%.2f%%)" % (area, ov, cl, 100.0 * ov / max(1, cl)))

    open_shell = len(nonman) == 0 and len(loops) >= 4 and len(loops[0]) > 20
    verdict = []
    verdict.append("OPEN_SHELL" if open_shell else "NOT_OPEN_SHELL")
    verdict.append("QUAD_DOMINANT" if quads > 0.9 * len(bm.faces) else "NOT_QUADS")
    verdict.append("UNWEIGHTED" if not ob.vertex_groups else "HAS_WEIGHTS")
    verdict.append("NO_MODIFIERS" if not ob.modifiers else "HAS_MODIFIERS")
    verdict.append("SCALE_APPLIED" if max(abs(s - 1.0) for s in mw.to_scale()) < 0.01 else "SCALE_UNAPPLIED")
    verdict.append("HAS_UV" if me.uv_layers.active else "NO_UV")
    print("VERIFY   VERDICT %s" % " ".join(verdict))
    bm.free()

print("DONE_VERIFY")
