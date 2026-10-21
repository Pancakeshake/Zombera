"""STAGE 1 of the garment pipeline: remesh a dense shirt into a low-poly quad shirt, then unwrap it.

Three things happen here, in this order, because each one constrains the next:

1. REMESH. Quad Remesher cannot do this job on this machine: `bpy.ops.qremesher.remesh()` returns
   RUNNING_MODAL and needs a GUI event loop to finish, so under `blender --background` it never
   completes. QuadriFlow is Blender's own field-aligned quad remesher, runs headless, and takes
   `use_preserve_boundary` -- which keeps the garment's aperture loops (hem, collar, two cuffs)
   instead of welding them shut. A shirt with no boundary loop is a closed solid that no arm, neck
   or body can pass through; that failure has already cost this project a run.

2. UV. QuadriFlow with preserve_attributes drops the source UVs, so the new surface is unwrapped
   from scratch. Overlap is measured, not assumed: overlapping UVs bake one island's texture over
   another's and the result reads as "the bake is broken" rather than "the unwrap is broken".

3. REPORT. Loops, quad ratio, UV islands, UV coverage and overlap all print as numbers, because the
   only honest way to know a remesh is usable is to measure it.

Nothing is written over an existing asset: the result lands in its own directory with its own JSON.

Usage:
    blender --background --factory-startup --python shirt_stage1_remesh.py --
        --src <source.blend> --out <dir> --target 2000
        [--obj Mesh_0] [--name Shirt_Lo] [--symmetry] [--sharp]
        [--uv-angle 66] [--uv-margin 0.02] [--no-uv]
"""
import argparse
import json
import math
import os
import sys
import time

import bmesh
import bpy
import numpy as np

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_stage1_remesh")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--target", type=int, default=2000)
p.add_argument("--obj", default=None)
p.add_argument("--name", default="Shirt_Lo")
p.add_argument("--symmetry", action="store_true")
p.add_argument("--sharp", action="store_true")
p.add_argument("--seed", type=int, default=0)
p.add_argument("--uv-angle", type=float, default=66.0, dest="uv_angle")
p.add_argument("--uv-margin", type=float, default=0.02, dest="uv_margin")
p.add_argument("--no-uv", action="store_true", dest="no_uv")
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)
report = {"src": opts.src, "target": opts.target}


def say(text):
    print(text, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.src)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
if not meshes:
    raise SystemExit("no mesh in %s" % opts.src)
src = bpy.data.objects[opts.obj] if opts.obj else max(meshes, key=lambda o: len(o.data.polygons))
say("S1 source=%s verts=%d polys=%d" % (src.name, len(src.data.vertices), len(src.data.polygons)))


def boundary_loops(ob, tag, limit=8):
    """Census the boundary loops. A wearable garment needs exactly 4 large ones and no closed shell."""
    me = ob.data
    mw = ob.matrix_world
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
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
    loops.sort(key=len, reverse=True)

    rows = []
    say("S1 %s boundary_edges=%d boundary_loops=%d" % (tag, len(boundary), len(loops)))
    for i, comp in enumerate(loops[:limit]):
        vs = sorted({v.index for e in comp for v in e.verts})
        P = np.array([[*(mw @ bm.verts[j].co)] for j in vs], dtype=float)
        c = P.mean(axis=0)
        d = P - c
        w, vecs = np.linalg.eigh(d.T @ d / max(1, len(P)))
        nrm = vecs[:, 0]
        rad = float(np.linalg.norm(d, axis=1).mean())
        rows.append({"edges": len(comp), "centre": [round(float(x), 4) for x in c],
                     "radius": round(rad, 4), "normal": [round(float(x), 4) for x in nrm]})
        say("S1   loop[%d] edges=%-4d centre=(%+.3f, %+.3f, %+.3f) radius=%.3f normal=(%+.3f, %+.3f, %+.3f)"
            % (i, len(comp), c[0], c[1], c[2], rad, nrm[0], nrm[1], nrm[2]))
    bm.free()
    return rows


report["before"] = boundary_loops(src, "BEFORE")

# ---------------------------------------------------------------- 1. REMESH --
bpy.ops.object.select_all(action="DESELECT")
src.select_set(True)
bpy.context.view_layer.objects.active = src
bpy.ops.object.mode_set(mode="OBJECT")

t0 = time.time()
err = None
try:
    bpy.ops.object.quadriflow_remesh(
        use_mesh_symmetry=opts.symmetry,
        use_preserve_sharp=opts.sharp,
        use_preserve_boundary=True,
        preserve_attributes=False,
        smooth_normals=True,
        mode="FACES",
        target_faces=opts.target,
        seed=opts.seed,
    )
except Exception as exc:  # noqa: BLE001
    err = "%s: %s" % (type(exc).__name__, exc)
    say("S1 QUADRIFLOW FAILED %s" % err)

elapsed = time.time() - t0
ob = bpy.context.view_layer.objects.active
me = ob.data
quads = sum(1 for f in me.polygons if len(f.vertices) == 4)
tris = sum(1 for f in me.polygons if len(f.vertices) == 3)
ngons = sum(1 for f in me.polygons if len(f.vertices) > 4)
say("S1 QUADRIFLOW %.1fs -> verts=%d faces=%d quads=%d(%.1f%%) tris=%d ngons=%d err=%s"
    % (elapsed, len(me.vertices), len(me.polygons), quads,
       100.0 * quads / max(1, len(me.polygons)), tris, ngons, err))

ob.name = opts.name
ob.data.name = opts.name
report["elapsed_s"] = round(elapsed, 2)
report["error"] = err
report["result_faces"] = len(me.polygons)
report["result_verts"] = len(me.vertices)
report["quad_pct"] = round(100.0 * quads / max(1, len(me.polygons)), 2)
report["materials"] = [s.material.name if s.material else None for s in ob.material_slots]

# ------------------------------------------------------------------- 2. UV --
uv_info = {}
if not opts.no_uv:
    while ob.data.uv_layers:
        ob.data.uv_layers.remove(ob.data.uv_layers[0])
    ob.data.uv_layers.new(name="UVMap")

    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    uv_err = None
    t1 = time.time()
    try:
        bpy.ops.uv.smart_project(angle_limit=math.radians(opts.uv_angle),
                                 island_margin=opts.uv_margin,
                                 area_weight=0.0, correct_aspect=True,
                                 scale_to_bounds=False)
    except Exception as exc:  # noqa: BLE001
        uv_err = "%s: %s" % (type(exc).__name__, exc)
    if uv_err is None:
        try:
            bpy.ops.uv.average_islands_scale()
            bpy.ops.uv.pack_islands(margin=0.006)
        except Exception as exc:  # noqa: BLE001
            uv_err = "pack: %s: %s" % (type(exc).__name__, exc)
    bpy.ops.object.mode_set(mode="OBJECT")
    uv_elapsed = time.time() - t1

    # --- measure the unwrap: islands, coverage, overlap ----------------------
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    uvl = bm.loops.layers.uv.active

    # islands: union faces that share an edge whose UVs agree on both loops
    parent = list(range(len(bm.faces)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for e in bm.edges:
        lf = e.link_faces
        if len(lf) != 2:
            continue
        f0, f1 = lf
        l0 = next((l for l in f0.loops if l.edge is e), None)
        l1 = next((l for l in f1.loops if l.edge is e), None)
        if l0 is None or l1 is None:
            continue
        uv0 = {l.vert.index: l[uvl].uv.copy() for l in f0.loops if l.edge is e or True}
        uv1 = {l.vert.index: l[uvl].uv.copy() for l in f1.loops if l.edge is e or True}
        shared = set(uv0) & set(uv1)
        if shared and all((uv0[i] - uv1[i]).length < 1e-5 for i in shared):
            union(f0.index, f1.index)
    islands = len({find(i) for i in range(len(bm.faces))})

    # overlap: rasterise UV triangles, count cells claimed more than once
    GRID = 512
    grid = np.zeros((GRID, GRID), dtype=np.int16)
    total_uv_area = 0.0
    for f in bm.faces:
        pts = np.array([[l[uvl].uv.x, l[uvl].uv.y] for l in f.loops], dtype=float)
        total_uv_area += 0.5 * abs(np.dot(pts[:, 0], np.roll(pts[:, 1], -1))
                                   - np.dot(pts[:, 1], np.roll(pts[:, 0], -1)))
        lo = np.clip((pts.min(axis=0) * GRID).astype(int), 0, GRID - 1)
        hi = np.clip((pts.max(axis=0) * GRID).astype(int), 0, GRID - 1)
        for gy in range(lo[1], hi[1] + 1):
            for gx in range(lo[0], hi[0] + 1):
                px, py = (gx + 0.5) / GRID, (gy + 0.5) / GRID
                inside = False
                n = len(pts)
                for i in range(n):
                    x0, y0 = pts[i]
                    x1, y1 = pts[(i + 1) % n]
                    if (y0 > py) != (y1 > py):
                        if px < (x1 - x0) * (py - y0) / (y1 - y0) + x0:
                            inside = not inside
                if inside:
                    grid[gy, gx] += 1
    claimed = int((grid > 0).sum())
    overlapped = int((grid > 1).sum())
    uvs = np.array([[l[uvl].uv.x, l[uvl].uv.y] for f in bm.faces for l in f.loops], dtype=float)

    # texel density: UV area per unit of 3D surface area (in "px per metre" at 1024)
    tri_area = 0.0
    for f in bm.faces:
        vs = [ob.matrix_world @ v.co for v in f.verts]
        for i in range(1, len(vs) - 1):
            tri_area += (vs[i] - vs[0]).cross(vs[i + 1] - vs[0]).length / 2.0
    density = 1024.0 * math.sqrt(total_uv_area / tri_area) if tri_area > 0 else 0.0
    bm.free()

    uv_info = {
        "islands": islands,
        "uv_area": round(float(total_uv_area), 5),
        "u_range": [round(float(uvs[:, 0].min()), 4), round(float(uvs[:, 0].max()), 4)],
        "v_range": [round(float(uvs[:, 1].min()), 4), round(float(uvs[:, 1].max()), 4)],
        "cells_claimed": claimed,
        "cells_overlapped": overlapped,
        "overlap_pct": round(100.0 * overlapped / max(1, claimed), 3),
        "texel_density_px_per_m_at_1024": round(density, 1),
        "surface_area_m2": round(tri_area, 4),
        "elapsed_s": round(uv_elapsed, 2),
        "error": uv_err,
    }
    say("S1 UV %.1fs islands=%d uv_area=%.4f u=[%.3f..%.3f] v=[%.3f..%.3f]"
        % (uv_elapsed, islands, total_uv_area, uvs[:, 0].min(), uvs[:, 0].max(),
           uvs[:, 1].min(), uvs[:, 1].max()))
    say("S1 UV overlap: claimed=%d overlapped=%d (%.2f%%)  texel_density=%.1f px/m @1024  err=%s"
        % (claimed, overlapped, 100.0 * overlapped / max(1, claimed), density, uv_err))
else:
    say("S1 UV skipped (--no-uv)")

report["after"] = boundary_loops(ob, "AFTER")
report["uv"] = uv_info

out_blend = os.path.join(opts.out, "%s.blend" % opts.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
report["out"] = out_blend
with open(os.path.join(opts.out, "stage1-remesh.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)

say("S1 RESULT faces=%d quads=%.1f%% loops=%s uv_islands=%s uv_overlap=%.2f%% saved=%s"
    % (len(me.polygons), report["quad_pct"], [r["edges"] for r in report["after"]],
       uv_info.get("islands"), uv_info.get("overlap_pct", 0.0), out_blend))
print("DONE_STAGE1")
