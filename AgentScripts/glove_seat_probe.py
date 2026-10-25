"""Express the build->master glove difference in the HAND's own frame, and test it.

The diff says the two pairs share topology, object matrix, body and hand bones, and differ by a
distribution centred 2-4 mm off but reaching 72 mm. A rigid fit per shell leaves ~9 mm behind, which
is either (a) a placement difference the flow can be given, or (b) a shape difference no transform
can reach. This settles it:

  * the per-shell rotation/translation in the hand bone's frame (so it reads as "roll 35 deg, seat +12 mm");
  * the residual split into fingers vs palm, which says whether what is left is a finger pass;
  * the clearance each candidate actually achieves - the build, the build rigid-seated onto the master,
    and the master itself - measured the same way.

    blender --background --python AgentScripts/glove_seat_probe.py -- <master.blend> <build.blend>
"""
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
MASTER, BUILD = argv[0], argv[1]
PAIRS = [("Swat_Gloves_M", "UMA_Human_Male", "Hips"), ("Swat_Gloves_F", "UMA_Human_Female", "Hips_Female")]
HANDS = ("LeftHand", "RightHand")


def mat4(obj):
    return np.array([[v for v in row] for row in obj.matrix_world], dtype=np.float64)


def world_points(obj):
    M = mat4(obj)
    V = np.empty((len(obj.data.vertices), 3), dtype=np.float64)
    obj.data.vertices.foreach_get("co", V.ravel())
    return V @ M[:3, :3].T + M[:3, 3]


def polys_of(obj):
    return [tuple(p.vertices) for p in obj.data.polygons]


def shell_indices(obj):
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


def dominant_groups(obj, indices):
    """Per vertex, the name of its strongest vertex group."""
    names = [g.name for g in obj.vertex_groups]
    out = []
    for i in indices:
        best, weight = "", -1.0
        for g in obj.data.vertices[int(i)].groups:
            if g.weight > weight:
                best, weight = names[g.group], g.weight
        out.append(best)
    return np.array(out, dtype=object)


def umeyama(src, dst, with_scale=False):
    mu_s, mu_d = src.mean(0), dst.mean(0)
    S0, D0 = src - mu_s, dst - mu_d
    U, sv, Vt = np.linalg.svd(D0.T @ S0 / len(src))
    sign = np.sign(np.linalg.det(U @ Vt))
    D = np.diag([1.0, 1.0, sign])
    R = U @ D @ Vt
    scale = (sv * np.array([1.0, 1.0, sign])).sum() / ((S0 ** 2).sum() / len(src))
    if not with_scale:
        scale = 1.0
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


def capture(path):
    bpy.ops.wm.open_mainfile(filepath=path)
    shot = {}
    for garment, body_name, rig_name in PAIRS:
        obj, body, rig = (bpy.data.objects.get(n) for n in (garment, body_name, rig_name))
        if obj is None or body is None or rig is None:
            shot[garment] = None
            continue
        hands = {}
        for name in HANDS:
            if name not in rig.pose.bones:
                continue
            bone = rig.pose.bones[name]
            world = rig.matrix_world @ bone.matrix
            hands[name] = (np.array([[v for v in row] for row in world], dtype=np.float64),
                           np.array(world.translation, dtype=np.float64))
        shot[garment] = {
            "rest": world_points(obj),
            "body": world_points(body),
            "body_polys": polys_of(body),
            "shells": shell_indices(obj),
            "groups": dominant_groups(obj, np.arange(len(obj.data.vertices))),
            "hands": hands,
        }
    return shot


def rotation_report(R, frames):
    """The same rotation written out in each hand frame: euler degrees + swing/twist."""
    rows = []
    for name, (world, _head) in frames.items():
        basis = world[:3, :3]
        basis = basis / np.linalg.norm(basis, axis=0)
        local = basis.T @ R @ basis
        euler = Matrix([list(row) for row in local]).to_euler("XYZ")
        angle = np.degrees(np.arccos(np.clip((np.trace(local) - 1.0) / 2.0, -1.0, 1.0)))
        rows.append((name, [float(np.degrees(v)) for v in euler], float(angle)))
    return rows


def main():
    master_shot, build_shot = capture(MASTER), capture(BUILD)

    for garment, _body, _rig in PAIRS:
        a, b = master_shot.get(garment), build_shot.get(garment)
        print("\n================ %s" % garment)
        if a is None or b is None:
            print("  missing (master=%s build=%s)" % (a is not None, b is not None))
            continue
        tree = BVHTree.FromPolygons([tuple(p) for p in a["body"]], a["body_polys"], all_triangles=False)
        build_all = clearance(b["rest"], tree)
        master_all = clearance(a["rest"], tree)
        print("  clearance  build   median %6.2f p95 %6.2f inside %d" %
              (np.median(build_all) * 1e3, np.percentile(build_all, 95) * 1e3, (build_all < 0).sum()))
        print("  clearance  master  median %6.2f p95 %6.2f inside %d" %
              (np.median(master_all) * 1e3, np.percentile(master_all, 95) * 1e3, (master_all < 0).sum()))

        seated = b["rest"].copy()
        for i, idx in enumerate(b["shells"]):
            centroid = b["rest"][idx].mean(0)
            hand = min(a["hands"], key=lambda n: np.linalg.norm(np.array(a["hands"][n][1]) - centroid))
            scale, R, t = umeyama(b["rest"][idx], a["rest"][idx])
            res = np.linalg.norm(b["rest"][idx] @ R.T + t - a["rest"][idx], axis=1) * 1e3

            groups = b["groups"][idx]
            fingers = np.array(["Finger" in g for g in groups])
            palm = ~fingers
            print("\n  shell %d -> %s (%d verts, %d finger)" % (i, hand, len(idx), int(fingers.sum())))
            print("    rigid seat: rot %6.2f deg  trans %7.2f mm  residual median %5.2f p95 %5.2f max %6.2f"
                  % (np.degrees(np.arccos(np.clip((np.trace(R) - 1) / 2, -1, 1))),
                     np.linalg.norm(t) * 1e3, np.median(res), np.percentile(res, 95), res.max()))
            if fingers.any() and palm.any():
                print("    residual   fingers median %5.2f max %6.2f  |  palm/cuff median %5.2f max %6.2f"
                      % (np.median(res[fingers]), res[fingers].max(), np.median(res[palm]), res[palm].max()))
            for name, euler, angle in rotation_report(R, a["hands"]):
                print("    rotation in %-10s frame: %6.2f,%6.2f,%6.2f deg (total %5.2f)"
                      % (name, euler[0], euler[1], euler[2], angle))
            hand_head = np.array(a["hands"][hand][1])
            print("    glove centroid - %s head: build %6.1f mm | master %6.1f mm"
                  % (hand,
                     np.linalg.norm(centroid - hand_head) * 1e3,
                     np.linalg.norm(a["rest"][idx].mean(0) - hand_head) * 1e3))
            seated[idx] = b["rest"][idx] @ R.T + t

        seat_all = clearance(seated, tree)
        print("\n  clearance  build rigid-seated onto master: median %6.2f p95 %6.2f worst %6.2f inside %d"
              % (np.median(seat_all) * 1e3, np.percentile(seat_all, 95) * 1e3,
                 seat_all.min() * 1e3, (seat_all < 0).sum()))


main()
