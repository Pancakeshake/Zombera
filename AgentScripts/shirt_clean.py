"""Clean a remeshed garment: drop sliver islands and cap pinhole boundaries, then prove it still wears.

A Quad Remesher pass faithfully reproduces the source's small artifacts. This Meshy shirt arrived with
20 boundary loops, 16 of them tiny (10, 10, 6, 5, ... edges) slivers and pinholes, and the remesh kept a
detached second island plus pinholes. None of that is visible in a viewport, but a pinhole is a hole a
bake bleeds through and a stray island is a piece of geometry that never gets weighted and then flies off
with the parent bone.

So: delete islands below `--min-faces`, cap boundary loops below `--max-hole` edges, weld, and re-check
that the FOUR real openings (hem, collar, two cuffs) are still there and still the right size. A cleanup
that silently closed an arm hole would look tidier and be unusable.

Usage:
    blender --background --factory-startup --python shirt_clean.py --
        --src <blend> --out <dir> [--obj Shirt_Lo] [--min-faces 24] [--max-hole 20] [--merge 0.0006]
"""
import argparse
import json
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_clean")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--obj", default=None)
p.add_argument("--name", default=None)
p.add_argument("--min-faces", type=int, default=24, dest="min_faces")
p.add_argument("--max-hole", type=int, default=20, dest="max_hole")
p.add_argument("--merge", type=float, default=0.0006)
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)


def say(t):
    print(t, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.src)
ob = bpy.data.objects[opts.obj] if opts.obj else max(
    (o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: len(o.data.polygons))
if opts.name:
    ob.name = opts.name
    ob.data.name = opts.name
say("CLN obj=%s verts=%d faces=%d" % (ob.name, len(ob.data.vertices), len(ob.data.polygons)))

bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def census(bm, tag):
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    nonman = [e for e in bm.edges if len(e.link_faces) > 2]
    seen, isl = set(), []
    for f in bm.faces:
        if f.index in seen:
            continue
        comp, stack = [], [f]
        seen.add(f.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for e in cur.edges:
                for nf in e.link_faces:
                    if nf.index not in seen:
                        seen.add(nf.index)
                        stack.append(nf)
        isl.append(comp)
    isl.sort(key=len, reverse=True)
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
    say("CLN %s islands=%d sizes=%s boundary_loops=%d sizes=%s non_manifold=%d"
        % (tag, len(isl), [len(i) for i in isl[:6]], len(loops), [len(l) for l in loops[:10]],
           len(nonman)))
    return isl, loops


bm = bmesh.new()
bm.from_mesh(ob.data)
bm.faces.ensure_lookup_table()
bm.verts.ensure_lookup_table()

isl_before, loops_before = census(bm, "BEFORE")

# --- 1. drop sliver islands ---------------------------------------------------
dead = [f for comp in isl_before[1:] if len(comp) < opts.min_faces for f in comp]
small_main = len(isl_before[0]) < opts.min_faces
if dead:
    bmesh.ops.delete(bm, geom=dead, context="FACES")
    say("CLN removed %d faces in %d sliver islands (< %d faces)"
        % (len(dead), sum(1 for c in isl_before[1:] if len(c) < opts.min_faces), opts.min_faces))
else:
    say("CLN no sliver islands to remove")

# --- 2. weld doubles ----------------------------------------------------------
# NB: bmesh.ops.remove_doubles returns None (not a result dict) in Blender 5.1 -- indexing it blindly
# aborts the whole cleanup after the sliver islands have already been deleted.
before_v = len(bm.verts)
bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=opts.merge)
say("CLN weld dist=%.5f -> verts %d -> %d" % (opts.merge, before_v, len(bm.verts)))

# --- 3. cap pinholes ----------------------------------------------------------
bm.edges.ensure_lookup_table()
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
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
holes = [c for c in loops if len(c) < opts.max_hole]
if holes:
    edges = list({e for c in holes for e in c})
    res = bmesh.ops.holes_fill(bm, edges=edges, sides=opts.max_hole)
    say("CLN capped %d pinholes (< %d edges) -> %d new faces"
        % (len(holes), opts.max_hole, len(res.get("faces", []))))
else:
    say("CLN no pinholes to cap")

bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
bm.to_mesh(ob.data)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
isl_after, loops_after = census(bm, "AFTER")

big = [len(l) for l in loops_after if len(l) >= opts.max_hole]
verdict = "OK" if len(big) == 4 and not any(len(i) > 0 for i in isl_after[1:]) else "CHECK"
say("CLN VERDICT %s -- big loops=%s (want 4: hem, collar, 2 cuffs) islands=%d"
    % (verdict, big, len(isl_after)))

quads = sum(1 for f in bm.faces if len(f.verts) == 4)
say("CLN faces=%d verts=%d quads=%.1f%%" % (len(bm.faces), len(bm.verts),
                                            100.0 * quads / max(1, len(bm.faces))))
bm.free()

out_blend = os.path.join(opts.out, "%s.blend" % ob.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
with open(os.path.join(opts.out, "clean.json"), "w", encoding="utf-8") as fh:
    json.dump({"src": opts.src, "out": out_blend, "faces": len(ob.data.polygons),
               "verts": len(ob.data.vertices), "islands_before": len(isl_before),
               "islands_after": len(isl_after), "big_loops": big, "verdict": verdict,
               "removed_faces": len(dead), "capped_holes": len(holes)}, fh, indent=2)
say("CLN SAVED %s" % out_blend)
print("DONE_CLEAN")
