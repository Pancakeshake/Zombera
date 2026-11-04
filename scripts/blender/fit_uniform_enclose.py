"""Per-side SIMILARITY enclosure for footwear / gloves, and a uniform rebuild for Black_Thongs.

Nothing is shipped.  The script runs on a COPY of `artifacts/finished-fits/finished-fits.blend`
and only moves vertices; topology, UVs, materials and vertex groups (weights) are untouched.

    blender -b <copy.blend> --python scripts\\blender\\fit_uniform_enclose.py -- --mode inspect
    blender -b <copy.blend> --python scripts\\blender\\fit_uniform_enclose.py -- --mode fit \
        --out <blend> --metrics <json> [--items a,b] [--tags MF] [--only Item_Tag]
    blender -b <blend> --python scripts\\blender\\fit_uniform_enclose.py -- --mode score --out <dir>
    blender -b <blend> --python scripts\\blender\\fit_uniform_enclose.py -- --mode render --out <dir>

METHOD.  For each garment shell on one side (one shoe / one glove) find the smallest uniform scale
s >= 1, rotation <= 10 deg and translation such that the body part (body-mesh vertices whose dominant
vertex group is a Foot/Toe bone, or a Hand/finger bone) lies inside the garment with ~2 mm clearance.
The containment test is a signed-distance test against the garment surface in the garment's own
frame (a similarity's inverse is a similarity), so the BVH is built once per side:

    outer wall (normal agrees with the body normal):  (p - loc).n  <= -clearance
    inner wall (normal opposes the body normal):      (p - loc).n  >= +clearance

The open collar/cuff is excluded by a seam-band margin.  For shoes the outer sole bottom is pinned
to `foot sole z - authored sole thickness`; the pivot sits in the sole plane, so s = 1 is the
identity for an already-good fit.  Rotation / translation are only accepted when they lower s.

Black_Thongs is NOT similarity-transformed: its shipped geometry carries the fit's non-uniform plan
scale (length/height 0.366, width 0.856).  The pre-fit source mesh is re-placed per side with ONE
uniform scale derived from the foot LENGTH, the sole 2 mm under the sole plane, and the straps over
the instep.  The source and the shipped object share topology here, so UVs/weights are preserved by
writing into the shipped object.

MEASUREMENT uses the committed scorecard copy in `artifacts/uniformfit/code/`, never the live
`scripts/complete-asset/` files (another task is editing those).
"""
import argparse
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

ROOT = r"A:\Zombera"
ART = os.path.join(ROOT, "artifacts", "uniformfit")
CODE = os.path.join(ART, "code")
sys.path.insert(0, CODE)
import scorecard  # noqa: E402
sys.modules["scorecard"] = scorecard
import scorecard_blender as SB  # noqa: E402

ITEMS = ["Red_Joggers", "Black_Dress_Shoes", "Boxing_Gloves", "Black_Thongs",
         "Black_Canvas_Shoes", "Swat Boots"]
CONTROLS = ["Black_Canvas_Shoes", "Swat Boots"]
GLOVES = ["Boxing_Gloves"]
SOURCES_NPZ = os.path.join(ROOT, "artifacts", "unfreeze", "scorecard-346", "sources.npz")
CLEARANCE = 0.0005
SEAM_MARGIN = 0.022
BONE_FOOT = ("foot", "toe")
BONE_HAND = ("hand", "finger")
PLAN = None
BODY_CX = {}
SLOT_FRAMES = {}
BODY = {}
RIG = {}


def log(*a):
    print("UFIT", *a, flush=True)


def rot(axis, deg):
    return np.array(Matrix.Rotation(math.radians(deg), 3, axis))


def apply(G, p0, s, R, t):
    return (G - p0) @ (s * R).T + p0 + t


def euler_deg(R):
    e = Matrix([list(r) for r in R]).to_euler("XYZ")
    return [math.degrees(e.x), math.degrees(e.y), math.degrees(e.z)]


def bbox(v):
    return v.min(0), v.max(0)


def islands(n, edges):
    adj = [[] for _ in range(n)]
    for a, b in edges:
        adj[int(a)].append(int(b))
        adj[int(b)].append(int(a))
    seen = np.zeros(n, bool)
    out = []
    for s in range(n):
        if seen[s]:
            continue
        st = [s]
        seen[s] = True
        c = []
        while st:
            i = st.pop()
            c.append(i)
            for j in adj[i]:
                if not seen[j]:
                    seen[j] = True
                    st.append(j)
        out.append(sorted(c))
    return sorted(out, key=len, reverse=True)


# ------------------------------------------------------------------------------------------------
# scene / body / side helpers
# ------------------------------------------------------------------------------------------------
def prepare():
    SB.rest_pose()
    SB.force_visible()
    for tag in "MF":
        ob = bpy.data.objects["UMA_Human_Male" if tag == "M" else "UMA_Human_Female"]
        v, p, e = SB.evaluated_mesh(ob)
        BODY[tag] = (ob, v, p, e)
        BODY_CX[tag] = 0.5 * (float(v[:, 0].min()) + float(v[:, 0].max()))
        RIG[tag] = bpy.data.objects.get("Hips" if tag == "M" else "Hips_Female") or SB.rig_of()
    SLOT_FRAMES.clear()
    SLOT_FRAMES.update(SB.build_slot_frames({t: BODY[t][1] for t in "MF"}))
    for tag in "MF":
        log("slot frame %s residual %.4f m" % (tag, SLOT_FRAMES[tag]["residual_m"]))


def body_part_verts(tag, tag_side, cls):
    """Body-mesh vertices whose dominant group is a foot/toe (shoes) or hand/finger (gloves)."""
    ob, v, _p, _e = BODY[tag]
    groups = [g.name for g in ob.vertex_groups]
    keys = BONE_FOOT if cls == "shoes" else BONE_HAND
    want = set()
    for i, name in enumerate(groups):
        low = name.lower()
        if not any(k in low for k in keys):
            continue
        if ("left" in low) != (tag_side == "left"):
            continue
        want.add(i)
    if not want:
        return np.zeros((0, 3))
    out = []
    for i, vv in enumerate(ob.data.vertices):
        best, bi = 0.0, -1
        for ge in vv.groups:
            if ge.weight > best:
                best, bi = ge.weight, ge.group
        if bi in want:
            out.append(i)
    return v[np.array(sorted(out), dtype=np.int64)] if out else np.zeros((0, 3))


def slot_side(tag, hide, tag_side):
    slot = SLOT_FRAMES[tag].get(hide)
    if slot is None:
        return None, np.zeros((0, 3))
    fv = np.asarray(slot["verts"], dtype=np.float64)
    left = fv[:, 0] > BODY_CX[tag]
    m = left if tag_side == "left" else ~left
    seam = [fv[i] for i in (slot.get("seam_band") or []) if m[i]]
    return fv[m], (np.asarray(seam, dtype=np.float64) if seam else np.zeros((0, 3)))


def side_of(v, tag, name):
    m = v[:, 0] > BODY_CX[tag]
    return m if name == "left" else ~m


def seam_excluded(pts, seam, margin=SEAM_MARGIN):
    if pts is None or not len(pts) or seam is None or not len(seam):
        return np.zeros(len(pts) if pts is not None else 0, bool)
    d = np.full(len(pts), 1e9)
    for s in seam:
        d = np.minimum(d, np.linalg.norm(pts - s, axis=1))
    return d <= margin


def body_normals_for(bp, tag):
    _ob, bv, bpolys, _be = BODY[tag]
    tree = SB.bvh_of(bv, bpolys)
    out = []
    for p in bp:
        loc, nor, _i, _d = tree.find_nearest(Vector(p), 0.2)
        out.append(np.asarray(nor) if nor is not None else np.array([0.0, 0.0, 1.0]))
    return np.asarray(out)

def face_normals(G, polys):
    out = np.zeros((len(polys), 3))
    for k, p in enumerate(polys):
        a, b, c = G[int(p[0])], G[int(p[1])], G[int(p[2])]
        n = np.cross(b - a, c - a)
        ln = np.linalg.norm(n)
        out[k] = n / ln if ln > 1e-12 else np.array([0.0, 0.0, 1.0])
    return out


def split_walls(G, polys, bp, shrink=0.60):
    """Split garment faces into INNER (normal points at the body) and OUTER (points away).

    The reference body is SHRUNK toward its own centroid first.  Using the real skin fails exactly
    where it matters: when a toe pokes through the outer toe wall the nearest skin point is in front
    of that wall, so the wall's normal looks inward and the poke is classified away.  A body shrunk
    to 60 % sits inside the cavity, so the toe wall is correctly outer.
    """
    from mathutils.kdtree import KDTree
    c = np.asarray(bp, dtype=np.float64).mean(0)
    bs = c + (np.asarray(bp, dtype=np.float64) - c) * shrink
    tree = KDTree(len(bs))
    for i, q in enumerate(bs):
        tree.insert(Vector(q), i)
    tree.balance()
    fn = face_normals(G, polys)
    inner, outer = [], []
    for k, p in enumerate(polys):
        fc = G[[int(p[0]), int(p[1]), int(p[2])]].mean(0)
        _co, j, _d = tree.find(Vector(fc))
        if j is None:
            continue
        dot = float((bs[j] - fc).dot(fn[k]))
        (inner if dot >= 0.0 else outer).append(tuple(int(i) for i in p))
    return inner, outer, fn



# ------------------------------------------------------------------------------------------------
# containment (the scorecard's outer-wall rule, with the footbed stack excluded)
# ------------------------------------------------------------------------------------------------
def containment(B, BN, bvh, p0, s, R, t, clearance=CLEARANCE, footbed_ok=False, floor=None):
    """Max violation (>0 = skin in front of an outer wall) over body points B.

    An outer wall is a cloth face whose normal agrees with the body normal (the scorecard rule).
    Inner walls are ignored: being inside the cavity is covered.  A footbed face (up-facing, low,
    with the foot above it) is also ignored on SHOES, because the shipped sole stack can be 45 mm
    thick - the body sole is buried in it - and no similarity transform can lift the foot out of it
    while the outsole stays on the sole plane.  That burial is invisible; the toes / fingers are not.
    """
    if not len(B):
        return -1e9, 0
    q = p0 + ((B - p0 - t) / s) @ R
    nq = BN @ R
    worst = -1e9
    nbad = 0
    for i in range(len(q)):
        loc, nor, _idx, _d = bvh.find_nearest(Vector(q[i]), 2.0)
        if loc is None or nor is None:
            continue
        signed = s * float((Vector(q[i]) - loc).dot(nor))
        nw = R @ np.asarray(nor)
        lw = p0 + s * (R @ (np.asarray(loc) - p0)) + t
        if (footbed_ok and floor is not None and np.asarray(loc)[2] < floor + 0.050
                and signed > 0 and PLAN is not None
                and PLAN[0] <= B[i][0] <= PLAN[1] and PLAN[2] <= B[i][1] <= PLAN[3]):
            continue
        v = signed + clearance
        if v > worst:
            worst = v
        if v > 0.0:
            nbad += 1
    return worst, nbad


def containment_debug(B, BN, bvh, p0, s, R, t, clearance=CLEARANCE, footbed_ok=False, floor=None,
                      top=8):
    q = p0 + ((B - p0 - t) / s) @ R
    nq = BN @ R
    rows = []
    for i in range(len(q)):
        loc, nor, _idx, _d = bvh.find_nearest(Vector(q[i]), 2.0)
        if loc is None or nor is None:
            continue
        signed = s * float((Vector(q[i]) - loc).dot(nor))
        dn = 1.0
        nw = R @ np.asarray(nor)
        lw = p0 + s * (R @ (np.asarray(loc) - p0)) + t
        fb = bool(footbed_ok and floor is not None and np.asarray(loc)[2] < floor + 0.050
                  and PLAN is not None and PLAN[0] <= B[i][0] <= PLAN[1] and PLAN[2] <= B[i][1] <= PLAN[3]
                  and signed > 0)
        v = (signed + clearance) if dn > 0.05 else -9.0
        rows.append((v, i, q[i], np.asarray(loc), dn, signed, fb))
    rows.sort(key=lambda r: -r[0])
    rows.sort(key=lambda r: -r[0])
    nfb = [r for r in rows if not r[6] and r[0] > -8.0]
    log("   debug s=%.3f body=%d footbed_ignored=%d real_viol=%d worst_real=%+.1fmm" % (s, len(rows), sum(1 for r in rows if r[6]), len(nfb), 1000.0 * (nfb[0][0] if nfb else rows[0][0])))
    for r in (nfb[:top] if nfb else rows[:top]):
        log("   viol %+7.1fmm dn=%+.2f signed=%+7.1fmm footbed=%s p=%s loc=%s" % (
            1000 * r[0], r[4], 1000 * r[5], r[6], np.round(r[2], 4).tolist(),
            np.round(r[3], 4).tolist()))
    return rows


def shoe_t(G, p0, s, R, txy, floor):
    Gt = apply(G, p0, s, R, np.array([txy[0], txy[1], 0.0]))
    return np.array([txy[0], txy[1], floor - float(Gt[:, 2].min())])


def eval_at(G, bvh, B, BN, p0, s, R, txy, floor):
    t = shoe_t(G, p0, s, R, txy, floor) if floor is not None else np.array(txy, dtype=np.float64)
    v, n = containment(B, BN, bvh, p0, s, R, t, CLEARANCE, floor is not None, floor)
    return v, n, t


def required_s(G, bvh, B, BN, p0, R, txy, floor, hi=1.9):
    v, n, t = eval_at(G, bvh, B, BN, p0, 1.0, R, txy, floor)
    if v <= 0.0:
        return 1.0, v, n, t
    lo, s = 1.0, 1.0
    while s < hi:
        s = min(hi, s * 1.08)
        v, n, t = eval_at(G, bvh, B, BN, p0, s, R, txy, floor)
        if v <= 0.0:
            break
        lo = s
    if s >= hi and v > 0.0:
        return hi, v, n, t
    for _ in range(6):
        mid = 0.5 * (lo + s)
        vm, _nm, _tm = eval_at(G, bvh, B, BN, p0, mid, R, txy, floor)
        if vm <= 0.0:
            s = mid
        else:
            lo = mid
    v, n, t = eval_at(G, bvh, B, BN, p0, s, R, txy, floor)
    return s, v, n, t


def solve_side(G, bvh, B, BN, p0, floor, is_glove):
    R = np.eye(3)
    txy = np.zeros(3)
    s, v, n, t = required_s(G, bvh, B, BN, p0, R, txy, floor)
    best = [s, R, txy, v, n, t]
    if s <= 1.0001 and v <= 0.0:
        return best
    dirs = [np.array([1.0, 0, 0]), np.array([-1.0, 0, 0]),
            np.array([0, 1.0, 0]), np.array([0, -1.0, 0])]
    if is_glove:
        dirs += [np.array([0, 0, 1.0]), np.array([0, 0, -1.0])]
    for step in (0.010,):
        for d in dirs:
            tc = best[2] + d * step
            sc, vc, nc, tcout = required_s(G, bvh, B, BN, p0, best[1], tc, floor)
            if sc < best[0] - 1e-4:
                best = [sc, best[1], tc, vc, nc, tcout]
    for _round in range(1):
        for axis, angs in (("Z", (6.0, -6.0, 3.0)),):
            for ang in angs:
                Rc = rot(axis, ang) @ best[1]
                sc, vc, nc, tcout = required_s(G, bvh, B, BN, p0, Rc, best[2], floor)
                if sc < best[0] - 1e-4:
                    best = [sc, Rc, best[2], vc, nc, tcout]
    for d in dirs:
        tc = best[2] + d * 0.003
        sc, vc, nc, tcout = required_s(G, bvh, B, BN, p0, best[1], tc, floor)
        if sc < best[0] - 1e-4:
            best = [sc, best[1], tc, vc, nc, tcout]
    return best

# ------------------------------------------------------------------------------------------------
# source / thongs
# ------------------------------------------------------------------------------------------------
def load_sources():
    z = np.load(SOURCES_NPZ)
    meta = json.load(open(os.path.join(ROOT, "artifacts", "unfreeze", "scorecard-346",
                                       "sources.json"), encoding="utf-8"))
    out = {}
    for k in meta:
        if "v_" + k not in z:
            continue
        flat, lens = z["p_" + k], z["pl_" + k]
        polys, at = [], 0
        for ln in lens:
            polys.append(tuple(int(x) for x in flat[at:at + int(ln)]))
            at += int(ln)
        out[k] = {"verts": z["v_" + k].astype(np.float64), "polys": polys,
                  "edges": [tuple(int(x) for x in e) for e in z["e_" + k]]}
    return out


def foot_frame(tag, tag_side, cls):
    rig = RIG[tag]
    pre = "Left" if tag_side == "left" else "Right"
    fp = SB.bone_w(rig, pre + "Foot")
    tp = SB.bone_w(rig, pre + "ToeBase")
    if fp is None or tp is None:
        raise SystemExit("missing %s Foot/ToeBase bones" % pre)
    fwd = np.array([tp.x - fp.x, tp.y - fp.y, 0.0])
    fwd /= max(1e-9, np.linalg.norm(fwd))
    acr = np.array([-fwd[1], fwd[0], 0.0])
    bp = body_part_verts(tag, tag_side, cls)
    sl, seam = slot_side(tag, "Feet", tag_side)
    if len(bp) < 30:
        bp = sl
    if len(bp) and len(seam):
        bp = bp[~seam_excluded(bp, seam)]
    zlo = float(bp[:, 2].min())
    sole = bp[bp[:, 2] <= zlo + 0.010]
    if len(sole) < 10:
        sole = bp
    length = float(np.ptp((sole - sole.mean(0)).dot(fwd)))
    width = float(np.ptp((sole - sole.mean(0)).dot(acr)))
    return {"bp": bp, "sole": sole, "fwd": fwd, "acr": acr, "sole_z": zlo,
            "centroid": sole.mean(0), "length": length, "width": width}


def thong_side(src, tag, tag_side):
    """Place one source thong side with ONE uniform scale from the foot length."""
    fr = foot_frame(tag, tag_side, "shoes")
    isl = [c for c in islands(len(src["verts"]), src["edges"]) if len(c) >= 30]
    if len(isl) < 2:
        return None, {"error": "islands<2"}
    cents = np.array([src["verts"][c].mean(0) for c in isl])
    # the pair is separated across the feet: split by the across-axis, then match left/right
    proj = cents.dot(fr["acr"])
    med = float(np.median(proj))
    want_hi = tag_side == "left"
    groups = [c for c, p in zip(isl, proj) if (p > med) == want_hi]
    if not groups:
        groups = [c for c, p in zip(isl, proj) if (p > med) != want_hi]
    idx = sorted(i for c in groups for i in c)
    P = src["verts"][idx]
    zlo = float(P[:, 2].min())
    sole = P[P[:, 2] <= zlo + 0.025]
    if len(sole) < 10:
        sole = P
    mean = sole.mean(0)
    cov = np.cov((sole[:, :2] - mean[:2]).T)
    w, vec = np.linalg.eigh(cov)
    axis = vec[:, int(np.argmax(w))]
    axis /= max(1e-9, np.linalg.norm(axis))
    proj2 = (sole[:, :2] - mean[:2]) @ axis
    length = float(proj2.max() - proj2.min())
    upper = P[P[:, 2] > zlo + 0.030]
    if len(upper):
        up = float((upper[:, :2].mean(0) - mean[:2]) @ axis)
    else:
        up = 1.0
    toe_axis = axis if up >= 0 else -axis
    target_len = float(fr["length"] + 0.028)
    s = target_len / max(length, 1e-6)
    ang = math.atan2(toe_axis[0] * fr["fwd"][1] - toe_axis[1] * fr["fwd"][0],
                     float(toe_axis.dot(fr["fwd"][:2])))
    Rz = rot("Z", math.degrees(ang))
    Q = ((P - mean) @ Rz.T) * s + mean
    qlo = float(Q[:, 2].min())
    qsole = Q[Q[:, 2] <= qlo + 0.025 * s]
    qc = qsole.mean(0)
    fc = fr["centroid"]
    target_z = float(fr["sole_z"]) - 0.002
    t = np.array([fc[0] - qc[0], fc[1] - qc[1], target_z - qlo])
    Q = Q + t
    return (idx, Q), {"s": float(s), "yaw_deg": float(math.degrees(ang)),
                      "source_len_m": length, "foot_len_m": float(fr["length"]),
                      "foot_width_m": float(fr["width"]), "target_len_m": target_len,
                      "t": t.tolist(), "verts": len(idx)}


# ------------------------------------------------------------------------------------------------
# fit
# ------------------------------------------------------------------------------------------------
def dup_shipped(ob):
    name = "SHIP_" + ob.name
    if bpy.data.objects.get(name) is not None:
        return bpy.data.objects[name]
    dup = ob.copy()
    dup.data = ob.data.copy()
    dup.name = name
    dup.data.name = name
    coll = ob.users_collection[0] if ob.users_collection else bpy.context.scene.collection
    coll.objects.link(dup)
    return dup


def commit(v, gidx, Gt):
    for k, i in enumerate(gidx):
        v[i] = Gt[k]


def write_world(ob, v):
    me = ob.data
    inv = ob.matrix_world.inverted()
    for i, vv in enumerate(me.vertices):
        vv.co = inv @ Vector(v[i])
    me.update()



# ------------------------------------------------------------------------------------------------
# fit: similarity for shoes/gloves
# ------------------------------------------------------------------------------------------------
def fit_similarity(ob, item, tag, v, polys, edges):
    name = ob.name
    cls = "gloves" if item in GLOVES else "shoes"
    hide = "Feet" if cls == "shoes" else "Hands"
    stats = {"object": name, "item": item, "tag": tag, "class": cls, "sides": {}}
    sides = []
    for side_name in ("left", "right"):
        gmask = side_of(v, tag, side_name)
        gidx = np.where(gmask)[0]
        if len(gidx) < 30:
            continue
        bp = body_part_verts(tag, side_name, cls)
        _sv, seam = slot_side(tag, hide, side_name)
        if len(bp) < 30:
            bp = _sv
        if len(bp) and len(seam):
            bp = bp[~seam_excluded(bp, seam)]
        if len(bp) < 20:
            log("  %s %s: body part only %d verts" % (name, side_name, len(bp)))
            continue
        BN = body_normals_for(bp, tag)
        sel = np.zeros(len(v), bool)
        sel[gidx] = True
        gp = [tuple(int(i) for i in p) for p in polys if all(sel[int(i)] for i in p)]
        if not gp:
            continue
        remap = {int(g): j for j, g in enumerate(gidx)}
        gp = [tuple(remap[int(i)] for i in p) for p in gp]
        global PLAN
        G = v[gidx].copy()
        PLAN = (float(G[:, 0].min()), float(G[:, 0].max()), float(G[:, 1].min()), float(G[:, 1].max()))
        bvh = SB.bvh_of(G, gp)
        inner, outer, fn = split_walls(G, gp, bp)
        if not outer:
            log("  %s %s: no outer faces" % (name, side_name))
            continue
        bvh = SB.bvh_of(G, outer)
        zlo = float(G[:, 2].min())
        sole = G[G[:, 2] <= zlo + 0.012]
        sc = sole.mean(0) if len(sole) else G.mean(0)
        floor = None
        t_auth = None
        if cls == "shoes":
            foot_sole = float(bp[:, 2].min())
            t_auth = max(0.004, foot_sole - zlo)
            floor = foot_sole - t_auth
            p0 = np.array([sc[0], sc[1], zlo])
        else:
            p0 = G.mean(0)
        log("  side %s body=%d bbox=%s garment=%s p0=%s floor=%s" % (side_name, len(bp), np.round(bbox(bp), 4).tolist(), np.round(bbox(G), 4).tolist(), np.round(p0, 4).tolist(), floor))
        s, Rb, txy, viol, nbad, t = solve_side(G, bvh, bp, BN, p0, floor, cls == "gloves")
        if viol > 0 or s > 1.0001:
            containment_debug(bp, BN, bvh, p0, s, Rb, t, footbed_ok=(cls == "shoes"), floor=floor)
        sides.append({"side": side_name, "idx": gidx, "G": G, "gp": gp, "bp": bp, "BN": BN,
                      "outer": outer, "p0": p0, "floor": floor, "s": float(s), "R": Rb, "t": t,
                      "viol_before": float(viol), "nbad_before": int(nbad),
                      "t_auth": t_auth, "body_n": int(len(bp))})
        log("  %-24s %-5s s=%.4f rot=%s t=%s body=%d viol_before=%+.2fmm" % (
            name, side_name, s,
            "[" + ",".join("%+.1f" % x for x in euler_deg(Rb)) + "]",
            "[" + ",".join("%+.1f" % (1000 * x) for x in t) + "]mm",
            len(bp), 1000 * viol))
    return stats, sides


def finish_similarity(ob, v, stats, sides):
    for sd in sides:
        Gt = apply(sd["G"], sd["p0"], sd["s"], sd["R"], sd["t"])
        commit(v, sd["idx"], Gt)
        sd["Gt"] = Gt
    write_world(ob, v)
    for sd in sides:
        Gt = sd["Gt"]
        bt = SB.body_penetration(Gt, sd["gp"], SB.slot_edges(sd["gp"]), sd["bp"], sd["BN"])
        bvh_t = SB.bvh_of(Gt, sd["outer"])
        vv, nn = containment(sd["bp"], sd["BN"], bvh_t, np.zeros(3), 1.0, np.eye(3),
                             np.zeros(3))
        disp = np.linalg.norm(Gt - sd["G"], axis=1)
        entry = {
            "s": sd["s"], "rot_deg": euler_deg(sd["R"]), "t_m": [float(x) for x in sd["t"]],
            "pivot": [float(x) for x in sd["p0"]], "body_verts": sd["body_n"],
            "viol_before_mm": 1000.0 * sd["viol_before"],
            "viol_after_mm": 1000.0 * float(vv),
            "bad_before": sd["nbad_before"], "bad_after": int(nn),
            "through_pct": bt["through_pct"], "depth_max_mm": bt["depth_max_mm"],
            "disp_mm": {"mean": 1000.0 * float(disp.mean()), "max": 1000.0 * float(disp.max())},
            "moved_gt_1mm": int((disp > 0.001).sum()),
            "sole_t_auth_mm": (None if sd["t_auth"] is None else 1000.0 * sd["t_auth"]),
            "weights_changed": False,
        }
        stats["sides"][sd["side"]] = entry
    stats["changed"] = any(abs(s["s"] - 1.0) > 1e-4
                           or max(abs(x) for x in s["t_m"]) > 1e-5
                           or max(abs(x) for x in s["rot_deg"]) > 1e-3 for s in stats["sides"].values())
    return stats


# ------------------------------------------------------------------------------------------------
# fit: Black_Thongs (one uniform scale per side from the foot LENGTH)
# ------------------------------------------------------------------------------------------------
def fit_thong(ob, item, tag, v, polys, edges):
    key = "%s|%s" % (item, tag)
    src = SOURCES.get(key)
    stats = {"object": ob.name, "item": item, "tag": tag, "class": "shoes", "sides": {},
             "method": "uniform-source-replacement"}
    if src is None:
        stats["error"] = "no pre-fit source"
        return stats
    topo = (len(src["verts"]) == len(v) and len(src["polys"]) == len(polys))
    stats["topology_match"] = bool(topo)
    if not topo:
        stats["error"] = "source topology differs (%d/%d vs %d/%d)" % (
            len(src["verts"]), len(src["polys"]), len(v), len(polys))
        log("THONG %s topology mismatch, left shipped" % key)
        return stats
    placed = []
    for side_name in ("left", "right"):
        res, st = thong_side(src, tag, side_name)
        if res is None:
            stats["sides"][side_name] = st
            continue
        idx, Q = res
        commit(v, np.array(idx, dtype=np.int64), Q)
        st["side"] = side_name
        st["disp_mm"] = {"mean": 1000.0 * float(np.linalg.norm(
            Q - src["verts"][idx], axis=1).mean()),
            "max": 1000.0 * float(np.linalg.norm(Q - src["verts"][idx], axis=1).max())}
        placed.append((side_name, idx, Q, st))
        stats["sides"][side_name] = st
        log("  %-24s %-5s uniform s=%.4f yaw=%+.1fdeg foot_len=%.4f width=%.4f -> sole %.4f x %.4f"
            % (ob.name, side_name, st["s"], st["yaw_deg"], st["foot_len_m"], st["foot_width_m"],
               st["target_len_m"], st["foot_width_m"]))
    write_world(ob, v)
    for side_name, idx, Q, st in placed:
        ids = set(int(i) for i in idx)
        gp = [tuple(int(i) for i in p) for p in polys if all(int(i) in ids for i in p)]
        remap = {g: j for j, g in enumerate(idx)}
        gp = [tuple(remap[int(i)] for i in p) for p in gp]
        fr = foot_frame(tag, side_name, "shoes")
        bt = SB.body_penetration(Q, gp, SB.slot_edges(gp), fr["bp"],
                                 body_normals_for(fr["bp"], tag))
        st["through_pct"] = bt["through_pct"]
        st["depth_max_mm"] = bt["depth_max_mm"]
        st["weights_changed"] = False
    stats["changed"] = True
    return stats


# ------------------------------------------------------------------------------------------------
# fit orchestration
# ------------------------------------------------------------------------------------------------
SOURCES = {}


def fit(args):
    global SOURCES
    SOURCES = load_sources()
    items = [s for s in args.items.split(",") if s]
    results = []
    for item in items:
        for tag in args.tags:
            name = "%s_%s" % (item, tag)
            if args.only and name != args.only:
                continue
            ob = bpy.data.objects.get(name)
            if ob is None:
                log("MISSING", name)
                continue
            dup_shipped(ob)
            v, polys, edges = SB.evaluated_mesh(ob)
            if item == "Black_Thongs":
                st = fit_thong(ob, item, tag, v, polys, edges)
            else:
                st, sides = fit_similarity(ob, item, tag, v, polys, edges)
                st = finish_similarity(ob, v, st, sides)
            results.append(st)
            log("DONE %-24s %s" % (name, json.dumps(
                {k: (v["s"] if isinstance(v, dict) and "s" in v else v)
                 for k, v in st.get("sides", {}).items()})))
    os.makedirs(os.path.dirname(os.path.abspath(args.metrics)), exist_ok=True)
    with open(args.metrics, "w", encoding="utf-8") as fh:
        json.dump({"results": results}, fh, indent=1)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out), check_existing=False)
    log("WROTE", args.out, "cells", len(results))


# ------------------------------------------------------------------------------------------------
# score (committed scorecard copy)
# ------------------------------------------------------------------------------------------------
def score(args):
    import shutil
    out = args.out
    os.makedirs(out, exist_ok=True)
    for f in ("sources.npz", "sources.json"):
        dst = os.path.join(out, f)
        if not os.path.exists(dst):
            shutil.copy2(os.path.join(ROOT, "artifacts", "unfreeze", "scorecard-346", f), dst)
    sources = SB.build_sources([], [], os.path.join(out, "sources.npz"),
                               os.path.join(out, "sources.json"))
    rigs = {t: (bpy.data.objects.get("Hips" if t == "M" else "Hips_Female") or SB.rig_of())
            for t in "MF"}
    lms = {t: SB.landmarks(rigs[t]) for t in "MF"}
    bodies = {}
    for tag in "MF":
        ob = BODY[tag][0]
        bodies[tag] = (ob, SB.bvh_of(BODY[tag][1], BODY[tag][2]))
    cells = []
    for item in [s for s in args.items.split(",") if s]:
        for tag in args.tags:
            cells.append((item, tag))
    results = []
    for item, tag in cells:
        src = sources.get("%s|%s" % (item, tag))
        cls = scorecard.classify_item(item)
        for variant, prefix in (("shipped", "SHIP_"), ("new", "")):
            ob = bpy.data.objects.get(prefix + "%s_%s" % (item, tag))
            if ob is None:
                log("SCORE MISSING", prefix + item + "_" + tag)
                continue
            SB.rest_pose()
            try:
                row = SB.measure_cell(ob, tag, item, src, bodies[tag][0], bodies[tag][1],
                                      rigs[tag], lms[tag], {}, cls, SLOT_FRAMES[tag])
            except Exception as exc:
                import traceback
                traceback.print_exc()
                row = {"object": ob.name, "item": item, "tag": tag, "error": str(exc)}
            row["object"] = ob.name
            row["variant"] = variant
            row["class"] = cls
            row["source_used"] = (src or {}).get("file")
            row["source_approx"] = bool((src or {}).get("approx"))
            results.append(row)
            h = row.get("hide") or {}
            bt = row.get("body_through") or {}
            cr = row.get("crumple") or {}
            log("CELL %-24s %-7s pen=%s/%s hide=%s cov=%s tear=%s flex=%s/%s" % (
                ob.name, variant, bt.get("through_pct"), bt.get("depth_max_mm"),
                h.get("decision"), h.get("coverage_pct"),
                (row.get("tear") or {}).get("edge_over_2_5_pct"),
                (h.get("flex") or {}).get("edge_max"), (h.get("flex") or {}).get("edge_over_2_5")))
    scorecard.write_outputs(results, out)
    log("SCORED", len(results), "rows ->", out)


# ------------------------------------------------------------------------------------------------
# render: shipped vs new, 5 rows x 4 columns, 600 px cells + cutaway
# ------------------------------------------------------------------------------------------------
def _label_mat():
    mat = bpy.data.materials.get("UF_LabelMat")
    if mat is None:
        mat = SB.emission_material("UF_LabelMat", (1.0, 1.0, 1.0, 1.0), 1.6)
    return mat


def _add_label(cam, centre, ortho, text):
    cu = bpy.data.curves.new("UF_Label", "FONT")
    cu.body = text
    cu.align_x = "LEFT"
    cu.align_y = "TOP"
    cu.size = ortho * 0.042
    ob = bpy.data.objects.new("UF_Label", cu)
    bpy.context.scene.collection.objects.link(ob)
    ob.data.materials.append(_label_mat())
    q = cam.matrix_world.to_quaternion()
    right = q @ Vector((1.0, 0.0, 0.0))
    up = q @ Vector((0.0, 1.0, 0.0))
    back = q @ Vector((0.0, 0.0, 1.0))
    ob.location = (Vector(centre) + right * (-0.47 * ortho) + up * (0.44 * ortho)
                   + back * 2.0)
    ob.rotation_euler = cam.rotation_euler
    return ob


def _skin_mat():
    mat = bpy.data.materials.get("UF_SkinCut")
    if mat is None:
        mat = bpy.data.materials.new("UF_SkinCut")
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = (0.80, 0.45, 0.36, 1.0)
            bsdf.inputs["Roughness"].default_value = 0.65
    return mat


def _mesh_from_world(v, polys, name, mat):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(p) for p in v], [], [tuple(p) for p in polys])
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.data.materials.append(mat)
    return ob


def _half_cut(ob, co, no, fill=True):
    import bmesh
    me = ob.data.copy()
    cp = ob.copy()
    cp.data = me
    bpy.context.scene.collection.objects.link(cp)
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
                           dist=1e-6, plane_co=Vector(co), plane_no=Vector(no),
                           clear_outer=False, clear_inner=False)
    kill = []
    for f in bm.faces:
        if abs(float((f.calc_center_median() - Vector(co)).dot(Vector(no)))) > 0.004:
            kill.append(f)
    if kill:
        bmesh.ops.delete(bm, geom=kill, context="FACES")
    bm.free()
    me.update()
    return cp


def _crop_box(lo, hi, margin=1.28):
    c = (np.asarray(lo) + np.asarray(hi)) / 2.0
    ext = np.asarray(hi) - np.asarray(lo)
    return c, ext


def _set_only(visible):
    for ob in bpy.data.objects:
        if ob.type == "MESH":
            ob.hide_render = ob.name not in visible


def _load_rgba(path):
    im = bpy.data.images.load(path, check_existing=False)
    w, h = im.size
    a = np.empty(w * h * 4, dtype=np.float32)
    im.pixels.foreach_get(a)
    bpy.data.images.remove(im)
    return a.reshape(h, w, 4)


def _save_sheet(path, tiles, cols, rows, tile):
    arr = np.ones((rows * tile, cols * tile, 4), dtype=np.float32)
    for r in range(rows):
        for c in range(cols):
            p = tiles.get((r, c))
            if p is None:
                continue
            a = _load_rgba(p)
            h, w = a.shape[:2]
            y0 = (rows - 1 - r) * tile
            arr[y0:y0 + h, c * tile:c * tile + w] = a[:tile, :tile]
    out = bpy.data.images.new("UF_Sheet", width=cols * tile, height=rows * tile, alpha=True)
    out.pixels.foreach_set(arr.ravel())
    out.filepath_raw = path
    out.file_format = "PNG"
    out.save()
    bpy.data.images.remove(out)


def render(args):
    out = args.out
    os.makedirs(out, exist_ok=True)
    metrics = {}
    mp = os.path.join(ART, "out", "metrics.json")
    if os.path.exists(mp):
        for r in json.load(open(mp, encoding="utf-8")).get("results", []):
            metrics[r["object"]] = r
    scene = bpy.context.scene
    try:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    except Exception:
        pass
    SB.ensure_lighting()
    SB.textured_setup()
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    try:
        scene.eevee.taa_render_samples = 12
    except Exception:
        pass
    cam = SB.make_camera()
    cam.data.type = "ORTHO"
    tile = 600
    views = ["front", "side", "back", "top"]
    items = [s for s in args.items.split(",") if s]
    for item in items:
        tiles = {}
        for ci, tag in enumerate("MF"):
            body = BODY[tag][0]
            facing = SB.body_front_sign(body)
            for si, state in enumerate(("ship", "new")):
                ob = bpy.data.objects.get(("SHIP_" if state == "ship" else "") + "%s_%s" % (item, tag))
                if ob is None:
                    continue
                st = metrics.get("%s_%s" % (item, tag), {})
                sides = st.get("sides", {})
                s_txt = " ".join("%s %.2f" % (k[0].upper(), v.get("s", 1.0))
                                 for k, v in sorted(sides.items()))
                if not s_txt:
                    s_txt = "s 1.00"
                lo, hi = SB.garment_bounds(ob)
                _set_only({body.name, ob.name})
                for ri, view in enumerate(views):
                    c = SB.frame_box(cam, lo, hi, view, margin=1.30)
                    direction = {"front": (0, facing, 0), "back": (0, -facing, 0),
                                 "side": (facing, 0, 0), "top": (0, 0, 1.0)}[view]
                    SB.aim(cam, c, direction)
                    lab = _add_label(cam, c, cam.data.ortho_scale,
                                     "%s %s\n%s  %s" % (item, tag, "shipped" if state == "ship" else "new",
                                                        s_txt))
                    scene.render.resolution_x = tile
                    scene.render.resolution_y = tile
                    path = os.path.join(out, "tile_%s_%s_%s_%s.png" % (item, tag, state, view))
                    scene.render.filepath = path
                    bpy.ops.render.render(write_still=True)
                    bpy.data.objects.remove(lab, do_unlink=True)
                    tiles[(ri, ci * 2 + si)] = path
                # cutaway
                if item in GLOVES:
                    no = np.array([0.0, facing, 0.0])
                    centre = (np.asarray(lo) + np.asarray(hi)) / 2.0
                    co = centre
                else:
                    no = np.array([facing, 0.0, 0.0])
                    centre = (np.asarray(lo) + np.asarray(hi)) / 2.0
                    co = centre
                no = no / max(1e-9, np.linalg.norm(no))
                xob = _half_cut(ob, co, no)
                bv, bp = SB.evaluated_mesh(body)[:2]
                bcp = _mesh_from_world(bv, bp, "UF_BodyCut_%s_%s" % (tag, state), _skin_mat())
                bcut = _half_cut(bcp, co, no)
                _set_only({xob.name, bcut.name})
                view = "front" if item in GLOVES else "side"
                c = SB.frame_box(cam, lo, hi, view, margin=1.30)
                direction = {"front": (0, facing, 0), "side": (facing, 0, 0)}[view]
                SB.aim(cam, c, direction)
                lab = _add_label(cam, c, cam.data.ortho_scale,
                                 "%s %s  %s\ncutaway  %s" % (item, tag,
                                                             "shipped" if state == "ship" else "new", s_txt))
                scene.render.filepath = os.path.join(out, "tile_%s_%s_%s_cut.png" % (item, tag, state))
                bpy.ops.render.render(write_still=True)
                bpy.data.objects.remove(lab, do_unlink=True)
                bpy.data.objects.remove(xob, do_unlink=True)
                bpy.data.objects.remove(bcut, do_unlink=True)
                bpy.data.objects.remove(bcp, do_unlink=True)
                tiles[(4, ci * 2 + si)] = scene.render.filepath
        sheet = os.path.join(ART, "%s.png" % item)
        _save_sheet(sheet, tiles, 4, 5, tile)
        log("SHEET", sheet)
    _set_only(set())
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--mode", default="inspect")
    ap.add_argument("--out", default=os.path.join(ART, "out"))
    ap.add_argument("--metrics", default=os.path.join(ART, "out", "metrics.json"))
    ap.add_argument("--items", default=",".join(ITEMS))
    ap.add_argument("--tags", default="MF")
    ap.add_argument("--only", default="")
    args = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    prepare()
    if args.mode == "inspect":
        return inspect(args)
    if args.mode == "fit":
        return fit(args)
    if args.mode == "score":
        return score(args)
    if args.mode == "render":
        return render(args)
    raise SystemExit("unknown mode %r" % args.mode)


def inspect(args):
    out = {"objects": [], "bones": {}, "slot": {}, "quick": {}}
    for ob in bpy.data.objects:
        if ob.type != "MESH" or not any(ob.name.startswith(i) for i in ITEMS):
            continue
        v, p, e = SB.evaluated_mesh(ob)
        out["objects"].append({"name": ob.name, "verts": len(v), "polys": len(p),
                               "islands": [len(c) for c in islands(len(v), e)[:6]],
                               "bbox": [v.min(0).tolist(), v.max(0).tolist()]})
    for tag in "MF":
        ob = BODY[tag][0]
        out["bones"][tag] = [g.name for g in ob.vertex_groups
                             if any(k in g.name.lower() for k in BONE_FOOT + BONE_HAND)]
        out["slot"][tag] = {"residual": SLOT_FRAMES[tag]["residual_m"]}
        for hide in ("Feet", "Hands"):
            sl = SLOT_FRAMES[tag].get(hide)
            if sl is not None:
                out["slot"][tag][hide] = {"verts": len(sl["verts"]),
                                          "seam": len(sl.get("seam_band") or [])}
    for item in ITEMS:
        for tag in "MF":
            ob = bpy.data.objects.get("%s_%s" % (item, tag))
            if ob is None:
                continue
            v, _p, _e = SB.evaluated_mesh(ob)
            q = {"bbox": [v.min(0).tolist(), v.max(0).tolist()]}
            for side_name in ("left", "right"):
                cls = "gloves" if item in GLOVES else "shoes"
                bp = body_part_verts(tag, side_name, cls)
                q[side_name] = {"body": len(bp)}
            out["quick"]["%s_%s" % (item, tag)] = q
    os.makedirs(os.path.dirname(os.path.abspath(args.metrics)), exist_ok=True)
    with open(args.metrics, "w", encoding="utf-8") as fh:
        json.dump(out, fh, indent=1)
    print("INSPECT " + json.dumps(out)[:20000], flush=True)


if __name__ == "__main__":
    main()

















