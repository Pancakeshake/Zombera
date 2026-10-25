"""Solve the `glove_xform` numbers that reproduce the master's pair, in glove_xform's own convention.

`glove_xform._place` is: for each shell, `loc + R_euler_xyz @ ((p - centroid) * scale)`. So a seat is
exactly `scale, rotL, locL, rotR, locR` - and each one is measurable from the master, which is the pair
we want to reproduce. This solves that similarity per shell, prints the string ready for `items.py`, and
then VERIFIES it: rebuilds the placement, reports the residual against the master, and measures the
clearance the placement achieves on its own.

    blender --background --python AgentScripts/glove_seat_numbers.py -- <master.blend> <build.blend>
"""
import math
import sys

import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
MASTER, BUILD = argv[0], argv[1]
SOURCE = "Swat_Gloves"
RACES = [("M", "Swat_Gloves_M", "UMA_Human_Male", "Hips"),
         ("F", "Swat_Gloves_F", "UMA_Human_Female", "Hips_Female")]


def world_points(obj):
    M = np.array([[v for v in row] for row in obj.matrix_world], dtype=np.float64)
    V = np.empty((len(obj.data.vertices), 3), dtype=np.float64)
    obj.data.vertices.foreach_get("co", V.ravel())
    return V @ M[:3, :3].T + M[:3, 3]


def polys_of(obj):
    return [tuple(p.vertices) for p in obj.data.polygons]


def islands(points, tris):
    parent = list(range(len(points)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for face in tris:
        first = face[0]
        for k in range(1, len(face)):
            ra, rb = find(first), find(face[k])
            if ra != rb:
                parent[rb] = ra
    groups = {}
    for i in range(len(points)):
        groups.setdefault(find(i), []).append(i)
    return [np.array(v) for v in groups.values() if len(v) > 8]


def similarity_about_centroid(src, dst):
    """dst ~= R (src - c_src) * scale + c_dst. Returns scale, R, c_src, c_dst."""
    c_src, c_dst = src.mean(0), dst.mean(0)
    S0, D0 = src - c_src, dst - c_dst
    U, sv, Vt = np.linalg.svd(D0.T @ S0 / len(src))
    sign = np.sign(np.linalg.det(U @ Vt))
    R = U @ np.diag([1.0, 1.0, sign]) @ Vt
    scale = (sv * np.array([1.0, 1.0, sign])).sum() / ((S0 ** 2).sum() / len(src))
    return float(scale), R, c_src, c_dst


def clearance(points, tree):
    out = []
    for p in points:
        loc, normal, _i, _d = tree.find_nearest(tuple(float(c) for c in p), 2.0)
        if loc is None:
            out.append(0.0)
            continue
        off = np.asarray(p, dtype=np.float64) - np.array(loc, dtype=np.float64)
        out.append(float(np.linalg.norm(off)) * (1.0 if np.dot(np.array(normal), off) >= 0 else -1.0))
    return np.array(out)


def stats(label, dist, indent="     "):
    print("%s%-46s median %6.2f  p95 %6.2f  worst %7.2f  inside %3d"
          % (indent, label, np.median(dist) * 1e3, np.percentile(dist, 95) * 1e3,
             dist.min() * 1e3, int((dist < 0).sum())))


def capture(path, want_source):
    bpy.ops.wm.open_mainfile(filepath=path)
    shot = {"source": None, "fitted": {}}
    src = bpy.data.objects.get(SOURCE)
    if want_source and src is not None and src.type == "MESH":
        shot["source"] = (world_points(src), polys_of(src))
    for race, garment, body_name, _rig in RACES:
        obj, body = bpy.data.objects.get(garment), bpy.data.objects.get(body_name)
        if obj is None or body is None:
            continue
        shot["fitted"][race] = {"rest": world_points(obj), "tris": polys_of(obj),
                                "body": world_points(body), "body_polys": polys_of(body)}
    return shot


master = capture(MASTER, want_source=False)
build = capture(BUILD, want_source=True)
if build["source"] is None:
    raise SystemExit("no %r source in the build" % SOURCE)
source_points, source_tris = build["source"]
shells = islands(source_points, source_tris)
xs = source_points[:, 0]
mid = 0.5 * (xs.min() + xs.max())
print("source: %d verts, %d shells, x range %.3f..%.3f (mid %.3f)"
      % (len(source_points), len(shells), xs.min(), xs.max(), mid))

for race, garment, _body, _rig in RACES:
    entry = master["fitted"].get(race)
    print("\n================ race %s (%s)" % (race, garment))
    if entry is None:
        print("  missing in the master")
        continue
    tree = BVHTree.FromPolygons([tuple(p) for p in entry["body"]], entry["body_polys"], all_triangles=False)
    stats("master, as stored", clearance(entry["rest"], tree))

    seat = {}
    placed = np.zeros_like(source_points)
    for idx in shells:
        side = "Left" if source_points[idx, 0].mean() >= mid else "Right"
        scale, R, c_src, c_dst = similarity_about_centroid(source_points[idx], entry["rest"][idx])
        rot = Matrix([list(row) for row in R]).to_euler("XYZ")
        seat[side] = (scale, [float(np.degrees(v)) for v in rot], [float(v) for v in c_dst])
        placed[idx] = (R @ ((source_points[idx] - c_src) * scale).T).T + c_dst
        residual = np.linalg.norm(placed[idx] - entry["rest"][idx], axis=1) * 1e3
        print("  %-5s scale %.5f  rot %8.3f,%8.3f,%8.3f  loc %8.4f,%8.4f,%8.4f"
              % (side, scale, seat[side][1][0], seat[side][1][1], seat[side][1][2], c_dst[0], c_dst[1], c_dst[2]))
        print("        reproduces the master to median %5.2f  p95 %5.2f  max %6.2f mm"
              % (np.median(residual), np.percentile(residual, 95), residual.max()))

    dist = clearance(placed, tree)
    stats("seat alone (source placed, no conform)", dist)

    if "Left" in seat and "Right" in seat:
        left, right = seat["Left"], seat["Right"]
        scale = 0.5 * (left[0] + right[0])
        # keep each hand's own scale in the rotation-blind part of the report; the string carries the mean
        print("\n  ITEMS.PY  glove_xform=\"%.4f; %.1f,%.1f,%.1f; %.4f,%.4f,%.4f; %.1f,%.1f,%.1f; %.4f,%.4f,%.4f\""
              % (scale, left[1][0], left[1][1], left[1][2], left[2][0], left[2][1], left[2][2],
                 right[1][0], right[1][1], right[1][2], right[2][0], right[2][1], right[2][2]))
        print("  (left scale %.5f, right scale %.5f)" % (left[0], right[0]))

        # THE CONTROL. Run the pipeline's own `glove_xform` with (a) the numbers the registry carries today and
        # (b) the ones solved here. If (a) lands on the build's measured 13.18 mm, this whole seat model is
        # validated; if it does not, a solved seat is a guess however well it scores.
        if race == "M":
            sys.path.insert(0, r"A:\Zombera\scripts\blender")
            import glove_xform
            rig = bpy.data.objects["Hips"]
            print("\n  -- control, through glove_xform.apply_xform --")
            for label, text in (
                ("registry today", "0.4; 140,-11,55; 0.68,0.01,1.14; 140,11,-55; -0.71,0.01,1.14"),
                ("solved here", "%.4f; %.1f,%.1f,%.1f; %.4f,%.4f,%.4f; %.1f,%.1f,%.1f; %.4f,%.4f,%.4f"
                 % (scale, left[1][0], left[1][1], left[1][2], left[2][0], left[2][1], left[2][2],
                    right[1][0], right[1][1], right[1][2], right[2][0], right[2][1], right[2][2])),
            ):
                cfg = glove_xform.parse(text)
                points, info = glove_xform.apply_xform(
                    [Vector(tuple(p)) for p in source_points], source_tris, rig, cfg, male_rig=rig)
                arr = np.array([[p[0], p[1], p[2]] for p in points], dtype=np.float64)
                moved = np.linalg.norm(arr - source_points, axis=1) * 1e3
                stats("%s seat, applied by the real code" % label, clearance(arr, tree))
                print("       %s | max move %.1f mm | ok=%s"
                      % (text[:44], moved.max(), info.get("ok")))

