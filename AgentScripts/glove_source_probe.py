"""Is the master's glove a RIGID placement of the source, or a deformed fit?

The build's fitted pair and the master's share topology, so both are the same source mesh. If the
master's is source * rigid, then the difference between the two files is entirely what the pipeline's
conform/slide passes did to the mesh - and the fix belongs in those passes, not in the seat.

    blender --background --python AgentScripts/glove_source_probe.py -- <master.blend> <build.blend>
"""
import sys

import bpy
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
MASTER, BUILD = argv[0], argv[1]
FITTED = {"M": ("Swat_Gloves_M", "Hips"), "F": ("Swat_Gloves_F", "Hips_Female")}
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


def umeyama(src, dst, with_scale):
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


def fit_line(label, src, dst):
    for mode in ("rigid", "similarity"):
        scale, R, t = umeyama(src, dst, with_scale=(mode == "similarity"))
        res = np.linalg.norm(scale * (src @ R.T) + t - dst, axis=1) * 1e3
        angle = np.degrees(np.arccos(np.clip((np.trace(R) - 1) / 2, -1, 1)))
        print("    %-28s %-10s scale %8.4f  rot %6.2f deg  residual median %6.2f  p95 %6.2f  max %7.2f mm"
              % (label, mode, scale, angle, np.median(res), np.percentile(res, 95), res.max()))


def capture(path):
    bpy.ops.wm.open_mainfile(filepath=path)
    shot = {"source": None, "fitted": {}}
    src = bpy.data.objects.get(SOURCE)
    if src is not None and src.type == "MESH":
        shot["source"] = {"rest": world_points(src), "polys": polys_of(src), "shells": shells(src)}
    for race, (name, _rig) in FITTED.items():
        obj = bpy.data.objects.get(name)
        if obj is not None and obj.type == "MESH":
            shot["fitted"][race] = {"rest": world_points(obj), "polys": polys_of(obj), "shells": shells(obj)}
    return shot


master, build = capture(MASTER), capture(BUILD)

print("\nsource present: master=%s build=%s" % (master["source"] is not None, build["source"] is not None))
for race in FITTED:
    m, b = master["fitted"].get(race), build["fitted"].get(race)
    print("\n================ race %s" % race)
    if m is None or b is None:
        print("  missing")
        continue
    print("  same topology master vs build: %s" % (m["polys"] == b["polys"]))
    src = build["source"]
    if src is None:
        print("  no source object in the build")
        continue
    print("  source %d verts / %d polys, shells=%d ; fitted shells=%d"
          % (len(src["rest"]), len(src["polys"]), len(src["shells"]), len(b["shells"])))
    for i, idx in enumerate(b["shells"]):
        print("\n  -- shell %d (%d verts)" % (i, len(idx)))
        fit_line("source -> BUILD fitted", src["rest"][idx], b["rest"][idx])
        fit_line("source -> MASTER fitted", src["rest"][idx], m["rest"][idx])
        fit_line("BUILD fitted -> MASTER", b["rest"][idx], m["rest"][idx])
        scale, R, t = umeyama(src["rest"][idx], b["rest"][idx], with_scale=False)
        placed = src["rest"][idx] @ R.T + t
        deformed = np.linalg.norm(placed - b["rest"][idx], axis=1) * 1e3
        print("    what the pipeline's shape passes did to the build's glove: median %6.2f  p95 %6.2f  max %7.2f mm"
              % (np.median(deformed), np.percentile(deformed, 95), deformed.max()))
        scale, R, t = umeyama(src["rest"][idx], m["rest"][idx], with_scale=False)
        placed = src["rest"][idx] @ R.T + t
        deformed = np.linalg.norm(placed - m["rest"][idx], axis=1) * 1e3
        print("    what the pipeline's shape passes did to the MASTER's glove: median %6.2f  p95 %6.2f  max %7.2f mm"
              % (np.median(deformed), np.percentile(deformed, 95), deformed.max()))
