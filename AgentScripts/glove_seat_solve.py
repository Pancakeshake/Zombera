"""Derive the master's glove SEAT as a hand-frame transform, and test whether it alone reproduces it.

Established by glove_source_probe: the master's fitted pair is within 4.5 mm (median) of a uniform-scale
rigid placement of `Swat_Gloves`, while the pipeline's is 10.2 mm away, and the two differ by a ~35 deg
roll about the hand's long axis plus a ~4 % scale. Both are properties of the SEAT, so this solves the
seat against the master and then measures what that seat alone achieves - no conform, no slide.

Output is a ready-to-paste `glove_seat` per race: scale, rotation in the hand frame's degrees, and the
offset along the hand frame's axes in metres.

    blender --background --python AgentScripts/glove_seat_solve.py -- <master.blend> <build.blend>
"""
import sys

import bpy
import numpy as np
from mathutils import Matrix
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
MASTER, BUILD = argv[0], argv[1]
RACES = [("M", "Swat_Gloves_M", "UMA_Human_Male", "Hips"), ("F", "Swat_Gloves_F", "UMA_Human_Female", "Hips_Female")]
SOURCE = "Swat_Gloves"


def world_points(obj):
    M = np.array([[v for v in row] for row in obj.matrix_world], dtype=np.float64)
    V = np.empty((len(obj.data.vertices), 3), dtype=np.float64)
    obj.data.vertices.foreach_get("co", V.ravel())
    return V @ M[:3, :3].T + M[:3, 3]


def polys_of(obj):
    return [tuple(p.vertices) for p in obj.data.polygons]


def shells(obj):
    parent = list(range(len(obj.data.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for edge in obj.data.edges:
        a, b = find(edge.vertices[0]), find(edge.vertices[1])
        if a != b:
            parent[a] = b
    groups = {}
    for i in range(len(parent)):
        groups.setdefault(find(i), []).append(i)
    return [np.array(v) for v in groups.values() if len(v) > 8]


def umeyama(src, dst):
    mu_s, mu_d = src.mean(0), dst.mean(0)
    S0, D0 = src - mu_s, dst - mu_d
    U, sv, Vt = np.linalg.svd(D0.T @ S0 / len(src))
    sign = np.sign(np.linalg.det(U @ Vt))
    D = np.diag([1.0, 1.0, sign])
    R = U @ D @ Vt
    scale = (sv * np.array([1.0, 1.0, sign])).sum() / ((S0 ** 2).sum() / len(src))
    return scale, R, mu_d - scale * (R @ mu_s)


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


def hand_frames(rig):
    frames = {}
    for name in ("LeftHand", "RightHand"):
        if name not in rig.pose.bones:
            continue
        world = rig.matrix_world @ rig.pose.bones[name].matrix
        rotation = np.array([[world[r][c] for c in range(3)] for r in range(3)], dtype=np.float64)
        rotation = rotation / np.linalg.norm(rotation, axis=0)
        frames[name] = (rotation, np.array([world[r][3] for r in range(3)], dtype=np.float64))
    return frames


def capture(path, want_source):
    bpy.ops.wm.open_mainfile(filepath=path)
    shot = {"fitted": {}, "source": None}
    src = bpy.data.objects.get(SOURCE)
    if want_source and src is not None and src.type == "MESH":
        shot["source"] = {"rest": world_points(src), "shells": shells(src)}
    for race, garment, body_name, rig_name in RACES:
        obj, body, rig = (bpy.data.objects.get(n) for n in (garment, body_name, rig_name))
        if obj is None or body is None or rig is None:
            continue
        shot["fitted"][race] = {
            "rest": world_points(obj),
            "shells": shells(obj),
            "body": world_points(body),
            "body_polys": polys_of(body),
            "hands": hand_frames(rig),
        }
    return shot


def report_race(race, master, source, target_tree):
    fitted = master["fitted"][race]
    print("\n================ race %s" % race)
    print("  master clearance: median %6.2f p95 %6.2f inside %d"
          % (np.median(clearance(fitted["rest"], target_tree)) * 1e3,
             np.percentile(clearance(fitted["rest"], target_tree), 95) * 1e3,
             (clearance(fitted["rest"], target_tree) < 0).sum()))

    placed_all = np.zeros_like(source["rest"])
    seats = {}
    for i, idx in enumerate(fitted["shells"]):
        centroid = fitted["rest"][idx].mean(0)
        hand = min(fitted["hands"], key=lambda n: np.linalg.norm(fitted["hands"][n][1] - centroid))
        rotation, translation = fitted["hands"][hand]
        scale, R, t = umeyama(source["rest"][idx], fitted["rest"][idx])
        residual = np.linalg.norm(scale * (source["rest"][idx] @ R.T) + t - fitted["rest"][idx], axis=1) * 1e3

        R_hand = rotation.T @ R @ rotation
        t_hand = rotation.T @ t
        euler = Matrix([list(row) for row in R_hand]).to_euler("XYZ")
        seats[hand] = (scale, [float(np.degrees(v)) for v in euler], [float(v) for v in t_hand])

        print("  shell %d -> %-10s (%d verts)" % (i, hand, len(idx)))
        print("     seat  scale %.5f  rot %6.2f,%6.2f,%6.2f deg (hand frame)  offset %7.1f,%7.1f,%7.1f mm"
              % (scale, seats[hand][1][0], seats[hand][1][1], seats[hand][1][2],
                 t_hand[0] * 1e3, t_hand[1] * 1e3, t_hand[2] * 1e3))
        print("     this seat reproduces the master to median %5.2f  p95 %5.2f  max %6.2f mm"
              % (np.median(residual), np.percentile(residual, 95), residual.max()))
        placed_all[idx] = scale * (source["rest"][idx] @ R.T) + t

    dist = clearance(placed_all, target_tree)
    print("  clearance of SEAT ALONE (source placed, no conform): median %6.2f p95 %6.2f worst %7.2f inside %d"
          % (np.median(dist) * 1e3, np.percentile(dist, 95) * 1e3, dist.min() * 1e3, (dist < 0).sum()))

    if len(seats) == 2 and "LeftHand" in seats and "RightHand" in seats:
        left, right = seats["LeftHand"], seats["RightHand"]
        print("  mirror check: scale %.5f/%.5f   rot %s / %s   offset %s / %s"
              % (left[0], right[0],
                 ["%.1f" % v for v in left[1]], ["%.1f" % v for v in right[1]],
                 ["%.0f" % (v * 1e3) for v in left[2]], ["%.0f" % (v * 1e3) for v in right[2]]))


master = capture(MASTER, want_source=False)
build = capture(BUILD, want_source=True)
if build["source"] is None:
    raise SystemExit("no %r source in the build" % SOURCE)

for race, _garment, _body, _rig in RACES:
    if race not in master["fitted"] or race not in build["fitted"]:
        print("\n================ race %s: missing" % race)
        continue
    entry = master["fitted"][race]
    tree = BVHTree.FromPolygons([tuple(p) for p in entry["body"]], entry["body_polys"], all_triangles=False)
    report_race(race, master, build["source"], tree)
