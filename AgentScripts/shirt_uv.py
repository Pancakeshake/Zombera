"""UV a garment: seam-guided unwrap with measurement, so a bad unwrap cannot masquerade as a bad bake.

Two failure modes matter for a garment that is about to be texture-baked, and both are silent:
overlapping islands (one island's texture is painted over another's) and terrible texel density (the
fabric ends up blurry next to the body). So this unwraps and then MEASURES: island count, UV area,
rasterised overlap, and texel density in pixels per metre at 1024.

`--method smart` uses Smart UV Project, which is robust and needs no seams. `--method seam` marks the
garment's own horizontal seams (a fraction of the way down the body) plus the aperture boundaries and
runs an angle-based unwrap, which gives a few large islands instead of many small ones -- better for
baking, because every island boundary is a place mip-mapping bleeds background colour in.

Usage:
    blender --background --factory-startup --python shirt_uv.py --
        --src <blend> --out <dir> [--obj Shirt_Lo] [--method smart|seam]
        [--angle 66] [--margin 0.02] [--seam-z 0.5]
"""
import argparse
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_uv")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--obj", default=None)
p.add_argument("--name", default=None)
p.add_argument("--method", default="smart", choices=["smart", "seam"])
p.add_argument("--angle", type=float, default=66.0)
p.add_argument("--margin", type=float, default=0.02)
p.add_argument("--seam-z", type=float, default=0.5, help="fraction of height for a side seam")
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
me = ob.data
say("UV obj=%s verts=%d faces=%d" % (ob.name, len(me.vertices), len(me.polygons)))

bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

while ob.data.uv_layers:
    ob.data.uv_layers.remove(ob.data.uv_layers[0])
ob.data.uv_layers.new(name="UVMap")

if opts.method == "seam":
    zs = [v.co.z for v in ob.data.vertices]
    z0, z1 = min(zs), max(zs)
    zcut = z0 + opts.seam_z * (z1 - z0)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    marked = 0
    for e in bm.edges:
        a, b = e.verts[0].co, e.verts[1].co
        # boundary apertures are seams already; add a horizontal cut around the torso plus vertical
        # side seams, so the body tube opens into front/back rather than one wrapped cylinder
        if len(e.link_faces) == 1:
            e.seam = True
            marked += 1
            continue
        if abs(a.z - zcut) < 0.012 and abs(b.z - zcut) < 0.012:
            e.seam = True
            marked += 1
            continue
        if abs(a.y) < 0.02 and abs(b.y) < 0.02 and (a.x * b.x) < 0:
            e.seam = True
            marked += 1
    bm.to_mesh(ob.data)
    bm.free()
    say("UV marked %d seam edges (zcut=%.3f)" % (marked, zcut))

bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
err = None
try:
    if opts.method == "smart":
        bpy.ops.uv.smart_project(angle_limit=math.radians(opts.angle), island_margin=opts.margin,
                                 area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
    else:
        bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=opts.margin)
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(margin=0.006)
except Exception as exc:  # noqa: BLE001
    err = "%s: %s" % (type(exc).__name__, exc)
bpy.ops.object.mode_set(mode="OBJECT")

bm = bmesh.new()
bm.from_mesh(ob.data)
bm.faces.ensure_lookup_table()
uvl = bm.loops.layers.uv.active
parent = list(range(len(bm.faces)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for e in bm.edges:
    lf = e.link_faces
    if len(lf) != 2:
        continue
    f0, f1 = lf
    uv0 = {l.vert.index: l[uvl].uv.copy() for l in f0.loops}
    uv1 = {l.vert.index: l[uvl].uv.copy() for l in f1.loops}
    sh = set(uv0) & set(uv1)
    if sh and all((uv0[i] - uv1[i]).length < 1e-5 for i in sh):
        ra, rb = find(f0.index), find(f1.index)
        if ra != rb:
            parent[rb] = ra
islands = len({find(i) for i in range(len(bm.faces))})

GRID = 512
grid = np.zeros((GRID, GRID), dtype=np.int16)
uv_area = 0.0
for f in bm.faces:
    pts = np.array([[l[uvl].uv.x, l[uvl].uv.y] for l in f.loops], dtype=float)
    uv_area += 0.5 * abs(np.dot(pts[:, 0], np.roll(pts[:, 1], -1))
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
claimed = int((grid > 0).sum())
over = int((grid > 1).sum())
uvs = np.array([[l[uvl].uv.x, l[uvl].uv.y] for f in bm.faces for l in f.loops], dtype=float)
tri_area = 0.0
for f in bm.faces:
    vs = [v.co for v in f.verts]
    for i in range(1, len(vs) - 1):
        tri_area += (vs[i] - vs[0]).cross(vs[i + 1] - vs[0]).length / 2.0
bm.free()

dens = 1024.0 * math.sqrt(uv_area / tri_area) if tri_area > 0 else 0.0
rep = {"obj": ob.name, "method": opts.method, "islands": islands,
       "uv_area": round(float(uv_area), 5),
       "u_range": [round(float(uvs[:, 0].min()), 4), round(float(uvs[:, 0].max()), 4)],
       "v_range": [round(float(uvs[:, 1].min()), 4), round(float(uvs[:, 1].max()), 4)],
       "overlap_pct": round(100.0 * over / max(1, claimed), 3),
       "texel_density_px_per_m_at_1024": round(dens, 1),
       "surface_area_m2": round(tri_area, 4), "error": err}
say("UV method=%s islands=%d uv_area=%.4f  u=[%.3f..%.3f] v=[%.3f..%.3f]"
    % (opts.method, islands, uv_area, uvs[:, 0].min(), uvs[:, 0].max(),
       uvs[:, 1].min(), uvs[:, 1].max()))
say("UV overlap claimed=%d overlapped=%d (%.2f%%)  texel_density=%.1f px/m @1024  err=%s"
    % (claimed, over, 100.0 * over / max(1, claimed), dens, err))

out_blend = os.path.join(opts.out, "%s_uv.blend" % ob.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
rep["out"] = out_blend
with open(os.path.join(opts.out, "uv.json"), "w", encoding="utf-8") as fh:
    json.dump(rep, fh, indent=2)
say("UV SAVED %s" % out_blend)
print("DONE_UV")
