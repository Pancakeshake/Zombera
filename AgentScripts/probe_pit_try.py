"""DRY-RUN the armpit pass on an already-fitted blend and re-measure it.

The pipeline takes minutes; this takes one Blender load. It calls `pit_conform.conform_pit` on the garment as it
sits in a fitted.blend, then re-runs the same two measurements `probe_armpit_gap.py` reports, so the before/after
is the same instrument twice rather than an argument.

It is a PREDICTION, not the deliverable: the pipeline rebuilds the mesh, re-transfers weights and re-passes its
gates, none of which happens here. What it does answer is "does the pass reach the cloth, and does the cloth end
up closer" before spending a build.

    blender -b <fitted.blend> --python AgentScripts\\probe_pit_try.py -- --pair "Swat Armour_M|UMA_Human_Male"
"""

import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(_HERE), "scripts", "blender"))
import EquipClothesOnUmaBody as eq  # noqa: E402
import pit_conform  # noqa: E402

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

pairs = []
standoff, wedge, levels = 0.012, 115.0, 1
along = (0.02, 0.17)
i = 0
while i < len(tail):
    if tail[i] == "--pair" and i + 1 < len(tail):
        g, b = tail[i + 1].split("|")
        pairs.append((g.strip(), b.strip()))
        i += 2
    elif tail[i] == "--standoff" and i + 1 < len(tail):
        standoff = float(tail[i + 1])
        i += 2
    elif tail[i] == "--wedge" and i + 1 < len(tail):
        wedge = float(tail[i + 1])
        i += 2
    elif tail[i] == "--along" and i + 1 < len(tail):
        along = tuple(float(p) for p in tail[i + 1].split(","))
        i += 2
    elif tail[i] == "--levels" and i + 1 < len(tail):
        levels = int(tail[i + 1])
        i += 2
    else:
        i += 1

if not pairs:
    raise SystemExit("no --pair given")

dg = bpy.context.evaluated_depsgraph_get()
bpy.context.view_layer.update()

ALONG_LO, ALONG_HI = -0.10, 0.30
WEDGE = 115.0
CAP = 2.6


def measure(points, tris, body_pts, body_tris, body_tree, frames, arm_radius, label):
    """The same two views `probe_armpit_gap` uses, on an arbitrary garment mesh."""
    g_tree = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=False)

    def frame_of(p, origin, axis, up, side):
        rel = p - origin
        along_m = rel.dot(axis)
        radial = rel - axis * along_m
        radius = radial.length
        theta = 0.0
        if radius > 1e-9:
            theta = abs(math.degrees(math.atan2(radial.dot(side), radial.dot(up))))
        return along_m, theta, radius

    for side, (origin, axis, up, side_v) in frames.items():
        panel, sleeve = [], []
        for p in points:
            along_m, theta, radius = frame_of(p, origin, axis, up, side_v)
            if not (ALONG_LO <= along_m <= ALONG_HI) or theta < WEDGE or radius > arm_radius * CAP:
                continue
            hit = body_tree.find_nearest(p)
            if hit[0] is None:
                continue
            (sleeve if radius <= arm_radius * 1.35 else panel).append(hit[3])
        crease = {"arm": [], "torso": []}
        for p in body_pts:
            along_m, theta, radius = frame_of(p, origin, axis, up, side_v)
            if not (ALONG_LO <= along_m <= ALONG_HI) or theta < WEDGE or radius > arm_radius * CAP:
                continue
            crease["arm" if radius <= arm_radius * 1.35 else "torso"].append(p)
        for name, values in (("sleeve", sleeve), ("PANEL", panel)):
            if values:
                values.sort()
                print("  %-8s %-6s n=%-4d dist median=%.4f p90=%.4f max=%.4f m"
                      % (label, name, len(values), values[len(values) // 2],
                         values[min(len(values) - 1, int(len(values) * 0.9))], values[-1]), flush=True)
        for name in ("arm", "torso"):
            rows = crease[name]
            if not rows:
                continue
            dists = []
            for p in rows:
                hit = g_tree.find_nearest(p)
                dists.append(1e9 if hit[0] is None else hit[3])
            dists.sort()
            bare = sum(1 for d in dists if d > 0.020)
            print("  %-8s crease-%-5s n=%-4d cloth median=%.4f p90=%.4f max=%.4f | bare>20mm %d (%.0f%%)"
                  % (label, name, len(dists), dists[len(dists) // 2],
                     dists[min(len(dists) - 1, int(len(dists) * 0.9))], dists[-1],
                     bare, 100.0 * bare / len(dists)), flush=True)


for garment_name, body_name in pairs:
    gobj = bpy.data.objects.get(garment_name)
    bobj = bpy.data.objects.get(body_name)
    if gobj is None or bobj is None:
        print("PIT_MISSING %r %r" % (garment_name, body_name), flush=True)
        continue
    rig = None
    for mod in bobj.modifiers:
        if mod.type == "ARMATURE" and mod.object is not None:
            rig = mod.object
            break
    L = eq.measure_body(bobj, rig)
    bvh_data = eq.body_bvh(bobj)
    body_pts, body_tris = bvh_data["verts"], bvh_data["polys"]

    g_ev = gobj.evaluated_get(dg)
    g_mesh = g_ev.to_mesh()
    g_mw = g_ev.matrix_world
    points = [g_mw @ v.co for v in g_mesh.vertices]
    tris = [tuple(p.vertices) for p in g_mesh.polygons]
    layer = g_mesh.uv_layers.active
    uvs = [(layer.data[i].uv.x, layer.data[i].uv.y) for i in range(len(layer.data))] if layer else None
    g_ev.to_mesh_clear()

    frames = {}
    for side in ("left", "right"):
        s, w = L.get(side + "_arm"), L.get(side + "_hand")
        if s is not None and w is not None:
            axis, up, side_v = pit_conform._frame(s, w)
            frames[side] = (s, axis, up, side_v)
    arm_radius = float(L["arm_radius"])

    print("PIT_TRY %-14s verts=%-5d loops=%-5d uvs=%s frames=%s"
          % (garment_name, len(points), sum(len(f) for f in tris),
             "yes" if uvs else "NO", ",".join(sorted(frames))), flush=True)
    measure(points, tris, body_pts, body_tris, bvh_data["bvh"], frames, arm_radius, "before")

    def inside_count(pts):
        n = 0
        for p in pts:
            hit = bvh_data["bvh"].find_nearest(p)
            if hit[0] is not None and (Vector(p) - hit[0]).dot(hit[1].normalized()) < -0.002:
                n += 1
        return n

    print("PIT_INSIDE before=%d of %d" % (inside_count(points), len(points)), flush=True)

    def chords(pts, faces, where=False):
        """THE GATE'S OWN METRIC: a face centre inside the body, which no vertex test can see. Limits 1.0% / 20 mm."""
        n, deep = 0, 0.0
        spots = []
        for tri in faces:
            c = sum((Vector(pts[i]) for i in tri), Vector()) / len(tri)
            hit = bvh_data["bvh"].find_nearest(c, 1.0)
            if hit[0] is None:
                continue
            signed = (c - hit[0]).dot(hit[1])
            if signed < -0.002:
                n += 1
                deep = max(deep, -signed)
                spots.append((-signed, c))
        if where and spots:
            spots.sort(reverse=True)
            xs = [c.x for _d, c in spots]
            ys = [c.y for _d, c in spots]
            zs = [c.z for _d, c in spots]
            print("PIT_CHORD_SPOTS x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
                  % (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)), flush=True)
            for d, c in spots[:6]:
                print("    chord depth=%.4f m at (%.3f, %.3f, %.3f)" % (d, c.x, c.y, c.z), flush=True)
        return n, deep

    before_chords = chords(points, tris, where=True)
    print("PIT_CHORDS before=%d of %d (%.2f%%) deepest=%.4f m  [gate: <=1.0%%, <=0.020 m]"
          % (before_chords[0], len(tris), 100.0 * before_chords[0] / max(1, len(tris)), before_chords[1]),
          flush=True)

    out_points, out_tris, out_uvs, stats = pit_conform.conform_pit(
        points, tris, bobj, bvh_data, L, standoff=standoff, uvs_in=uvs, along=along,
        wedge_deg=wedge, levels=levels)
    print("PIT_STATS %s" % stats, flush=True)
    if out_uvs is None:
        print("PIT_ABORT no UV list - the pass refused", flush=True)
        continue
    loops = sum(len(f) for f in out_tris)
    print("PIT_UVS loops=%d uvs=%d match=%s" % (loops, len(out_uvs), loops == len(out_uvs)), flush=True)

    # how far did the mesh actually move, and is anything now inside the body?
    shifted = [(Vector(o) - Vector(p)).length for o, p in zip(out_points, points)]
    steps = (0.002, 0.010, 0.030, 0.060)
    bands = " ".join(">%dmm:%d" % (s * 1000, sum(1 for d in shifted if d > s)) for s in steps)
    inside = inside_count(out_points)
    print("PIT_MOVED verts=%d (%s), worst %.4f m; new mesh %d verts / %d faces; inside body=%d"
          % (len(out_points), bands, max(shifted) if shifted else 0.0, len(out_points), len(out_tris), inside),
          flush=True)
    after_chords = chords(out_points, out_tris)
    print("PIT_CHORDS after=%d of %d (%.2f%%) deepest=%.4f m  %s"
          % (after_chords[0], len(out_tris), 100.0 * after_chords[0] / max(1, len(out_tris)), after_chords[1],
             "OK" if (100.0 * after_chords[0] / max(1, len(out_tris)) <= 1.0 and after_chords[1] <= 0.020)
             else "FAIL"), flush=True)

    measure([Vector(p) for p in out_points], out_tris, body_pts, body_tris, bvh_data["bvh"], frames,
            arm_radius, "after")

print("PIT_TRY_DONE", flush=True)
