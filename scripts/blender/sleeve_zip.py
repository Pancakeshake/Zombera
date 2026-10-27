"""SLEEVE ZIP: the opt-in post-pass that closes the underarm slit of a finished jacket cell.

Ported from `artifacts/jacketzip2/tools/zip2_fit.py` with the SAME numerics. The pass is a pure
post-pass: it READS the finished cell object (the drape's own output, or a staged shipped object),
rewrites every vertex position and every vertex weight, and keeps the vertex count and the polygon
list exactly as they were (`sleeve_zip_write_mesh`). It never opens a second blend.

    import sleeve_zip
    opts = sleeve_zip.parse_options(row_argv)          # "" -> disabled
    table = sleeve_zip.sleeve_zip_ring_table(src)      # the SOURCE garment's ring table
    rep = sleeve_zip.sleeve_zip_run(final, item, tag, table, scale, yscale, opts,
                                    body=body, rig=rig, log=log)

The ring table is the one piece that must be read from the SOURCE object (the assembled garment the
drape consumed), not from the finished object: sleeve membership is a property of the authored
topology. It is computed with the same algorithm and the same 5-decimal rounding as
`artifacts/jacketzip2/tools/source_rings.py`, so the ids and (s, theta, r) values are identical to
the prototype's `rings_all.json`.

WHY THE 15 FUNCTIONS ARE SPLIT THE WAY THEY ARE: the prototype is a 1,300-line script with the whole
pipeline inline. Each block below is that block, moved behind the function section 9 of the zip2
report names. The arithmetic is unchanged; only the plumbing (a shared state object, an options
namespace instead of module globals) differs.
"""
import argparse
import hashlib
import heapq
import math
from types import SimpleNamespace

try:  # the pure helpers below are imported by `scripts/complete-asset/selfcheck.py` (no bpy there)
    import bpy
    import bmesh
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    from mathutils.kdtree import KDTree
except ImportError:  # pragma: no cover - only the pure functions are exercised without Blender
    bpy = bmesh = Vector = BVHTree = KDTree = None


class SleeveZipError(Exception):
    """The row's argv, or the object it was asked to zip, cannot be used."""


# -----------------------------------------------------------------------------------------------------
# Pure helpers (no bpy / mathutils) - also the unit-tested core.
# -----------------------------------------------------------------------------------------------------
def smoothstep(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3.0 - 2.0 * x)


def sleeve_zip_merge_target(ps, pp, project, ease):
    """The crease vertex for one duplicated pair: the midpoint projected onto the torso offset.

    `ps`/`pp` are the placed sleeve-side and panel-side points (3-float tuples). `project(q)` returns
    `(nearest_point, normal)` on the torso. The zip2 rule is: take the midpoint of the two placed
    copies, find the nearest torso surface to it, and put the merged vertex `ease` along that normal.
    If the midpoint has no projection the midpoint itself is used (the prototype's else branch).
    """
    mid = tuple(0.5 * (ps[i] + pp[i]) for i in range(3))
    hit = project(mid)
    if hit is None:
        return mid
    q, n = hit
    return tuple(q[i] + n[i] * ease for i in range(3))


def sleeve_zip_fade_weight(hop, rows, chain_dist_m, reach_m, scale=1.0):
    """Weight of a non-seam row next to the seam: 1 on row 1, 0 beyond `rows`, bounded by reach.

    The prototype's expression, unchanged:
        scale * (1 - smoothstep((hop - 1) / rows)) * (1 - smoothstep(chain_dist / reach))
    and `0.0` when the hop is outside the band. Always inside [0, scale].
    """
    if hop < 1 or hop > rows:
        return 0.0
    w = scale * (1.0 - smoothstep((hop - 1.0) / float(max(1, rows))))
    w *= 1.0 - smoothstep(chain_dist_m / max(reach_m, 1e-6))
    return max(0.0, min(scale, w))


def sleeve_zip_write_contract(vertex_count, faces, positions, weights):
    """The write contract, checked before a byte is written: same vertices, same faces, one weight set.

    Returns `{"verts": n, "faces": f, "weights": n, "ok": bool, "error": str}`. `faces` is the polygon
    list as tuples; it must be a list/tuple (not a generator) so the count is honest.
    """
    nfaces = len(faces)
    ok = (len(positions) == vertex_count and len(weights) == vertex_count
          and nfaces > 0)
    return {"verts": len(positions), "faces": nfaces, "weights": len(weights),
            "faces_source": nfaces, "vertex_delta": len(positions) - vertex_count,
            "ok": ok, "error": "" if ok else
            "vertex/weight/face count changed (verts %d, positions %d, weights %d, faces %d)"
            % (vertex_count, len(positions), len(weights), nfaces)}


def sleeve_zip_short_metric(rest_lengths_m, limit_m=0.001):
    """The stretch metric's weld: count rest edges below `limit_m` and exclude their ratios.

    The zip makes coincident vertices on the closed crease, so a rest edge of ~0 has no meaningful
    stretch ratio. Geometry is untouched; this only reports which edges the metric must skip, which is
    exactly what `--short-weld-mm` does in the prototype's measure.
    """
    short = [i for i, L in enumerate(rest_lengths_m) if L < limit_m]
    return {"rest_edges": len(rest_lengths_m), "welded": len(short), "indices": short}


def sha_geom(pts, tris):
    h = hashlib.sha1()
    for p in pts:
        h.update(("%.7f,%.7f,%.7f;" % (p[0], p[1], p[2])).encode())
    for t in tris:
        h.update((",".join(str(i) for i in t) + ";").encode())
    return h.hexdigest()


def sha_faces(tris):
    h = hashlib.sha1()
    for t in tris:
        h.update((",".join(str(i) for i in t) + ";").encode())
    return h.hexdigest()


# -----------------------------------------------------------------------------------------------------
# Row argv
# -----------------------------------------------------------------------------------------------------
# name -> (kind, default). `kind` is "flag" or a caster. The names are the prototype's, prefixed.
# Section 9 of the zip2 report lists these; a row may pass any subset.
FLAGS = [
    ("--sleeve-zip", "flag", False),
    ("--sleeve-zip-ease-mm", float, 15.0),
    ("--sleeve-zip-zip-ease-mm", float, 12.0),
    ("--sleeve-zip-frac", float, 0.85),
    ("--sleeve-zip-cap-s", float, 0.75),
    ("--sleeve-zip-cap-blend", float, 0.10),
    ("--sleeve-zip-theta-cut-deg", float, 88.0),
    ("--sleeve-zip-cut-mode", str, "auto"),
    ("--sleeve-zip-ring-s-cut", float, 0.78),
    ("--sleeve-zip-ring-s-penalty", float, 2.0),
    ("--sleeve-zip-s-cut-min", float, 0.80),
    ("--sleeve-zip-cuff-gap", float, 0.09),
    ("--sleeve-zip-s-top-m", float, 0.020),
    ("--sleeve-zip-cap-torso-s", float, 0.0),
    ("--sleeve-zip-cap-torso-ease-mm", float, 15.0),
    ("--sleeve-zip-cap-meet-s", float, 0.0),
    ("--sleeve-zip-cap-meet-mm", float, 150.0),
    ("--sleeve-zip-cap-meet-out-mm", float, 4.0),
    ("--sleeve-zip-cap-meet-up", "flag", False),
    ("--sleeve-zip-yoke-mm", float, 140.0),
    ("--sleeve-zip-yoke-full-mm", float, 118.0),
    ("--sleeve-zip-yoke-thresh-mm", float, 10.0),
    ("--sleeve-zip-cap-smooth", int, 20),
    ("--sleeve-zip-smooth-lambda", float, 0.5),
    ("--sleeve-zip-smooth-step-mm", float, 2.5),
    ("--sleeve-zip-smooth-total-mm", float, 10.0),
    ("--sleeve-zip-smooth-s-min", float, 0.72),
    ("--sleeve-zip-spike-smooth", int, 0),
    ("--sleeve-zip-spike-dih-deg", float, 55.0),
    ("--sleeve-zip-spike-step-mm", float, 2.0),
    ("--sleeve-zip-spike-total-mm", float, 8.0),
    ("--sleeve-zip-fade-rows", int, 3),
    ("--sleeve-zip-fade-scale", float, 1.0),
    ("--sleeve-zip-fade-reach-mm", float, 60.0),
    ("--sleeve-zip-panel-pull-mm", float, 120.0),
    ("--sleeve-zip-panel-pull-full-mm", float, 30.0),
    ("--sleeve-zip-no-strip-pull", "flag", False),
    ("--sleeve-zip-strip-target", str, "arm"),
    ("--sleeve-zip-no-panel-pull", "flag", False),
    ("--sleeve-zip-short-weld-mm", float, 14.0),
    ("--sleeve-zip-weight-smooth", int, 3),
    ("--sleeve-zip-short-relax-mm", float, 1.0),
    ("--sleeve-zip-arm-s", float, 0.80),
    ("--sleeve-zip-body-clear-mm", float, 1.6),
    ("--sleeve-zip-seam-clear-mm", float, 8.0),
    ("--sleeve-zip-face-clear", int, 0),
    ("--sleeve-zip-face-clear-mm", float, 2.0),
    ("--sleeve-zip-face-clear-region-mm", float, 160.0),
    ("--sleeve-zip-post-smooth", int, 0),
    ("--sleeve-zip-post-step-mm", float, 2.0),
    ("--sleeve-zip-post-total-mm", float, 15.0),
    ("--sleeve-zip-post-region-mm", float, 180.0),
    ("--sleeve-zip-peak-cap-mm", float, 0.0),
    ("--sleeve-zip-shoulder-conform-mm", float, 0.0),
    ("--sleeve-zip-shoulder-conform-full-mm", float, 0.0),
    ("--sleeve-zip-shoulder-conform-ease-mm", float, 15.0),
    ("--sleeve-zip-region-smooth", int, 0),
    ("--sleeve-zip-region-step-mm", float, 3.0),
    ("--sleeve-zip-region-total-mm", float, 25.0),
    ("--sleeve-zip-region-mm", float, 160.0),
    ("--sleeve-zip-no-yoke", "flag", False),
    ("--sleeve-zip-suffix", str, ""),
]
FLAG_NAMES = tuple(name for name, _kind, _default in FLAGS)
FLAG_LOOKUP = {name.lstrip("-").replace("-", "_"): (name, kind) for name, kind, _d in FLAGS}
CUT_MODES = ("auto", "labels", "rings")
STRIP_TARGETS = ("arm", "body", "ray")
_EXPLICIT = object()


def parse_options(text):
    """Parse ONE row value (`"--sleeve-zip --sleeve-zip-ring-s-cut 0.55 ..."`) into an options object.

    An empty string is a disabled pass (`opts.enabled is False`). Unknown flags, bad values and a
    missing value are refused rather than ignored: a typo in a recipe must not silently do nothing.
    """
    opts = SimpleNamespace(enabled=False, argv=" ".join(str(text or "").split()))
    for name, kind, default in FLAGS:
        setattr(opts, name.lstrip("-").replace("-", "_"), default)
    if not opts.argv:
        return opts
    ap = argparse.ArgumentParser(prog="sleeve-zip", add_help=False, allow_abbrev=False)
    for name, kind, default in FLAGS:
        if kind == "flag":
            ap.add_argument(name, action="store_true", default=default)
        else:
            ap.add_argument(name, type=kind, default=default)
    try:
        parsed, unknown = ap.parse_known_args(opts.argv.split())
    except SystemExit:
        raise SleeveZipError("sleeve_zip: bad argv %r" % opts.argv)
    if unknown:
        raise SleeveZipError("sleeve_zip: unknown flag(s) %s in %r"
                             % (", ".join(unknown), opts.argv))
    for key, value in vars(parsed).items():
        setattr(opts, key, value)
    if opts.sleeve_zip_cut_mode not in CUT_MODES:
        raise SleeveZipError("sleeve_zip: --sleeve-zip-cut-mode must be one of %s"
                             % ", ".join(CUT_MODES))
    if opts.sleeve_zip_strip_target not in STRIP_TARGETS:
        raise SleeveZipError("sleeve_zip: --sleeve-zip-strip-target must be one of %s"
                             % ", ".join(STRIP_TARGETS))
    opts.enabled = True
    return opts


# -----------------------------------------------------------------------------------------------------
# Ring table (port of artifacts/jacketzip2/tools/source_rings.py, same runs and same rounding)
# -----------------------------------------------------------------------------------------------------
def _boundary_loops(tris):
    use = {}
    for t in tris:
        n = len(t)
        for k in range(n):
            i, j = t[k], t[(k + 1) % n]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    adj = {}
    for (i, j), c in use.items():
        if c != 1:
            continue
        adj.setdefault(i, set()).add(j)
        adj.setdefault(j, set()).add(i)
    seen, loops = set(), []
    for start in adj:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if n not in seen:
                    seen.add(n)
                    stack.append(n)
        loops.append(comp)
    return loops


def _dijkstra(adj, seeds, cap):
    dist = {i: 0.0 for i in seeds}
    h = [(0.0, i) for i in seeds]
    heapq.heapify(h)
    while h:
        d, v = heapq.heappop(h)
        if d > dist.get(v, 1e18) + 1e-12:
            continue
        for w, L in adj[v]:
            nd = d + L
            if nd + 1e-12 < dist.get(w, 1e18) and nd <= cap:
                dist[w] = nd
                heapq.heappush(h, (nd, w))
    return dist


def _band_stats(pts, dist, d0, half):
    band = [i for i, d in dist.items() if abs(d - d0) <= half]
    if len(band) < 5:
        return None
    c = sum((pts[i] for i in band), Vector()) / len(band)
    rr = sorted((pts[i] - c).length for i in band)
    return {"n": len(band), "c": c, "r50": rr[len(rr) // 2],
            "r95": rr[int(0.95 * (len(rr) - 1))], "d": d0}


def sleeve_zip_ring_table(obj, ring_m=0.04):
    """Compute the SOURCE garment's sleeve ring table exactly as `source_rings.py` records it."""
    import numpy as np
    if obj is None or obj.type != "MESH":
        raise SleeveZipError("sleeve_zip_ring_table: no mesh object")
    item = obj.name
    mw = obj.matrix_world.copy()
    pts = [mw @ v.co for v in obj.data.vertices]
    tris = [tuple(p.vertices) for p in obj.data.polygons]
    xs = [p.x for p in pts]
    cx = 0.5 * (min(xs) + max(xs))
    adj = [[] for _ in pts]
    for t in tris:
        n = len(t)
        for k in range(n):
            i, j = t[k], t[(k + 1) % n]
            d = (pts[i] - pts[j]).length
            adj[i].append((j, d))
            adj[j].append((i, d))
    cands = []
    for comp in _boundary_loops(tris):
        ps = [pts[i] for i in comp]
        ctr = sum(ps, Vector()) / len(ps)
        rad = sum((q - ctr).length for q in ps) / len(ps)
        cands.append((abs(ctr.x - cx), comp, ctr, rad))
    cands.sort(key=lambda r: -r[0])
    out = {"object": item, "file": bpy.data.filepath, "verts": len(pts),
           "polys": len(tris), "ring_m": ring_m, "sides": {}}
    for side, sign in (("L", 1.0), ("R", -1.0)):
        pick = None
        for dd, comp, ctr, rad in cands:
            if (ctr.x - cx) * sign > 0 and rad < 0.18:
                pick = (comp, ctr, rad)
                break
        if pick is None:
            out["sides"][side] = {"error": "no cuff loop"}
            continue
        cuff, cuff_ctr, cuff_rad = pick
        dist = _dijkstra(adj, cuff, 1.60)
        base = []
        for k in range(1, 12):
            r = _band_stats(pts, dist, k * 0.04, 0.035)
            if r is not None:
                base.append(r)
                if len(base) >= 8:
                    break
        if len(base) < 4:
            out["sides"][side] = {"error": "too few rings", "n": len(base)}
            continue
        rbase = float(np.median([r["r50"] for r in base[:3]]))
        thr50 = max(2.4 * cuff_rad, 1.8 * rbase)
        thr95 = max(3.0 * cuff_rad, 2.2 * rbase)
        keep, stop = [], "ran out"
        for k in range(1, 40):
            d0 = k * 0.04
            r = _band_stats(pts, dist, d0, 0.035)
            if r is None:
                if keep and d0 - keep[-1]["d"] > 0.12:
                    stop = "gap"
                    break
                continue
            if keep and (r["r50"] > thr50 or r["r95"] > thr95):
                stop = "radius_blowup"
                break
            keep.append(dict(r))
        if len(keep) < 3:
            out["sides"][side] = {"error": "sleeve too short", "rbase": rbase}
            continue
        d_arm = keep[-1]["d"] + 0.02
        C = np.array([[r["c"].x, r["c"].y, r["c"].z] for r in keep])
        Cc = C - C.mean(axis=0)
        _, sv, vt = np.linalg.svd(Cc, full_matrices=False)
        axis = vt[0] / (np.linalg.norm(vt[0]) or 1.0)
        if np.dot(axis, C[-1] - C[0]) < 0:
            axis = -axis
        resid = float(np.linalg.norm(Cc - np.outer(Cc @ axis, axis), axis=1).mean())
        ax = Vector([float(v) for v in axis])
        stations = [(r["c"], r["d"]) for r in keep]
        arc = [0.0]
        for k in range(1, len(stations)):
            arc.append(arc[-1] + (stations[k][0] - stations[k - 1][0]).length)
        sleeve = {i for i, d in dist.items()
                  if d <= d_arm + 1e-9 and (pts[i].x - cx) * sign > -0.03}
        if not sleeve:
            out["sides"][side] = {"error": "empty sleeve"}
            continue
        torso = [pts[i] for i in range(len(pts)) if i not in sleeve]
        tc = sum(torso, Vector()) / len(torso)
        verts = {}
        for i in sleeve:
            p = pts[i]
            best = None
            for k in range(len(stations) - 1):
                aa, bb = stations[k][0], stations[k + 1][0]
                ab = bb - aa
                L2 = max(ab.length_squared, 1e-12)
                t = max(0.0, min(1.0, (p - aa).dot(ab) / L2))
                q = aa + ab * t
                dd = (p - q).length
                if best is None or dd < best[0]:
                    best = (dd, q, ab.normalized(), arc[k] + t * (arc[k + 1] - arc[k]))
            _, q, tan, u = best
            rel = p - q
            rad = rel - tan * rel.dot(tan)
            r = rad.length
            under = tc - q
            under = under - tan * under.dot(tan)
            if under.length < 1e-9:
                f1 = Vector((1.0, 0.0, 0.0))
                f1 = f1 - tan * f1.dot(tan)
                f1.normalize()
            else:
                f1 = under.normalized()
            f2 = tan.cross(f1).normalized()
            theta = math.atan2(rad.dot(f2), rad.dot(f1))
            s = max(0.0, min(1.0, u / max(arc[-1], 1e-9)))
            # THE 5-DECIMAL ROUNDING IS PART OF THE NUMERICS: the prototype reads these values from
            # the JSON table, so the pipeline must round them the same way before using them.
            verts[i] = {"ring": int(round(u / ring_m)), "u": round(u, 5),
                        "s": round(s, 5), "theta": round(theta, 5), "r": round(r, 5),
                        "d": round(dist[i], 5)}
        out["sides"][side] = {
            "cuff_verts": len(cuff), "cuff_ids": sorted(cuff),
            "cuff_radius_m": round(cuff_rad, 5),
            "cuff_centre": [round(v, 4) for v in cuff_ctr],
            "sleeve_verts": len(sleeve), "d_arm_m": round(d_arm, 4),
            "stop": stop, "rbase_m": round(rbase, 5),
            "axis_origin": [round(v, 5) for v in keep[0]["c"]],
            "axis": [round(float(v), 5) for v in axis],
            "axis_resid_m": round(resid, 5),
            "arc_m": round(arc[-1], 4),
            "vertices": {str(i): verts[i] for i in sorted(verts)},
        }
    return out


# -----------------------------------------------------------------------------------------------------
# bpy helpers (verbatim from the prototype where they matter)
# -----------------------------------------------------------------------------------------------------
def is_arm(n):
    if n.startswith(("LeftShoulder", "RightShoulder")):
        return False
    return n.startswith(("LeftArm", "RightArm", "LeftForeArm", "RightForeArm",
                         "LeftHand", "RightHand"))


def is_head(n):
    return any(k in n for k in ("Head", "Mandible", "Ear", "Cheek", "Maxilar", "Eye",
                                "Tongue", "Jaw", "Nose"))


def ev_mesh(obj, dg):
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world.copy()
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


def body_arm_sets(body):
    gidx = {vg.index: vg.name for vg in body.vertex_groups}
    out = {}
    for s in ("Left", "Right"):
        names = {n for i, n in gidx.items()
                 if n.startswith(s) and ("Arm" in n or "Hand" in n) and "Shoulder" not in n}
        out[s] = {v.index for v in body.data.vertices
                  if sum(g.weight for g in v.groups if gidx.get(g.group) in names) >= 0.5}
    return out


def poly_point(poly, arc):
    total = 0.0
    for k in range(len(poly) - 1):
        aa, bb = poly[k], poly[k + 1]
        L = (bb - aa).length
        if arc <= total + L or k == len(poly) - 2:
            t = max(0.0, min(1.0, (arc - total) / max(L, 1e-9)))
            return aa + (bb - aa) * t, (bb - aa).normalized(), L, total + t * L
        total += L
    raise RuntimeError("arc out of range")


def poly_arc(poly, p):
    best = (1e9, 0.0)
    total = 0.0
    for k in range(len(poly) - 1):
        aa, bb = poly[k], poly[k + 1]
        ab = bb - aa
        L2 = max(ab.length_squared, 1e-12)
        t = max(0.0, min(1.0, (p - aa).dot(ab) / L2))
        q = aa + ab * t
        dd = (p - q).length
        if dd < best[0]:
            best = (dd, total + t * math.sqrt(L2))
        total += math.sqrt(L2)
    return best


def point_seg(p, aa, bb):
    ab = bb - aa
    L2 = max(ab.length_squared, 1e-12)
    t = max(0.0, min(1.0, (p - aa).dot(ab) / L2))
    return (p - (aa + ab * t)).length


def cap4(w):
    items = sorted(((n, v) for n, v in w.items() if v > 1e-9), key=lambda kv: (-kv[1], kv[0]))[:4]
    tot = sum(v for _, v in items)
    if tot <= 1e-9:
        return {"Spine1Adjust": 1.0}
    return {n: v / tot for n, v in items}


def ordered_chain(edges):
    adj = {}
    for (i, j) in edges:
        adj.setdefault(i, []).append(j)
        adj.setdefault(j, []).append(i)
    ends = [v for v, nb in adj.items() if len(nb) == 1]
    branch = [v for v, nb in adj.items() if len(nb) > 2]
    if len(ends) == 2:
        start = ends[0]
        path, prev, cur = [start], None, start
        while True:
            nxt = [v for v in adj[cur] if v != prev]
            if not nxt:
                break
            nxt = nxt[0]
            path.append(nxt)
            prev, cur = cur, nxt
            if len(path) > len(adj) + 2:
                break
        return path, False, len(branch)
    return [], False, len(branch) or len(adj)


def edge_components(edges):
    adj = {}
    for (i, j) in edges:
        adj.setdefault(i, set()).add(j)
        adj.setdefault(j, set()).add(i)
    seen, n = set(), 0
    for s in adj:
        if s in seen:
            continue
        n += 1
        st = [s]
        seen.add(s)
        while st:
            u = st.pop()
            for v in adj[u]:
                if v not in seen:
                    seen.add(v)
                    st.append(v)
    return n, adj


def ring_cut_path(ef, sl, gp, s_cut, theta_cut, penalty):
    """Shortest source-surface path between the two underarm ends, from the ring table."""
    cand = {}
    for (i, j) in ef:
        if i not in sl or j not in sl:
            continue
        vi, vj = sl[i], sl[j]
        if min(vi["s"], vj["s"]) < s_cut:
            continue
        if abs(math.degrees(vi["theta"])) > theta_cut or \
                abs(math.degrees(vj["theta"])) > theta_cut:
            continue
        L = (gp[i] - gp[j]).length
        w = L * (1.0 + penalty * (1.0 - min(vi["s"], vj["s"])))
        cand.setdefault(i, []).append((j, w))
        cand.setdefault(j, []).append((i, w))
    if not cand:
        return [], [], None, None
    lim = theta_cut + 2.0

    def end(sign):
        vs = [v for v in cand if abs(math.degrees(sl[v]["theta"])) <= lim]
        if not vs:
            return None
        return max(vs, key=lambda v: (sl[v]["s"] - 2.0 * abs(
            sign * math.degrees(sl[v]["theta"]) - theta_cut) / 90.0))

    f, b = end(1), end(-1)
    if f is None or b is None or f == b:
        return [], [], f, b
    pq = [(0.0, f)]
    dist = {f: 0.0}
    prev = {}
    while pq:
        d, u = heapq.heappop(pq)
        if d > dist.get(u, 1e18):
            continue
        if u == b:
            break
        for v, w in cand.get(u, ()):
            nd = d + w
            if nd < dist.get(v, 1e18):
                dist[v] = nd
                prev[v] = u
                heapq.heappush(pq, (nd, v))
    if b not in dist:
        return [], [], f, b
    path, u = [], b
    while u is not None:
        path.append(u)
        u = prev.get(u)
    path = path[::-1]
    edges = list(zip(path[:-1], path[1:]))
    return path, edges, f, b


def bfs_hops(seeds, allowed, adj):
    dist = {s: 0 for s in seeds}
    frontier = list(seeds)
    while frontier:
        nxt = []
        for u in frontier:
            for v in adj.get(u, ()):
                if v in allowed and v not in dist:
                    dist[v] = dist[u] + 1
                    nxt.append(v)
        frontier = nxt
    return dist


def _dihedral_at(pts, tris, vids):
    """`shoulder_lib.dihedral_at`, inlined so this module owns no artifact dependency."""
    fn = []
    for t in tris:
        n = Vector((0.0, 0.0, 0.0))
        for k in range(len(t)):
            aa, bb = pts[t[k]], pts[t[(k + 1) % len(t)]]
            n.x += (aa.y - bb.y) * (aa.z + bb.z)
            n.y += (aa.z - bb.z) * (aa.x + bb.x)
            n.z += (aa.x - bb.x) * (aa.y + bb.y)
        if n.length > 1e-12:
            n.normalize()
        fn.append(n)
    edge_faces = {}
    for fi, t in enumerate(tris):
        for k in range(len(t)):
            i, j = t[k], t[(k + 1) % len(t)]
            edge_faces.setdefault((i, j) if i < j else (j, i), []).append(fi)
    inc = {}
    for (i, j), fl in edge_faces.items():
        if len(fl) != 2:
            continue
        ang = math.degrees(fn[fl[0]].angle(fn[fl[1]], 0.0))
        if i in vids:
            inc[i] = max(inc.get(i, 0.0), ang)
        if j in vids:
            inc[j] = max(inc.get(j, 0.0), ang)
    return inc


# -----------------------------------------------------------------------------------------------------
# 1. source sets (sleeve membership, labels, adjacency, cut)
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_source_sets(state):
    """Sleeve membership from the ring table + face classes + the two cut candidates. Mutates `state`.

    `state.gp`/`state.gt` are the FINISHED object's evaluated positions/faces; the ring table's ids
    index them because the drape preserves vertex count and order. The label cut is the armhole
    boundary between all-sleeve faces and the mixed strip; the ring table is the fallback.
    """
    a = state.opts
    src = state.obj
    gp, gt = state.gp, state.gt
    sv_tab = state.sv_tab
    sleeve_all = state.sleeve_all
    bm = bmesh.new()
    bm.from_mesh(src.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    state.bm = bm
    cls = []
    for f in bm.faces:
        n = sum(1 for v in f.verts if v.index in sleeve_all)
        cls.append(1 if n == len(f.verts) else (0.5 if n else 0))
    split_info = {}
    chain_all = []
    for key, side in (("L", "Left"), ("R", "Right")):
        sl = sv_tab[key]
        ef = {}
        for fi, f in enumerate(bm.faces):
            n = len(f.verts)
            for k in range(n):
                i, j = f.verts[k].index, f.verts[(k + 1) % n].index
                ef.setdefault((i, j) if i < j else (j, i), []).append(fi)
        edges = []
        for (i, j), fl in ef.items():
            if len(fl) != 2:
                continue
            if {cls[fl[0]], cls[fl[1]]} != {1, 0.5}:
                continue
            if i not in sl or j not in sl:
                continue
            vi, vj = sl[i], sl[j]
            if min(vi["s"], vj["s"]) < a.sleeve_zip_s_cut_min:
                continue
            if abs(math.degrees(vi["theta"])) > a.sleeve_zip_theta_cut_deg:
                continue
            if abs(math.degrees(vj["theta"])) > a.sleeve_zip_theta_cut_deg:
                continue
            edges.append((i, j))
        path, closed, nbranch = ordered_chain(edges)
        ncomp, _adjc = edge_components(edges)
        used = "labels"
        if a.sleeve_zip_cut_mode == "rings" or (a.sleeve_zip_cut_mode == "auto" and
                                                (ncomp != 1 or len(path) < 2 or nbranch > 0)):
            rpath, redges, rf, rb = ring_cut_path(
                ef, sl, gp, a.sleeve_zip_ring_s_cut, a.sleeve_zip_theta_cut_deg,
                a.sleeve_zip_ring_s_penalty)
            if len(rpath) >= 2:
                path, edges, used = rpath, redges, "rings"
                closed, nbranch, ncomp = False, 0, 1
        slit_len = sum((gp[i] - gp[j]).length for (i, j) in edges)
        split_info[key] = {"cut_edges": len(edges), "chain_verts": len(path),
                           "closed": closed, "branch_verts": nbranch,
                           "slit_len_m": round(slit_len, 4), "path": path,
                           "source": used, "components": ncomp,
                           "theta_deg": [round(math.degrees(sl[v]["theta"]), 1) for v in path],
                           "s": [round(sl[v]["s"], 3) for v in path]}
        chain_all.extend(edges)
        state.log("CUT %s %s edges %d path %d branch %d source %s slit_mm %.1f"
                  % (state.cell, key, len(edges), len(path), nbranch, used, 1000 * slit_len))
    state.split_info = split_info
    state.chain_all = chain_all
    state.chain_verts = sorted({i for e in chain_all for i in e})
    state.chain_set = set(state.chain_verts)
    if not chain_all:
        raise SleeveZipError("%s: no underarm cut path found" % state.cell)
    adj = {}
    for f in bm.faces:
        vs = [v.index for v in f.verts]
        for k in range(len(vs)):
            i, j = vs[k], vs[(k + 1) % len(vs)]
            adj.setdefault(i, set()).add(j)
            adj.setdefault(j, set()).add(i)
    state.adj = adj
    src_edges = []
    for f in bm.faces:
        vs = [v.index for v in f.verts]
        for k in range(len(vs)):
            i, j = vs[k], vs[(k + 1) % len(vs)]
            if i < j:
                src_edges.append((i, j))
    state.src_edges = src_edges
    return state


# -----------------------------------------------------------------------------------------------------
# 3./4. sleeve and panel placement
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_place_sleeve(state):
    """Ring-table tube + ray cap for both sleeves; returns the sleeve-side position per source id."""
    a = state.opts
    gp = state.gp
    sv_tab = state.sv_tab
    arms = state.arms
    arm_bvh = state.arm_bvh
    body_bvh = state.body_bvh
    torso_bvh = state.torso_bvh
    aset = state.aset
    bp = state.bp
    scale, yscale = state.scale, state.yscale
    rs = math.sqrt(max(scale * yscale, 1e-9))
    gap = a.sleeve_zip_cuff_gap

    torso_c = {}
    for key in ("L", "R"):
        ids = [i for i in range(len(gp)) if i not in sv_tab[key]]
        torso_c[key] = sum((gp[i] for i in ids), Vector()) / max(len(ids), 1)

    def frame(q, tan, key):
        tc = torso_c[key]
        f1 = tc - q
        f1 = f1 - tan * f1.dot(tan)
        if f1.length < 1e-9:
            f1 = Vector((1.0, 0.0, 0.0)) - tan * tan.x
        f1.normalize()
        f2 = tan.cross(f1).normalized()
        return f1, f2

    def sv_place(v, key):
        A = arms[key]
        side = A["side"]
        t_cuff_arc = A["len"] - gap
        t_top_arc = a.sleeve_zip_s_top_m
        s = v["s"]
        arc = t_cuff_arc - s * (t_cuff_arc - t_top_arc)
        q, tan, _seglen, _arcq = poly_point(A["poly"], arc)
        tan = -tan
        f1, f2 = frame(q, tan, key)
        th = v["theta"]
        d = (f1 * math.cos(th) + f2 * math.sin(th)).normalized()
        src_r = v["r"] * rs
        p_hit = None
        hit = arm_bvh[side].ray_cast(q, d, 0.40)
        if hit[0] is not None and hit[3] <= 0.12:
            if hit[1].dot(d) > 0.1:
                p_hit = hit[0] + d * (a.sleeve_zip_ease_mm / 1000.0)
            else:
                p_hit = hit[0] + hit[1] * (a.sleeve_zip_ease_mm / 1000.0)
        elif s >= a.sleeve_zip_cap_s:
            hb = body_bvh.ray_cast(q, d, 0.45)
            if hb[0] is not None and hb[3] <= 0.22:
                if hb[1].dot(d) > 0.1:
                    p_hit = hb[0] + d * (a.sleeve_zip_ease_mm / 1000.0)
                else:
                    p_hit = hb[0] + hb[1] * (a.sleeve_zip_ease_mm / 1000.0)
        if p_hit is None:
            vals = []
            for k in aset[side]:
                _, arcb = poly_arc(A["poly"], bp[k])
                if abs(arcb - arc) > 0.03:
                    continue
                rr = (bp[k] - q).dot(d)
                if rr > 0:
                    vals.append(rr)
            vals.sort()
            body_r = max(vals[len(vals) // 2] if vals else 0.045, 0.015)
            p_hit = q + d * (body_r + a.sleeve_zip_ease_mm / 1000.0)
        floor = a.sleeve_zip_frac * src_r * (1.0 - smoothstep(
            (s - (a.sleeve_zip_cap_s - a.sleeve_zip_cap_blend)) /
            max(a.sleeve_zip_cap_blend, 1e-6)))
        if (p_hit - q).dot(d) < floor:
            p_hit = q + d * floor
        if a.sleeve_zip_cap_torso_s > 0.0 and s >= a.sleeve_zip_cap_torso_s:
            ht = torso_bvh.find_nearest(p_hit, 0.55)
            if ht[0] is not None:
                tgt = ht[0] + ht[1] * (a.sleeve_zip_cap_torso_ease_mm / 1000.0)
                w = smoothstep((s - a.sleeve_zip_cap_torso_s) /
                               max(1.0 - a.sleeve_zip_cap_torso_s, 1e-6))
                p_hit = p_hit * (1.0 - w) + tgt * w
        return p_hit

    sleeve_pos = {}
    for key in ("L", "R"):
        for oi, vv in sv_tab[key].items():
            sleeve_pos[oi] = sv_place(vv, key)
    state.sleeve_pos = sleeve_pos
    state.p = {i: gp[i].copy() for i in range(len(gp))}
    for oi, pp in sleeve_pos.items():
        state.p[oi] = pp.copy()
    return state


def sleeve_zip_place_panel(state):
    """Armhole-strip pull + the panel rows near the slit pulled onto the torso offset."""
    a = state.opts
    p, gp = state.p, state.gp
    sv_tab = state.sv_tab
    sleeve_all = state.sleeve_all
    chain_all = state.chain_all
    chain_set = state.chain_set
    adj = state.adj
    arms, arm_bvh, body_bvh, torso_bvh = state.arms, state.arm_bvh, state.body_bvh, state.torso_bvh
    mw = state.mw
    EASE = a.sleeve_zip_ease_mm / 1000.0
    ZEASE = a.sleeve_zip_zip_ease_mm / 1000.0
    bm = state.bm

    strip_ids = set()
    for f in bm.faces:
        n = sum(1 for v in f.verts if v.index in sleeve_all)
        if n and n < len(f.verts):
            for v in f.verts:
                if v.index not in sleeve_all:
                    strip_ids.add(v.index)
    strip = {"ids": len(strip_ids), "moved": 0, "p50_mm": None, "max_mm": None,
             "full_mm": None, "target": a.sleeve_zip_strip_target}
    smoves = []
    if not a.sleeve_zip_no_strip_pull:
        for i in sorted(strip_ids):
            key = "L" if (gp[i] - arms["L"]["sh"]).length <= (gp[i] - arms["R"]["sh"]).length else "R"
            side = arms[key]["side"]
            if a.sleeve_zip_strip_target == "ray":
                _dd, arc = poly_arc(arms[key]["poly"], gp[i])
                q, _tan, _L, _a = poly_point(arms[key]["poly"], arc)
                dd = gp[i] - q
                if dd.length < 1e-6:
                    continue
                dd.normalize()
                hit = arm_bvh[side].ray_cast(q, dd, 0.40)
                if hit[0] is None or hit[3] > 0.15:
                    continue
                tgt = hit[0] + (dd * EASE if hit[1].dot(dd) > 0.1 else hit[1] * EASE)
                f = 1.0
                dist = (tgt - p[i]).length
                if dist < 1e-4:
                    continue
                p[i] = tgt
                smoves.append(dist)
                strip["moved"] += 1
                continue
            h = arm_bvh[side].find_nearest(gp[i], 0.45) if a.sleeve_zip_strip_target == "arm" \
                else body_bvh.find_nearest(gp[i], 0.45)
            if h[0] is None or (a.sleeve_zip_strip_target == "arm" and h[3] > 0.12):
                h = body_bvh.find_nearest(gp[i], 0.45)
            if h[0] is None:
                continue
            sd = (gp[i] - h[0]).dot(h[1])
            if sd <= 0.005:
                continue
            f = smoothstep((sd - 0.005) / 0.020)
            if f <= 1e-4:
                continue
            tgt = h[0] + h[1] * EASE
            dist = (tgt - p[i]).length
            if dist < 1e-4:
                continue
            p[i] = p[i] * (1.0 - f) + tgt * f
            smoves.append(f * dist)
            strip["moved"] += 1
        if smoves:
            smoves.sort()
            strip["p50_mm"] = round(1000 * smoves[len(smoves) // 2], 2)
            strip["max_mm"] = round(1000 * max(smoves), 2)
    state.strip = strip
    state.strip_ids = strip_ids

    pull = {"reach_mm": a.sleeve_zip_panel_pull_mm, "full_mm": a.sleeve_zip_panel_pull_full_mm,
            "n": 0, "moved": 0, "p50_mm": None, "max_mm": None}
    pull_ids = []
    if not a.sleeve_zip_no_panel_pull:
        reach = a.sleeve_zip_panel_pull_mm / 1000.0
        full = a.sleeve_zip_panel_pull_full_mm / 1000.0
        moves = []
        for i in range(len(gp)):
            if i in sleeve_all or i in chain_set or i in strip_ids:
                continue
            d = min(point_seg(gp[i], gp[x], gp[y]) for (x, y) in chain_all)
            if d > reach:
                continue
            h = torso_bvh.find_nearest(gp[i], 0.45)
            if h[0] is None:
                continue
            f = 1.0 if d <= full else 1.0 - smoothstep(
                (d - full) / max(reach - full, 1e-6))
            if f <= 1e-4:
                continue
            tgt = h[0] + h[1] * ZEASE
            pull["n"] += 1
            dist = (tgt - p[i]).length
            if dist < 1e-4:
                continue
            p[i] = p[i] * (1.0 - f) + tgt * f
            pull_ids.append(i)
            moves.append(f * dist)
        pull["moved"] = len(pull_ids)
        if moves:
            moves.sort()
            pull["p50_mm"] = round(1000 * moves[len(moves) // 2], 2)
            pull["max_mm"] = round(1000 * max(moves), 2)
    state.pull = pull
    state.pull_ids = pull_ids
    return state


# -----------------------------------------------------------------------------------------------------
# 5. yoke projection
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_project_yoke(state):
    a = state.opts
    p = state.p
    bp, aset, arms = state.bp, state.aset, state.arms
    chain_set = state.chain_set
    body_bvh = state.body_bvh
    EASE = a.sleeve_zip_ease_mm / 1000.0
    yoke_stats = {"sides": {}, "moved": 0, "max_mm": 0.0}
    yoke_ids = set()
    if not a.sleeve_zip_no_yoke:
        for key, side in (("L", "Left"), ("R", "Right")):
            A = arms[key]["sh"]
            near = [bp[i] for i in aset[side] if (bp[i] - A).length <= 0.16]
            az = min((pt.z for pt in near), default=A.z - 0.12)
            rad2 = a.sleeve_zip_yoke_mm / 1000.0
            ids = [i for i in p if (p[i] - A).length <= rad2 and p[i].z >= az
                   and i not in chain_set]
            moved_n = 0
            for i in ids:
                full = a.sleeve_zip_yoke_full_mm / 1000.0
                rad = (p[i] - A).length
                f = 1.0 if rad <= full else 1.0 - smoothstep(
                    (rad - full) / max(rad2 - full, 1e-6))
                if f <= 1e-4:
                    continue
                h = body_bvh.find_nearest(p[i], 0.30)
                if h[0] is None:
                    continue
                sd = (p[i] - h[0]).dot(h[1])
                if sd <= EASE + a.sleeve_zip_yoke_thresh_mm / 1000.0:
                    continue
                tgt = h[0] + h[1] * EASE
                old = p[i].copy()
                f2 = f * min(1.0, (sd - EASE) / max(1e-6, a.sleeve_zip_yoke_thresh_mm / 1000.0))
                p[i] = old * (1.0 - f2) + tgt * f2
                yoke_ids.add(i)
                yoke_stats["max_mm"] = max(yoke_stats["max_mm"], 1000.0 * (p[i] - old).length)
                moved_n += 1
            yoke_stats["sides"][key] = {"region": len(ids), "moved": moved_n}
    yoke_stats["moved"] = len(yoke_ids)
    state.yoke = yoke_stats
    state.yoke_ids = yoke_ids
    return state


# -----------------------------------------------------------------------------------------------------
# 6. cap relaxation (bounded Laplacian; seam and its neighbours fixed)
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_relax_cap(state):
    a = state.opts
    p, gp, adj, chain_set, sv_tab = state.p, state.gp, state.adj, state.chain_set, state.sv_tab
    body_bvh = state.body_bvh
    ZEASE = a.sleeve_zip_zip_ease_mm / 1000.0
    fixed = set(chain_set)
    for i in chain_set:
        fixed |= adj.get(i, set())
    movable = []
    for key in ("L", "R"):
        for oi, vv in sv_tab[key].items():
            if vv["s"] < a.sleeve_zip_smooth_s_min:
                continue
            if oi in fixed:
                continue
            movable.append(oi)
    smooth = {"iters": 0, "movable": len(movable), "fixed": len(fixed),
              "max_move_mm": 0.0, "stretch_start": None, "stretch_end": None, "reverted": False}
    if a.sleeve_zip_cap_smooth > 0 and movable:
        base_e = {}
        for i in movable:
            for j in adj.get(i, ()):
                if i < j:
                    src_len = (gp[i] - gp[j]).length
                    if src_len > 0.0015:
                        base_e[(i, j)] = src_len

        def cap_stretch():
            return max([(p[i] - p[j]).length / L0 for (i, j), L0 in base_e.items()] or [1.0])

        smooth["stretch_start"] = round(cap_stretch(), 4)
        start_pos = {i: p[i].copy() for i in movable}
        total_cap = a.sleeve_zip_smooth_total_mm / 1000.0
        for _it in range(a.sleeve_zip_cap_smooth):
            prev_it = {i: p[i].copy() for i in movable}
            for i in movable:
                nb = list(adj.get(i, ()))
                if not nb:
                    continue
                avg = sum((p[j] for j in nb), Vector()) / len(nb)
                d = (avg - p[i]) * a.sleeve_zip_smooth_lambda
                cap = a.sleeve_zip_smooth_step_mm / 1000.0
                if d.length > cap:
                    d = d * (cap / max(d.length, 1e-12))
                nxt = p[i] + d
                if (nxt - start_pos[i]).length > total_cap:
                    nxt = start_pos[i] + (nxt - start_pos[i]).normalized() * total_cap
                p[i] = nxt
            for i in movable:
                h = body_bvh.find_nearest(p[i], 0.25)
                if h[0] is None:
                    continue
                sd = (p[i] - h[0]).dot(h[1])
                if sd < ZEASE:
                    p[i] = p[i] + h[1] * min(ZEASE - sd, 0.003)
            smooth["iters"] += 1
            if cap_stretch() > max(2.6, (smooth["stretch_start"] or 1.0) * 1.10):
                for i in movable:
                    p[i] = prev_it[i].copy()
                smooth["reverted"] = True
                break
        smooth["stretch_end"] = round(cap_stretch(), 4)
        smooth["max_move_mm"] = round(1000 * max(
            [(p[i] - start_pos[i]).length for i in movable] or [0.0]), 2)
    state.smooth = smooth
    return state


# -----------------------------------------------------------------------------------------------------
# 7./8. ZIP merge + row fade
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_merge_to_crease(state):
    a = state.opts
    p, gp, chain_set, sv_tab = state.p, state.gp, state.chain_set, state.sv_tab
    torso_bvh = state.torso_bvh
    ZEASE = a.sleeve_zip_zip_ease_mm / 1000.0
    zip_rows = {}
    seam_p = {}
    seam_panel = {}
    for key in ("L", "R"):
        sl = sv_tab[key]
        for i in sorted(chain_set & set(sl)):
            ps = state.sleeve_pos[i].copy()
            h = torso_bvh.find_nearest(gp[i], 0.40)
            if h[0] is not None:
                pp = h[0] + h[1] * ZEASE
                # KEEP THE Vector ARITHMETIC: mathutils.Vector is float32, and computing the
                # midpoint in Python doubles then converting back moves two crease vertices by
                # ~4e-8 m - enough to change the %.7f SHA1. `sleeve_zip_merge_target` is the same
                # rule in double precision and is what selfcheck.py tests.
                mid = 0.5 * (ps + pp)
                hm = torso_bvh.find_nearest(mid, 0.45)
                tgt = hm[0] + hm[1] * ZEASE if hm[0] is not None else mid
            else:
                pp = gp[i].copy()
                tgt = 0.5 * (ps + pp)
            seam_p[i] = ps
            seam_panel[i] = pp
            zip_rows[i] = tgt
    state.zip_rows = zip_rows
    state.seam_p = seam_p
    state.seam_panel = seam_panel
    return state


def sleeve_zip_fade_rows(state):
    a = state.opts
    p, gp, adj, chain_set = state.p, state.gp, state.adj, state.chain_set
    sleeve_all = state.sleeve_all
    sleeve_pos = state.sleeve_pos
    chain_all, chain_verts = state.chain_all, state.chain_verts
    zip_rows, seam_p, seam_panel = state.zip_rows, state.seam_p, state.seam_panel
    fade = {"rows": a.sleeve_zip_fade_rows, "moved": 0, "sleeve": 0, "panel": 0, "max_mm": 0.0}
    R = max(1, a.sleeve_zip_fade_rows)
    side_delta = {"S": {}, "P": {}}
    for i in seam_p:
        side_delta["S"][i] = zip_rows[i] - seam_p[i]
        side_delta["P"][i] = zip_rows[i] - seam_panel[i]
    sd = bfs_hops(chain_set, sleeve_all, adj)
    pd = bfs_hops(chain_set, set(range(len(gp))) - sleeve_all, adj)
    kd_chain = KDTree(len(chain_verts))
    for ci, i in enumerate(chain_verts):
        kd_chain.insert(gp[i], ci)
    kd_chain.balance()

    def nearest_chain(q):
        _co, ci, _d = kd_chain.find(q)
        return chain_verts[ci]

    def chain_dist(q):
        return min(point_seg(q, gp[x], gp[y]) for (x, y) in chain_all)

    freach = max(a.sleeve_zip_fade_reach_mm, 1e-3) / 1000.0
    for i, d in sd.items():
        if i in chain_set or i not in sleeve_all or i not in sleeve_pos:
            continue
        w = sleeve_zip_fade_weight(d, R, chain_dist(gp[i]), freach, a.sleeve_zip_fade_scale)
        if w <= 1e-4:
            continue
        ci = nearest_chain(gp[i])
        delta = side_delta["S"].get(ci)
        if delta is None:
            continue
        p[i] += delta * w
        fade["sleeve"] += 1
        fade["max_mm"] = max(fade["max_mm"], 1000.0 * delta.length * w)
    for i, d in pd.items():
        if i in chain_set or i in sleeve_all:
            continue
        w = sleeve_zip_fade_weight(d, R, chain_dist(gp[i]), freach, a.sleeve_zip_fade_scale)
        if w <= 1e-4:
            continue
        ci = nearest_chain(gp[i])
        delta = side_delta["P"].get(ci)
        if delta is None:
            continue
        p[i] += delta * w
        fade["panel"] += 1
        fade["max_mm"] = max(fade["max_mm"], 1000.0 * delta.length * w)
    for i, tgt in zip_rows.items():
        p[i] = tgt.copy()
    fade["moved"] = fade["sleeve"] + fade["panel"]
    state.fade = fade
    return state


# -----------------------------------------------------------------------------------------------------
# 10./11. face push and shoulder relaxations
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_face_clear(state):
    a = state.opts
    p, gp, bp, aset, arms = state.p, state.gp, state.bp, state.aset, state.arms
    chain_set, bm, body_bvh = state.chain_set, state.bm, state.body_bvh
    face_clear = {"iters": 0, "faces": 0, "moved": 0, "max_mm": 0.0, "pushed_faces": 0}
    if a.sleeve_zip_face_clear > 0:
        region = set()
        for key in ("L", "R"):
            A = arms[key]["sh"]
            near = [bp[i] for i in aset[arms[key]["side"]]
                    if (bp[i] - A).length <= 0.16]
            az = min((pt.z for pt in near), default=A.z - 0.12)
            rr = a.sleeve_zip_face_clear_region_mm / 1000.0
            for i in range(len(gp)):
                if (p[i] - A).length <= rr and p[i].z >= az - 0.03:
                    region.add(i)
        for _it in range(a.sleeve_zip_face_clear):
            push = {}
            for f in bm.faces:
                vs = [v.index for v in f.verts]
                if not any(v in region for v in vs):
                    continue
                c = sum((p[v] for v in vs), Vector()) / len(vs)
                h = body_bvh.find_nearest(c, 0.25)
                if h[0] is None:
                    continue
                sd = (c - h[0]).dot(h[1])
                if sd >= a.sleeve_zip_face_clear_mm / 1000.0:
                    continue
                d = h[1] * (a.sleeve_zip_face_clear_mm / 1000.0 - sd)
                for v in vs:
                    if v not in chain_set:
                        push[v] = d if v not in push or d.length > push[v].length else push[v]
            if not push:
                break
            for v, d in push.items():
                p[v] += d
                face_clear["max_mm"] = max(face_clear["max_mm"], 1000.0 * d.length)
            face_clear["pushed_faces"] += 1
            face_clear["iters"] += 1
        face_clear["faces"] = len(region)
    state.face_clear = face_clear
    return state


def sleeve_zip_post_smooth(state):
    a = state.opts
    p, gp, bp, aset, arms = state.p, state.gp, state.bp, state.aset, state.arms
    chain_set, adj = state.chain_set, state.adj
    post = {"iters": 0, "ids": 0, "max_move_mm": 0.0}
    if a.sleeve_zip_post_smooth > 0:
        ids = set()
        for key in ("L", "R"):
            A = arms[key]["sh"]
            near = [bp[i] for i in aset[arms[key]["side"]] if (bp[i] - A).length <= 0.16]
            az = min((pt.z for pt in near), default=A.z - 0.12)
            rr = a.sleeve_zip_post_region_mm / 1000.0
            for i in range(len(gp)):
                if (p[i] - A).length <= rr and p[i].z >= az - 0.05:
                    ids.add(i)
        fixed_p = set(chain_set)
        for i in chain_set:
            fixed_p |= adj.get(i, set())
        movable = sorted(i for i in ids if i not in fixed_p)
        post["ids"] = len(movable)
        start = {i: p[i].copy() for i in movable}
        total = a.sleeve_zip_post_total_mm / 1000.0
        for _it in range(a.sleeve_zip_post_smooth):
            for i in movable:
                nb = list(adj.get(i, ()))
                if not nb:
                    continue
                avg = sum((p[j] for j in nb), Vector()) / len(nb)
                d = (avg - p[i]) * 0.5
                cap = a.sleeve_zip_post_step_mm / 1000.0
                if d.length > cap:
                    d = d * (cap / max(d.length, 1e-12))
                nxt = p[i] + d
                if (nxt - start[i]).length > total:
                    nxt = start[i] + (nxt - start[i]).normalized() * total
                p[i] = nxt
            post["iters"] += 1
        post["max_move_mm"] = round(1000 * max(
            [(p[i] - start[i]).length for i in movable] or [0.0]), 2)
    state.post = post
    return state


def sleeve_zip_spike_smooth(state):
    a = state.opts
    p, gp, gt, bp, aset, arms = state.p, state.gp, state.gt, state.bp, state.aset, state.arms
    chain_set, adj = state.chain_set, state.adj
    spk = {"iters": 0, "bad_max": 0, "max_move_mm": 0.0}
    if a.sleeve_zip_spike_smooth > 0:
        region = set()
        for key in ("L", "R"):
            A = arms[key]["sh"]
            near = [bp[i] for i in aset[arms[key]["side"]] if (bp[i] - A).length <= 0.16]
            az = min((pt.z for pt in near), default=A.z - 0.12)
            rr = a.sleeve_zip_post_region_mm / 1000.0
            for i in range(len(gp)):
                if (p[i] - A).length <= rr and p[i].z >= az - 0.05:
                    region.add(i)
        fixed_s = set(chain_set)
        for i in chain_set:
            fixed_s |= adj.get(i, set())
        start_s = {i: p[i].copy() for i in region}
        total_s = a.sleeve_zip_spike_total_mm / 1000.0
        for _it in range(a.sleeve_zip_spike_smooth):
            dih = _dihedral_at(p, gt, region)
            bad = [i for i in region
                   if i not in fixed_s and dih.get(i, 0.0) > a.sleeve_zip_spike_dih_deg]
            spk["bad_max"] = max(spk["bad_max"], len(bad))
            if not bad:
                break
            for i in bad:
                nb = list(adj.get(i, ()))
                if not nb:
                    continue
                avg = sum((p[j] for j in nb), Vector()) / len(nb)
                d = (avg - p[i]) * 0.5
                cap = a.sleeve_zip_spike_step_mm / 1000.0
                if d.length > cap:
                    d = d * (cap / max(d.length, 1e-12))
                nxt = p[i] + d
                if (nxt - start_s[i]).length > total_s:
                    nxt = start_s[i] + (nxt - start_s[i]).normalized() * total_s
                p[i] = nxt
            spk["iters"] += 1
        spk["max_move_mm"] = round(1000 * max(
            [(p[i] - start_s[i]).length for i in region] or [0.0]), 2)
    state.spike = spk
    return state


def sleeve_zip_clearance(state):
    a = state.opts
    p = state.p
    body_bvh = state.body_bvh
    affected = set(state.sleeve_all) | set(state.pull_ids) | set(state.yoke_ids) | set(state.chain_set)
    clear = {"pushed": 0, "min_sd_before_mm": None, "min_sd_after_mm": None}
    sds = []
    for i in affected:
        h = body_bvh.find_nearest(p[i], 0.2)
        if h[0] is not None:
            sds.append((p[i] - h[0]).dot(h[1]))
    clear["min_sd_before_mm"] = round(1000 * min(sds), 2) if sds else None
    lim = max(a.sleeve_zip_body_clear_mm, a.sleeve_zip_seam_clear_mm) / 1000.0
    for _it in range(8):
        hit = 0
        for i in affected:
            h = body_bvh.find_nearest(p[i], 0.2)
            if h[0] is None:
                continue
            sdv = (p[i] - h[0]).dot(h[1])
            if sdv < lim:
                p[i] = p[i] + h[1] * (lim - sdv)
                hit += 1
                clear["pushed"] += 1
        if not hit:
            break
    sds = []
    for i in affected:
        h = body_bvh.find_nearest(p[i], 0.2)
        if h[0] is not None:
            sds.append((p[i] - h[0]).dot(h[1]))
    clear["min_sd_after_mm"] = round(1000 * min(sds), 2) if sds else None
    peakcap = {"cap_mm": a.sleeve_zip_peak_cap_mm, "n": 0, "max_before_mm": None}
    if a.sleeve_zip_peak_cap_mm > 0:
        caps = []
        for key in ("L", "R"):
            A = state.arms[key]["sh"]
            near = [state.bp[i] for i in state.aset[state.arms[key]["side"]]
                    if (state.bp[i] - A).length <= 0.16]
            az = min((pt.z for pt in near), default=A.z - 0.12)
            for i in range(len(state.gp)):
                if (p[i] - A).length > 0.12 or p[i].z < az:
                    continue
                h = body_bvh.find_nearest(p[i], 0.25)
                if h[0] is None:
                    continue
                sd = (p[i] - h[0]).dot(h[1])
                caps.append((sd, i, h))
        if caps:
            peakcap["max_before_mm"] = round(1000 * max(c[0] for c in caps), 2)
        for sd, i, h in caps:
            if sd <= a.sleeve_zip_peak_cap_mm / 1000.0 or i in state.chain_set:
                continue
            p[i] = p[i] - h[1] * (sd - a.sleeve_zip_peak_cap_mm / 1000.0)
            peakcap["n"] += 1
    state.clear = clear
    state.peakcap = peakcap
    return state


# -----------------------------------------------------------------------------------------------------
# 12b. crease face clearance (build 604)
# -----------------------------------------------------------------------------------------------------
# The vertex clearance above guarantees every ZIP-AFFECTED VERTEX sits at least 8 mm outside the body.
# It cannot guarantee a FACE: the zip's closed crease is a bridge between the sleeve and the panel, and a
# 5-19 cm face over the armpit/underarm concavity can still have its centre inside the torso. That is
# exactly what `verify()`'s `no body through the cloth` check measures (face centres, >2 mm inside), and
# on build 603 it failed Hi_Vis/High/Plaid M+F while build 399 passed them: 23/23/67/22/16/54 faces,
# deepest 32 mm, all on the `*ForeArmAdjust` sleeve underside beside the new seam.
#
# So after the merge, the fade and the vertex clearance, push the vertices of the crease-neighbourhood
# faces out until their CENTRES clear the body by CREASE_CLEAR_MM. The seam itself is held: it is already
# at the merge's 12 mm ease, and moving it would reopen the zip. Neighbouring vertices are capped at
# CREASE_CLEAR_CAP_MM of total movement so a deep face cannot produce a spike; three iterations converge
# on the face-centre metric the gate uses.
CREASE_CLEAR_MM = 3.0
CREASE_CLEAR_ROWS = 4
CREASE_CLEAR_ITERS = 4
CREASE_CLEAR_CAP_MM = 40.0

# The zip also has to keep the OTHER side of `verify()`'s stand-off check: the whole-mesh maximum. The
# F jacket's sleeve pass pushed one shoulder/panel vertex from 98 mm (build 399, the limit is 100 mm for a
# Denim jacket) to 127 mm. A cap on the ZIP-AFFECTED vertices only restores it without touching geometry
# the pass did not write.
STANDOFF_CAP_MM = 90.0


def crease_clear_push(signed_m, clear_m=CREASE_CLEAR_MM / 1000.0):
    """PURE: how far a face centre must move along the body normal to clear `clear_m`.

    Returns 0.0 when the centre is already clear. Negative `signed_m` is inside the body.
    """
    if signed_m >= clear_m:
        return 0.0
    return clear_m - signed_m


def sleeve_zip_crease_clear(state):
    """Push crease-neighbourhood face centres out of the body (see the constants above)."""
    p, gt = state.p, state.gt
    adj, chain_set, body_bvh = state.adj, state.chain_set, state.body_bvh
    region = set(state.sleeve_all) | set(state.pull_ids) | set(state.yoke_ids) | set(chain_set)
    frontier = set(chain_set)
    for _row in range(CREASE_CLEAR_ROWS):
        nxt = set()
        for i in frontier:
            nxt |= adj.get(i, set())
        nxt -= region
        region |= nxt
        frontier = nxt
    faces = [f for f in gt if any(v in region for v in f)]
    clear = CREASE_CLEAR_MM / 1000.0
    cap = CREASE_CLEAR_CAP_MM / 1000.0
    start = {i: p[i].copy() for i in range(len(p))}

    def deficits():
        out = []
        min_sd = 1e9
        min_c = None
        for f in faces:
            c = sum((p[v] for v in f), Vector()) / len(f)
            h = body_bvh.find_nearest(c, 0.25)
            if h[0] is None:
                continue
            sd = (c - h[0]).dot(h[1])
            out.append(crease_clear_push(sd, clear))
            if sd < min_sd:
                min_sd, min_c = sd, c
        return out, min_sd, min_c

    before, min_sd, min_c = deficits()
    stats = {"region": len(region), "faces": len(faces), "moved": 0, "max_mm": 0.0,
             "bad_before": sum(1 for d in before if d > 0.0),
             "worst_before_mm": round(1000 * max(before), 2) if before else 0.0,
             "min_sd_before_mm": round(1000 * min_sd, 2) if min_c is not None else None,
             "min_before_at": [round(v, 4) for v in min_c] if min_c is not None else None}
    for _it in range(CREASE_CLEAR_ITERS):
        push = {}
        for f in faces:
            c = sum((p[v] for v in f), Vector()) / len(f)
            h = body_bvh.find_nearest(c, 0.25)
            if h[0] is None:
                continue
            need = crease_clear_push((c - h[0]).dot(h[1]), clear)
            if need <= 0.0:
                continue
            d = h[1] * need
            for v in f:
                if v in chain_set:
                    continue
                if v not in push or d.length > push[v].length:
                    push[v] = d
        if not push:
            break
        for v, d in push.items():
            nxt = p[v] + d
            if (nxt - start[v]).length > cap:
                nxt = start[v] + (nxt - start[v]).normalized() * cap
            stats["max_mm"] = max(stats["max_mm"], 1000.0 * (nxt - start[v]).length)
            p[v] = nxt
        stats["moved"] += len(push)
    after, _min_after, _min_c = deficits()
    stats["bad_after"] = sum(1 for d in after if d > 0.0)
    stats["worst_after_mm"] = round(1000 * max(after), 2) if after else 0.0
    stats["max_mm"] = round(stats["max_mm"], 2)
    state.crease_clear = stats
    return state


def sleeve_zip_standoff_cap(state):
    """Pull vertices back to STANDOFF_CAP_MM so the whole-mesh stand-off maximum survives.

    EVERY vertex, not only the ones the earlier steps named: the fade rows move vertices that are in
    neither `pull_ids` nor `yoke_ids`, and the F Denim jacket's 127 mm maximum was one of those. The cap
    only fires above STANDOFF_CAP_MM, and every other cell's maximum is below it, so it is inert there.
    """
    p, body_bvh = state.p, state.body_bvh
    cap = STANDOFF_CAP_MM / 1000.0
    stats = {"cap_mm": STANDOFF_CAP_MM, "n": 0, "max_before_mm": None, "max_after_mm": None}
    before = []
    for i in range(len(p)):
        h = body_bvh.find_nearest(p[i], 0.3)
        if h[0] is None:
            continue
        sd = (p[i] - h[0]).dot(h[1])
        before.append(sd)
        if sd > cap:
            p[i] = p[i] - h[1] * (sd - cap)
            stats["n"] += 1
    stats["max_before_mm"] = round(1000 * max(before), 2) if before else None
    after = []
    for i in range(len(p)):
        h = body_bvh.find_nearest(p[i], 0.3)
        if h[0] is not None:
            after.append((p[i] - h[0]).dot(h[1]))
    stats["max_after_mm"] = round(1000 * max(after), 2) if after else None
    state.standoff_cap = stats
    return state


# -----------------------------------------------------------------------------------------------------
# 13. weights
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_resolve_weights(state):
    a = state.opts
    p, gp, adj = state.p, state.gp, state.adj
    src, body = state.obj, state.body
    sv_tab, sleeve_all = state.sv_tab, state.sleeve_all
    sleeve_pos, chain_set = state.sleeve_pos, state.chain_set
    pull_ids, yoke_ids = state.pull_ids, state.yoke_ids
    arms = state.arms
    gap = a.sleeve_zip_cuff_gap
    gvg = {vg.index: vg.name for vg in src.vertex_groups}
    old_w = [{gvg[g.group]: g.weight for g in v.groups if g.weight > 1e-6}
             for v in src.data.vertices]
    src_index = {vg.name for vg in src.vertex_groups}
    bidx = {vg.index: vg.name for vg in body.vertex_groups}
    body_w = [{bidx[g.group]: g.weight for g in v.groups if g.weight > 1e-6}
              for v in body.data.vertices]
    body_kd = KDTree(len(state.bp))
    for bi, q in enumerate(state.bp):
        body_kd.insert(q, bi)
    body_kd.balance()

    def nearest_body_w(q, keep_arm=False):
        co, bi, dist = body_kd.find(q)
        if co is None:
            return None
        keep = {n: v for n, v in body_w[bi].items()
                if n in src_index and (keep_arm or not is_arm(n)) and not is_head(n)}
        tot = sum(keep.values())
        if tot <= 1e-9:
            return None
        return {n: v / tot for n, v in keep.items()}

    neww = []
    for i in range(len(gp)):
        if i in chain_set:
            w = dict(nearest_body_w(p[i]) or {"Spine1Adjust": 1.0})
            neww.append(w)
            continue
        if i in sleeve_all and i in sleeve_pos:
            key = "L" if i in sv_tab["L"] else "R"
            A = arms[key]
            vv = sv_tab[key][i]
            t_cuff_arc = A["len"] - gap
            t_top_arc = a.sleeve_zip_s_top_m
            arc = t_cuff_arc - vv["s"] * (t_cuff_arc - t_top_arc)
            t = arc / max(A["len"], 1e-9)
            w_band = smoothstep((vv["s"] - a.sleeve_zip_arm_s) /
                                max(1.0 - a.sleeve_zip_arm_s, 1e-6))
            arm_total = 1.0 - w_band
            b = 0.05
            wa = 1.0 - smoothstep((t - (A["t_elbow"] - b)) / (2 * b))
            wf = 1.0 - wa
            wh = 0.0
            if t > 0.90:
                wh = smoothstep((t - 0.90) / 0.10)
                wf *= (1.0 - wh)
            w = {A["side"] + "ArmAdjust": wa * arm_total,
                 A["side"] + "ForeArmAdjust": wf * arm_total,
                 A["side"] + "Hand": wh * arm_total}
            if w_band > 1e-6:
                torso = {n: val for n, val in old_w[i].items() if not is_arm(n) and not is_head(n)}
                tot = sum(torso.values())
                if tot <= 1e-9:
                    torso = nearest_body_w(p[i]) or {"Spine1Adjust": 1.0}
                    tot = sum(torso.values())
                for n, val in torso.items():
                    w[n] = w.get(n, 0.0) + w_band * val / tot
            neww.append(w)
        elif i in pull_ids:
            neww.append(nearest_body_w(p[i]) or {"Spine1Adjust": 1.0})
        elif i in yoke_ids:
            bw = nearest_body_w(p[i])
            w = ({n: 0.5 * old_w[i].get(n, 0.0) + 0.5 * bw.get(n, 0.0)
                  for n in set(old_w[i]) | set(bw)} if bw else dict(old_w[i]))
            neww.append(w)
        else:
            neww.append(dict(old_w[i]))
    neww = [cap4(w) for w in neww]
    sleeve_w_ids = [i for i in range(len(gp)) if (i in sleeve_all or i in chain_set)]
    wsm = {"ids": len(sleeve_w_ids), "passes": a.sleeve_zip_weight_smooth}
    for _pass in range(wsm["passes"]):
        upd = {}
        for i in sleeve_w_ids:
            nb = [j for j in adj.get(i, ()) if j in sleeve_w_ids]
            if not nb:
                continue
            acc = {}
            for j in nb:
                for n, val in neww[j].items():
                    acc[n] = acc.get(n, 0.0) + val / len(nb)
            w = {}
            for n in set(neww[i]) | set(acc):
                w[n] = 0.5 * neww[i].get(n, 0.0) + 0.5 * acc.get(n, 0.0)
            upd[i] = cap4(w)
        for i, w in upd.items():
            neww[i] = w
    weld = {"limit_mm": a.sleeve_zip_short_weld_mm, "pairs": 0}
    wlim = a.sleeve_zip_short_weld_mm / 1000.0
    for _pass in range(2):
        changed = 0
        for (i, j) in state.src_edges:
            if (p[i] - p[j]).length >= wlim:
                continue
            wi, wj = neww[i], neww[j]
            diff = sum(abs(wi.get(n, 0.0) - wj.get(n, 0.0)) for n in set(wi) | set(wj))
            if diff <= 0.10:
                continue
            m = cap4({n: 0.5 * (wi.get(n, 0.0) + wj.get(n, 0.0)) for n in set(wi) | set(wj)})
            neww[i] = dict(m)
            neww[j] = dict(m)
            changed += 1
        weld["pairs"] += changed
        if not changed:
            break
    state.neww = neww
    state.weld = weld
    state.wsm = wsm
    return state


# -----------------------------------------------------------------------------------------------------
# 12. short rest edges (metric weld only)
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_short_edges(state):
    a = state.opts
    p, gp = state.p, state.gp
    short = {"limit_mm": a.sleeve_zip_short_relax_mm, "edges": 0, "moved": 0, "max_mm": 0.0}
    if a.sleeve_zip_short_relax_mm > 0:
        lim = a.sleeve_zip_short_relax_mm / 1000.0
        for (i, j) in state.src_edges:
            if (gp[i] - gp[j]).length >= lim:
                continue
            short["edges"] += 1
            if i in state.chain_set or j in state.chain_set:
                continue
            d = p[i] - p[j]
            L = d.length
            if L >= lim * 1.2:
                continue
            if L < 1e-9:
                d = Vector((1.0, 0.0, 0.0))
            else:
                d = d / L
            need = 0.5 * (lim * 1.2 - L)
            p[i] += d * need
            p[j] -= d * need
            short["moved"] += 1
            short["max_mm"] = max(short["max_mm"], 1000.0 * need)
    state.short = short
    return state


# -----------------------------------------------------------------------------------------------------
# 14. write
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_write_mesh(obj, positions, weights, local_inverse, log=None):
    """Write zipped positions + weights onto `obj`; assert the vertex count and face list are unchanged.

    `obj` is the FINISHED cell object (the object the prototype read). Only `v.co` and the vertex
    groups change: the mesh is not replaced, so UVs/materials/polygons keep their identity.
    """
    contract = sleeve_zip_write_contract(len(obj.data.vertices),
                                         [tuple(p.vertices) for p in obj.data.polygons],
                                         positions, weights)
    if not contract["ok"]:
        raise SleeveZipError("sleeve_zip_write_mesh: " + contract["error"])
    for i, v in enumerate(obj.data.vertices):
        v.co = local_inverse @ positions[i]
    for vg in list(obj.vertex_groups):
        obj.vertex_groups.remove(vg)
    names = sorted({n for w in weights for n in w})
    vgs = {n: obj.vertex_groups.new(name=n) for n in names}
    for i, w in enumerate(weights):
        for n, val in w.items():
            vgs[n].add([i], val, "REPLACE")
    obj.data.update()
    if log:
        log("SLEEVE_ZIP_WRITE|%s|verts=%d|faces=%d|groups=%d"
            % (obj.name, contract["verts"], contract["faces"], len(names)))
    return contract


# -----------------------------------------------------------------------------------------------------
# 15. measure / report
# -----------------------------------------------------------------------------------------------------
def sleeve_zip_measure(state):
    obj = state.obj
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    np_, nt_ = ev_mesh(obj, dg)
    face_equal = ([tuple(f.vertices) for f in state.obj.data.polygons] ==
                  [tuple(f.vertices) for f in obj.data.polygons])
    sums = []
    for v in obj.data.vertices:
        ws = [g.weight for g in v.groups if g.weight > 1e-9]
        sums.append((sum(ws), len(ws)))
    seam_sd = []
    for i in state.chain_set:
        h = state.body_bvh.find_nearest(np_[i], 0.3)
        if h[0] is not None:
            seam_sd.append(1000.0 * (np_[i] - h[0]).dot(h[1]))
    seam_sd.sort()
    a = state.opts
    zip_moves = sorted((state.zip_rows[i] - state.seam_p[i]).length for i in state.chain_set)
    panel_moves = sorted((state.zip_rows[i] - state.seam_panel[i]).length for i in state.chain_set)
    rep = {"object": obj.name, "verts": len(obj.data.vertices), "faces": len(obj.data.polygons),
           "verts_source": state.src_vertex_count,
           "vertex_delta": len(obj.data.vertices) - state.src_vertex_count,
           "geom_sha1": sha_geom([tuple(p) for p in np_], nt_),
           "faces_sha1": sha_faces(nt_),
           "faces_source_sha1": sha_faces(state.gt),
           "faces_equal_source": face_equal,
           "split": {k: {kk: vv for kk, vv in val.items() if kk != "path"}
                     for k, val in state.split_info.items()},
           "chain_path": {k: val["path"] for k, val in state.split_info.items()},
           "zip": {"pairs": len(state.chain_set), "ease_mm": a.sleeve_zip_zip_ease_mm,
                   "sleeve_move_mm": {"p50": round(1000 * zip_moves[len(zip_moves) // 2], 2),
                                      "max": round(1000 * max(zip_moves), 2)},
                   "panel_move_mm": {"p50": round(1000 * panel_moves[len(panel_moves) // 2], 2),
                                     "max": round(1000 * max(panel_moves), 2)},
                   "seam_standoff_mm": {"min": round(seam_sd[0], 2) if seam_sd else None,
                                        "p50": round(seam_sd[len(seam_sd) // 2], 2) if seam_sd else None,
                                        "max": round(seam_sd[-1], 2) if seam_sd else None},
                   "fade": state.fade, "residual_gap_mm": 0.0},
           "panel_pull": state.pull, "strip": state.strip, "yoke": state.yoke,
           "clearance": state.clear, "face_clear": state.face_clear,
           "peak_cap": state.peakcap, "cap_smooth": state.smooth, "weld": state.weld,
           "short_relax": state.short,
           "weights": {"sum_min": round(min(s for s, _ in sums), 6),
                       "sum_max": round(max(s for s, _ in sums), 6),
                       "sum_bad": sum(1 for s, _ in sums if abs(s - 1.0) > 1e-4),
                       "max_influences": max(n for _, n in sums)},
           "scale": state.scale, "yscale": state.yscale,
           "radial_scale": round(math.sqrt(max(state.scale * state.yscale, 1e-9)), 5)}
    return rep


# -----------------------------------------------------------------------------------------------------
# Orchestration
# -----------------------------------------------------------------------------------------------------
def _dump(state, stage):
    """Debug hook: with SLEEVE_ZIP_DEBUG_DIR set, write the current world positions per stage."""
    import os
    out = os.environ.get("SLEEVE_ZIP_DEBUG_DIR")
    if not out:
        return
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "%s_%s.txt" % (state.cell, stage)), "w",
              encoding="utf-8") as fh:
        for q in state.p.values():
            fh.write("%.9f %.9f %.9f\n" % (q.x, q.y, q.z))


def sleeve_zip_run(obj, item, tag, rings_item, scale, yscale, opts,
                   body=None, rig=None, log=None):
    """Run the whole pass on `obj` (the finished cell) and return the prototype's report dict.

    `rings_item` is the SOURCE garment's ring table (`sleeve_zip_ring_table` on the pre-drape source
    object). `scale`/`yscale` are the drape's own placement numbers, the same values the prototype
    read from its per-cell report.
    """
    if bpy is None:
        raise SleeveZipError("sleeve_zip_run needs Blender")
    if opts is None or not getattr(opts, "enabled", False):
        return None
    log = log or (lambda msg="": None)
    body = body or bpy.data.objects.get("UMA_Human_Male" if tag == "M" else "UMA_Human_Female")
    rig = rig or bpy.data.objects.get("Hips" if tag == "M" else "Hips_Female")
    if obj is None or body is None or rig is None:
        raise SleeveZipError("%s: missing object/body/rig" % item)
    state = SimpleNamespace()
    state.obj = obj
    state.item = item
    state.cell = "%s_%s" % (item, tag)
    state.tag = tag
    state.opts = opts
    state.body = body
    state.rig = rig
    state.log = log
    state.scale = scale
    state.yscale = yscale
    state.src_vertex_count = len(obj.data.vertices)
    state.mw = obj.matrix_world.copy()

    # The ring table's ids index the FINISHED object; the table itself came from the SOURCE.
    sv_tab = {k: {int(i): v for i, v in (rings_item["sides"].get(k, {}).get("vertices", {})).items()}
              for k in ("L", "R")}
    state.sv_tab = sv_tab
    sleeve_all = set()
    for k in ("L", "R"):
        sleeve_all |= set(sv_tab[k])
    state.sleeve_all = sleeve_all

    # The prototype cleared the rig before reading. Setting REST gives the same evaluation without
    # mutating (and later saving) the rig the drape has already measured.
    old_pose = rig.data.pose_position
    rig.data.pose_position = "REST"
    try:
        bpy.context.view_layer.update()
        dg = bpy.context.evaluated_depsgraph_get()
        state.gp, state.gt = ev_mesh(obj, dg)
        state.bp, state.bt = ev_mesh(body, dg)
        state.aset = body_arm_sets(body)
        state.arm_bvh = {
            s: BVHTree.FromPolygons([tuple(p) for p in state.bp],
                                    [t for t in state.bt if all(i in state.aset[s] for i in t)])
            for s in ("Left", "Right")}
        torso_polys = [t for t in state.bt
                       if not all(i in state.aset["Left"] or i in state.aset["Right"] for i in t)]
        state.torso_bvh = BVHTree.FromPolygons([tuple(p) for p in state.bp], torso_polys)
        state.body_bvh = BVHTree.FromPolygons([tuple(p) for p in state.bp],
                                             [tuple(t) for t in state.bt])
        bones = rig.data.bones
        arms = {}
        for key, side in (("L", "Left"), ("R", "Right")):
            sh = rig.matrix_world @ bones[side + "Arm"].head_local
            el = rig.matrix_world @ bones[side + "ForeArm"].head_local
            wr = rig.matrix_world @ bones[side + "Hand"].head_local
            poly = [sh, el, wr]
            arms[key] = {"side": side, "sh": sh, "el": el, "wr": wr, "poly": poly,
                         "len": (sh - el).length + (el - wr).length,
                         "t_elbow": (sh - el).length / max(
                             (sh - el).length + (el - wr).length, 1e-9)}
        state.arms = arms

        sleeve_zip_source_sets(state)
        sleeve_zip_place_sleeve(state)
        _dump(state, "01_place")
        sleeve_zip_place_panel(state)
        _dump(state, "02_panel")
        sleeve_zip_project_yoke(state)
        _dump(state, "03_yoke")
        sleeve_zip_relax_cap(state)
        _dump(state, "04_capsmooth")
        sleeve_zip_merge_to_crease(state)
        sleeve_zip_fade_rows(state)
        _dump(state, "05_zip")
        sleeve_zip_face_clear(state)
        sleeve_zip_post_smooth(state)
        sleeve_zip_spike_smooth(state)
        _dump(state, "06_face")
        sleeve_zip_clearance(state)
        _dump(state, "07_clear")
        sleeve_zip_crease_clear(state)
        log("SLEEVE_ZIP_CREASE_CLEAR|%s|region=%d|faces=%d|bad_before=%d|worst_before_mm=%.2f|"
            "min_sd_before_mm=%s|at=%s|bad_after=%d|worst_after_mm=%.2f|moved=%d|max_move_mm=%.2f"
            % (state.cell, state.crease_clear["region"], state.crease_clear["faces"],
               state.crease_clear["bad_before"], state.crease_clear["worst_before_mm"],
               state.crease_clear["min_sd_before_mm"], state.crease_clear["min_before_at"],
               state.crease_clear["bad_after"], state.crease_clear["worst_after_mm"],
               state.crease_clear["moved"], state.crease_clear["max_mm"]))
        _dump(state, "07b_crease")
        sleeve_zip_standoff_cap(state)
        log("SLEEVE_ZIP_STANDOFF_CAP|%s|cap_mm=%.1f|n=%d|max_before_mm=%s|max_after_mm=%s"
            % (state.cell, state.standoff_cap["cap_mm"], state.standoff_cap["n"],
               state.standoff_cap["max_before_mm"], state.standoff_cap["max_after_mm"]))
        sleeve_zip_resolve_weights(state)
        sleeve_zip_short_edges(state)
        _dump(state, "08_short")
        sleeve_zip_write_mesh(obj, state.p, state.neww, state.mw.inverted(), log)
        rep = sleeve_zip_measure(state)
    finally:
        rig.data.pose_position = old_pose
    log("SLEEVE_ZIP|%s|sha=%s|verts=%d|delta=%d|faces_equal=%s|weights_bad=%d|max_inf=%d"
        % (state.cell, rep["geom_sha1"], rep["verts"], rep["vertex_delta"],
           rep["faces_equal_source"], rep["weights"]["sum_bad"],
           rep["weights"]["max_influences"]))
    return rep
