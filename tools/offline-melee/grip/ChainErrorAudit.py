"""H1-H4 audit for artifacts/melee/p5/verify.json chainVertexErrorMm.

Reads the raw FBX Vertices AND PolygonVertexIndex, so samples can be scored against
polygon-referenced vertices only. Reproduces MakeChainSample.samples() exactly
(8 raw-bbox corners + 24 linspace raw-vertex indices), then reports per-sample
nearest-referenced distance through the same chain the slot probe used.
"""
import json, os, sys
import numpy as np

ADDONS = r"C:\Program Files\Blender Foundation\Blender 5.1\5.1\scripts\addons_core"
sys.path.insert(0, ADDONS)
# Import parse_fbx WITHOUT running io_scene_fbx/__init__.py (it imports bpy, unavailable here).
import types
_pkg = types.ModuleType("io_scene_fbx")
_pkg.__path__ = [os.path.join(ADDONS, "io_scene_fbx")]
sys.modules["io_scene_fbx"] = _pkg
from io_scene_fbx import parse_fbx

P5 = r"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\p5"
MELEE = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Melee"
RX = np.array([[1., 0, 0], [0, 0, 1], [0, -1, 0]])   # Rx(-90)
M = np.diag([-1., 1., 1.])
CHAIN = RX @ M
WEAPONS = ["FryingPan", "Fire_Axe", "Pool_cue", "SledgeHammer", "Katana"]
FBX = {"Katana": os.path.join(MELEE, "Katana", "Model", "Katana_Blade.fbx")}
for n in WEAPONS[:-1]:
    FBX[n] = os.path.join(MELEE, n, "Model", n + ".fbx")


def elems(elem, name):
    return [e for e in elem.elems if e.id == name]


def geo(fbx_path):
    root, _ = parse_fbx.parse(fbx_path)
    objects = elems(root, b"Objects")[0]
    geoms = [g for g in objects.elems if g.id == b"Geometry"]
    out = []
    for g in geoms:
        verts = poly = None
        name = g.props[1] if len(g.props) > 1 else b"?"
        for v in g.elems:
            if v.id == b"Vertices":
                verts = np.array(v.props[0], dtype=float).reshape(-1, 3)
            elif v.id == b"PolygonVertexIndex":
                poly = np.array(v.props[0], dtype=np.int64)
        if verts is not None:
            out.append({"name": name, "verts": verts, "poly": poly})
    models = []
    for m in objects.elems:
        if m.id != b"Model":
            continue
        props = {}
        p70 = elems(m, b"Properties70")
        if p70:
            for p in p70[0].elems:
                if p.id == b"P" and len(p.props) >= 5:
                    props[p.props[0].decode()] = [float(x) if isinstance(x, (int, float)) else x for x in p.props[4:]]
        models.append({"id": m.props[0], "name": m.props[1].decode() if len(m.props) > 1 else "", "props": props})
    return out, models


def refs(poly):
    if poly is None:
        return np.zeros(0, dtype=int)
    v = poly.copy()
    v[v < 0] = -v[v < 0] - 1
    return np.unique(v)


def samples(pts, ref_index):
    """MakeChainSample.py samples(), plus provenance of each sample."""
    mn, mx = pts.min(0), pts.max(0)
    corners = np.array([[x, y, z] for x in (mn[0], mx[0]) for y in (mn[1], mx[1]) for z in (mn[2], mx[2])])
    idx = np.linspace(0, len(pts) - 1, 24).astype(int)
    s = np.vstack([corners, pts[idx]])
    kind = ["corner"] * 8 + ["idx:%d" % i for i in idx]
    is_ref = [False] * 8 + [bool(i in ref_index) for i in idx]
    return s, kind, is_ref


def nearest(a, b):
    d = a[:, None, :] - b[None, :, :]
    return np.sqrt(np.min(np.sum(d * d, axis=2), axis=1))


def rot_x(deg):
    c, s = np.cos(np.deg2rad(deg)), np.sin(np.deg2rad(deg))
    return np.array([[1., 0, 0], [0, c, -s], [0, s, c]])


def qmat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def euler_xyz_to_r(e):
    # Unity ZXY order (matches Quaternion.Euler(x,y,z)); used only for reporting node Lcl Rotation.
    x, y, z = np.deg2rad(e)
    return rot_x(np.rad2deg(z)) @ np.array([[np.cos(y), 0, np.sin(y)], [0, 1, 0], [-np.sin(y), 0, np.cos(y)]]) @ rot_x(np.rad2deg(x))


verify = json.load(open(os.path.join(P5, "verify.json")))
vrow = {}
for r in verify["rows"]:
    vrow.setdefault(r["weapon"], r)

report = {}
for w in WEAPONS:
    gs, models = geo(FBX[w])
    g = gs[0]
    raw, poly = g["verts"], g["poly"]
    ridx = refs(poly)
    ref = raw[ridx]
    s, kind, is_ref = samples(raw, set(ridx.tolist()))
    chain_flip = CHAIN
    chain_noflip = RX
    if w == "Katana":
        chain_flip, chain_noflip = M, np.eye(3)
    pred_f = (chain_flip @ s.T).T
    pred_n = (chain_noflip @ s.T).T
    real = (chain_flip @ ref.T).T  # Unity-side answer *if* chain is exact
    df = nearest(pred_f, real)
    dn = nearest(pred_n, real)
    # raw vertices absent from polygon references: are they far from the referenced cloud?
    unref = np.setdiff1d(np.arange(len(raw)), ridx)
    unref_d = nearest(raw[unref], ref) if len(unref) else np.zeros(0)
    sample_rows = []
    for i in range(len(s)):
        sample_rows.append({"i": i, "kind": kind[i], "referenced": is_ref[i],
                            "flipMm": round(float(df[i]) * 1000, 3), "noFlipMm": round(float(dn[i]) * 1000, 3)})
    sample_rows.sort(key=lambda r: -r["flipMm"])
    idx_rows = [r for r in sample_rows if r["kind"] != "corner"]
    # principal extent of the (real, chain-transformed) cloud vs the probe's reported world length
    c = real.mean(0)
    ww, v = np.linalg.eigh((real - c).T @ (real - c) / len(real))
    ax = v[:, np.argmax(ww)]
    extent = float(np.max((real - c) @ ax) - np.min((real - c) @ ax))
    node = None
    if models:
        node = models[0]
    report[w] = {
        "fbx": os.path.basename(FBX[w]),
        "geometries": len(gs),
        "geometryName": g["name"].decode() if isinstance(g["name"], bytes) else str(g["name"]),
        "rawVerts": int(len(raw)), "polyRefs": int(len(poly) if poly is not None else 0),
        "referencedVerts": int(len(ridx)), "unreferencedVerts": int(len(unref)),
        "rawBboxMin": [round(float(x), 6) for x in raw.min(0)], "rawBboxMax": [round(float(x), 6) for x in raw.max(0)],
        "refBboxMin": [round(float(x), 6) for x in ref.min(0)], "refBboxMax": [round(float(x), 6) for x in ref.max(0)],
        "bboxDeltaMaxMm": round(float(np.max(np.abs(raw.min(0) - ref.min(0))) + np.max(np.abs(raw.max(0) - ref.max(0)))) * 1000, 3),
        "unrefDistMaxMm": round(float(unref_d.max()) * 1000, 3) if len(unref) else 0.0,
        "replicaMaxFlipMm": round(float(df.max()) * 1000, 3),
        "replicaMaxNoFlipMm": round(float(dn.max()) * 1000, 3),
        "replicaMedianFlipMm": round(float(np.median(df)) * 1000, 3),
        "vertexOnlyMaxFlipMm": round(float(max(r["flipMm"] for r in idx_rows)), 6),
        "vertexOnlyMaxNoFlipMm": round(float(max(r["noFlipMm"] for r in idx_rows)), 6),
        "worstVertexSample": idx_rows[0] if idx_rows else None,
        "cornerOnlyMinFlipMm": round(float(min(r["flipMm"] for r in sample_rows if r["kind"] == "corner")), 3),
        "principalExtentM": round(extent, 6),
        "rowWorldLengthM": vrow[w].get("worldLengthM"),
        "extentVsWorldLengthPct": round(100 * (extent - vrow[w].get("worldLengthM", 0)) / vrow[w].get("worldLengthM", 1), 4),
        "unityMaxFlipMm": vrow[w].get("chainVertexErrorMm"),
        "unityMaxNoFlipMm": vrow[w].get("chainVertexErrorNoFlipMm"),
        "worst": sample_rows[:8],
        "samples": sample_rows,
        "node": node,
    }
    print(w, json.dumps({k: report[w][k] for k in
                         ("rawVerts", "referencedVerts", "unreferencedVerts", "bboxDeltaMaxMm",
                          "unrefDistMaxMm", "replicaMaxFlipMm", "replicaMaxNoFlipMm", "unityMaxFlipMm",
                          "unityMaxNoFlipMm")}))

json.dump(report, open(os.path.join(P5, "diag", "chain-error-audit.json"), "w"), indent=1)
print("wrote", os.path.join(P5, "diag", "chain-error-audit.json"))
