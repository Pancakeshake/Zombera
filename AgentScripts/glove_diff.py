"""Why does the master's fitted glove measure 6.1 mm and the pipeline's 12.8 mm?

Same topology, same object matrix, different vertex data. This measures the difference instead of guessing:
per-vertex displacement (rest and evaluated), the best rigid/similarity fit per shell, the clearance each
one actually has, the weights by group, and how far the master's posed rig moves the hand.

    blender --background --python AgentScripts/glove_diff.py -- <master.blend> <build.blend> <out.json>
"""
import json
import sys

import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
MASTER, BUILD, OUT = argv[0], argv[1], argv[2]

PAIRS = [("Swat_Gloves_M", "UMA_Human_Male", "Hips"), ("Swat_Gloves_F", "UMA_Human_Female", "Hips_Female")]


def mat4(obj):
    return np.array([[v for v in row] for row in obj.matrix_world], dtype=np.float64)


def local_co(obj):
    out = np.empty((len(obj.data.vertices), 3), dtype=np.float64)
    obj.data.vertices.foreach_get("co", out.ravel())
    return out


def to_world(obj):
    M = mat4(obj)
    return local_co(obj) @ M[:3, :3].T + M[:3, 3], M


def evaluated_world(obj):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    V = np.empty((len(mesh.vertices), 3), dtype=np.float64)
    mesh.vertices.foreach_get("co", V.ravel())
    M = mat4(ev)
    ev.to_mesh_clear()
    return V @ M[:3, :3].T + M[:3, 3]


def polys_of(obj):
    return [tuple(p.vertices) for p in obj.data.polygons]


def weight_map(obj):
    out = {}
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight <= 1e-6:
                continue
            out.setdefault(obj.vertex_groups[g.group].name, {})[v.index] = g.weight
    return out


def body_points(obj):
    return to_world(obj)[0], polys_of(obj)


def signed_clearance(points, tree):
    """Same metric as probe_garment_clearance: distance to the body SURFACE, negative inside."""
    out = []
    for point in points:
        location, normal, _i, _d = tree.find_nearest(tuple(float(c) for c in point), 2.0)
        if location is None:
            out.append(0.0)
            continue
        offset = np.array(point, dtype=np.float64) - np.array(location, dtype=np.float64)
        side = np.dot(np.array(normal, dtype=np.float64), offset)
        out.append(float(np.linalg.norm(offset)) * (1.0 if side >= 0.0 else -1.0))
    return np.array(out)


def shells(obj):
    """Connected components of the mesh, so each hand is measured on its own."""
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
    roots = {}
    for i in range(len(parent)):
        roots.setdefault(find(i), []).append(i)
    return [np.array(idx) for idx in roots.values() if len(idx) > 8]


def umeyama(src, dst, with_scale):
    mu_s, mu_d = src.mean(0), dst.mean(0)
    S0, D0 = src - mu_s, dst - mu_d
    cov = D0.T @ S0 / len(src)
    U, sv, Vt = np.linalg.svd(cov)
    sign = np.sign(np.linalg.det(U @ Vt))
    D = np.diag([1.0, 1.0, sign])
    R = U @ D @ Vt
    scale = (sv * np.array([1.0, 1.0, sign])).sum() / ((S0 ** 2).sum() / len(src))
    if not with_scale:
        scale = 1.0
    t = mu_d - scale * (R @ mu_s)
    return scale, R, t


def residual(src, dst, scale, R, t):
    return np.linalg.norm(scale * (src @ R.T) + t - dst, axis=1)


def pose_deviation(rig):
    """Per-bone pose deviation, so a posed rig is not mistaken for a modelling difference."""
    rows = []
    for pb in rig.pose.bones:
        delta = pb.matrix_basis - pb.matrix_basis.Identity(4)
        worst = max(abs(delta[r][c]) for r in range(4) for c in range(4))
        if worst > 1e-6:
            rows.append((round(worst, 6), pb.name))
    rows.sort(reverse=True)
    return rows


def capture(path):
    bpy.ops.wm.open_mainfile(filepath=path)
    shot = {"path": path, "objects": {}}
    for garment, body_name, rig_name in PAIRS:
        entry = {"present": False}
        obj = bpy.data.objects.get(garment)
        body = bpy.data.objects.get(body_name)
        rig = bpy.data.objects.get(rig_name)
        if obj is None or body is None:
            shot["objects"][garment] = entry
            continue
        rest, matrix = to_world(obj)
        entry.update({
            "present": True,
            "verts": len(obj.data.vertices),
            "polys": len(obj.data.polygons),
            "matrix": matrix.tolist(),
            "rest": rest,
            "local": local_co(obj),
            "polys_list": polys_of(obj),
            "evaluated": evaluated_world(obj),
            "weights": weight_map(obj),
            "groups": sorted(g.name for g in obj.vertex_groups),
            "shells": shells(obj),
        })
        body_pts, body_polys = body_points(body)
        entry["body"] = body_pts
        entry["body_polys"] = body_polys
        if rig is not None:
            entry["pose_deviation"] = pose_deviation(rig)
            entry["hand_heads"] = {
                name: [float(v) for v in (rig.matrix_world @ rig.pose.bones[name].head)]
                for name in ("LeftHand", "RightHand") if name in rig.pose.bones
            }
            entry["hand_rest_heads"] = {
                name: [float(v) for v in (rig.matrix_world @ rig.data.bones[name].head_local)]
                for name in ("LeftHand", "RightHand") if name in rig.data.bones
            }
        shot["objects"][garment] = entry
    return shot


def summarise(entry, tree):
    """Clearance of one captured pair, in rest space."""
    stats = {}
    for label, indices in [("all", None)] + [
        ("shell%d" % i, idx) for i, idx in enumerate(entry["shells"])
    ]:
        rest = entry["rest"] if indices is None else entry["rest"][indices]
        dist = signed_clearance(rest, tree)
        stats[label] = {
            "n": int(len(dist)),
            "median_mm": float(np.median(dist) * 1000.0),
            "p95_mm": float(np.percentile(dist, 95) * 1000.0),
            "worst_mm": float(dist.min() * 1000.0),
            "inside": int((dist < 0).sum()),
        }
    return stats


def compare(name, a, b):
    """a = master, b = build."""
    out = {"name": name}
    if not (a["present"] and b["present"]):
        out["error"] = "missing in one file (master=%s build=%s)" % (a["present"], b["present"])
        return out
    out["topology_same"] = a["verts"] == b["verts"] and a["polys_list"] == b["polys_list"]
    matrix_a, matrix_b = np.asarray(a["matrix"]), np.asarray(b["matrix"])
    out["matrix_identical"] = bool(np.allclose(matrix_a, matrix_b, atol=1e-9))
    out["matrix_delta"] = float(np.abs(matrix_a - matrix_b).max())

    displacement = a["rest"] - b["rest"]
    mag = np.linalg.norm(displacement, axis=1) * 1000.0
    out["rest_displacement_mm"] = {
        "median": float(np.median(mag)), "p95": float(np.percentile(mag, 95)),
        "max": float(mag.max()), "mean": float(mag.mean()),
        "consistent_direction": float(np.linalg.norm(displacement.mean(0)) * 1000.0),
    }
    eval_mag = np.linalg.norm(a["evaluated"] - b["evaluated"], axis=1) * 1000.0
    out["evaluated_displacement_mm"] = {
        "median": float(np.median(eval_mag)), "p95": float(np.percentile(eval_mag, 95)),
        "max": float(eval_mag.max()),
    }

    rig_trees = {}
    rig_trees["master"] = BVHTree.FromPolygons([tuple(p) for p in a["body"]], a["body_polys"],
                                               all_triangles=False)
    out["master_clearance"] = summarise(a, rig_trees["master"])
    out["build_clearance"] = summarise(b, rig_trees["master"])
    out["master_evaluated_clearance"] = summarise({"rest": a["evaluated"], "shells": a["shells"]},
                                                  rig_trees["master"])
    out["body_same"] = bool(np.allclose(a["body"], b["body"], atol=1e-9))
    out["pose_deviation_master"] = a.get("pose_deviation", [])[:8]
    out["pose_deviation_build"] = b.get("pose_deviation", [])[:8]
    out["hand_heads_master"] = a.get("hand_heads")
    out["hand_heads_build"] = b.get("hand_heads")

    fits = []
    shell_sets = [("whole", np.arange(a["verts"]))] + [("shell%d" % i, idx) for i, idx in enumerate(a["shells"])]
    for label, idx in shell_sets:
        for mode in ("rigid", "similarity"):
            scale, R, t = umeyama(b["rest"][idx], a["rest"][idx], with_scale=(mode == "similarity"))
            res = residual(b["rest"][idx], a["rest"][idx], scale, R, t) * 1000.0
            fits.append({
                "shell": label, "mode": mode, "scale": float(scale),
                "residual_median_mm": float(np.median(res)),
                "residual_p95_mm": float(np.percentile(res, 95)),
                "residual_max_mm": float(res.max()),
                "rotation_deg": float(np.degrees(np.arccos(np.clip((np.trace(R) - 1) / 2, -1, 1)))),
                "translation_mm": float(np.linalg.norm(t) * 1000.0),
            })
    out["fits"] = fits

    groups = sorted(set(a["weights"]) | set(b["weights"]))
    weight_rows = []
    for group in groups:
        wa, wb = a["weights"].get(group, {}), b["weights"].get(group, {})
        shared = set(wa) & set(wb)
        if not shared:
            weight_rows.append({"group": group, "master_only": len(wa), "build_only": len(wb)})
            continue
        diff = max(abs(wa[i] - wb[i]) for i in shared)
        weight_rows.append({"group": group, "shared": len(shared),
                            "master_only": len(wa) - len(shared), "build_only": len(wb) - len(shared),
                            "max_weight_delta": round(diff, 4)})
    out["groups_master"] = a["groups"]
    out["groups_build"] = b["groups"]
    out["weight_diff"] = weight_rows
    return out


master_shot = capture(MASTER)
build_shot = capture(BUILD)

report = {}
for garment, _body, _rig in PAIRS:
    report[garment] = compare(garment, master_shot["objects"][garment], build_shot["objects"][garment])

with open(OUT, "w") as fh:
    json.dump(report, fh, indent=1, default=str)

for garment, data in report.items():
    print("\n================ %s" % garment)
    if "error" in data:
        print("  " + data["error"])
        continue
    print("  topology identical : %s" % data["topology_same"])
    print("  object matrix same : %s (max delta %.2e)" % (data["matrix_identical"], data["matrix_delta"]))
    print("  body identical     : %s" % data["body_same"])
    for key in ("rest_displacement_mm", "evaluated_displacement_mm"):
        row = data[key]
        print("  %-24s median %6.2f  p95 %6.2f  max %7.2f mm" % (key, row["median"], row["p95"], row["max"]))
    print("  rest displacement mean vector length: %.2f mm (a pure shift would equal the median here)"
          % data["rest_displacement_mm"]["consistent_direction"])
    for key in ("master_clearance", "build_clearance", "master_evaluated_clearance"):
        row = data[key]["all"]
        print("  %-26s median %6.2f  p95 %6.2f  worst %7.2f  inside %d of %d"
              % (key, row["median_mm"], row["p95_mm"], row["worst_mm"], row["inside"], row["n"]))
    for fit in data["fits"]:
        print("  fit %-6s %-10s scale %.5f  rot %6.2f deg  trans %7.2f mm  residual med %6.2f p95 %6.2f max %7.2f"
              % (fit["shell"], fit["mode"], fit["scale"], fit["rotation_deg"], fit["translation_mm"],
                 fit["residual_median_mm"], fit["residual_p95_mm"], fit["residual_max_mm"]))
    print("  master pose: %s" % (data["pose_deviation_master"][:4] or "at rest"))
    print("  build  pose: %s" % (data["pose_deviation_build"][:4] or "at rest"))
    print("  hand heads master: %s" % data["hand_heads_master"])
    print("  hand heads build : %s" % data["hand_heads_build"])
    print("  groups master %d / build %d" % (len(data["groups_master"]), len(data["groups_build"])))
    differing = [w for w in data["weight_diff"]
                 if w.get("master_only") or w.get("build_only") or w.get("max_weight_delta", 0) > 0.01]
    print("  groups with different weights: %s" % (differing or "none"))

print("\nwrote", OUT)
