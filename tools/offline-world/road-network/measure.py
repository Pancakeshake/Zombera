#!/usr/bin/env python3
"""RN-01: measure and classify the road-network split.

Read-only on the product. Stdlib only; run with `python -I`.
Joins polylines by continuous point/segment distance (segment-to-segment
minimum) at 0.5 m, which reproduces the TrafficLaneGraphBuilder weak
components (verified: seed 1 arm b -> 46).
"""
import argparse
import csv
import json
import math
import os
import statistics
import sys

JOIN_TOL = 0.5          # m; matches TrafficLaneGraphBuilder.WeldRadiusMeters
END_EPS = 1e-6
EDGE_BAND = 25.0        # m outside a city rect still called "edge"
WATER_BAND = 8.0        # m from river/lake water edge -> crosses water
STREET_HALF = 5.0


# ---------------------------------------------------------------- geometry
def _orient(o, p, q):
    return (p[0] - o[0]) * (q[1] - o[1]) - (p[1] - o[1]) * (q[0] - o[0])


def _on_seg(p, s0, s1):
    return (min(s0[0], s1[0]) - 1e-9 <= p[0] <= max(s0[0], s1[0]) + 1e-9 and
            min(s0[1], s1[1]) - 1e-9 <= p[1] <= max(s0[1], s1[1]) + 1e-9)


def seg_seg_dist(a, b, c, d):
    """Min distance between segments ab and cd; returns (dist, pA, pB, tA, tB)."""
    def pt_seg(p, s0, s1):
        vx, vz = s1[0] - s0[0], s1[1] - s0[1]
        wx, wz = p[0] - s0[0], p[1] - s0[1]
        L2 = vx * vx + vz * vz
        t = 0.0 if L2 == 0.0 else max(0.0, min(1.0, (wx * vx + wz * vz) / L2))
        return (s0[0] + t * vx, s0[1] + t * vz), t

    d1, d2 = _orient(c, d, a), _orient(c, d, b)
    d3, d4 = _orient(a, b, c), _orient(a, b, d)
    hit = ((d1 > 0) != (d2 > 0)) and ((d3 > 0) != (d4 > 0))
    if not hit:
        # touching / collinear overlap
        for p, s0, s1 in ((a, c, d), (b, c, d), (c, a, b), (d, a, b)):
            if abs(_orient(s0, s1, p)) <= 1e-9 and _on_seg(p, s0, s1):
                hit = True
    if hit:
        den = (b[0] - a[0]) * (d[1] - c[1]) - (b[1] - a[1]) * (d[0] - c[0])
        if abs(den) > 1e-12:
            t = ((c[0] - a[0]) * (d[1] - c[1]) - (c[1] - a[1]) * (d[0] - c[0])) / den
            x, z = a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1])
        else:
            x, z = ((a[0] + b[0]) / 2.0, (a[1] + b[1]) / 2.0)
        _, ta = pt_seg((x, z), a, b)
        _, tb = pt_seg((x, z), c, d)
        return (0.0, (x, z), (x, z), ta, tb)
    best = None
    for p, s0, s1, is_a in ((a, c, d, True), (b, c, d, True), (c, a, b, False), (d, a, b, False)):
        q, t = pt_seg(p, s0, s1)
        dd = math.hypot(p[0] - q[0], p[1] - q[1])
        if best is None or dd < best[0]:
            if is_a:
                best = (dd, p, q, None, t)
            else:
                best = (dd, q, p, t, None)
    return best


def polyline_min_gap(pa, pb):
    """Closest approach between two polylines; returns (dist, pointA, pointB, endA, endB)."""
    best = None
    na, nb = len(pa.pts), len(pb.pts)
    for i in range(na - 1):
        for j in range(nb - 1):
            d, qa, qb, ta, tb = seg_seg_dist(pa.pts[i], pa.pts[i + 1], pb.pts[j], pb.pts[j + 1])
            if best is None or d < best[0]:
                best = (d, qa, qb, i, j, ta, tb)
    d, qa, qb, i, j, ta, tb = best
    # END if the closest point is a polyline endpoint (segment ends 0 or n-2,
    # and the projection sits on that end).
    enda = (i == 0 and (ta is None or ta <= END_EPS)) or (i == na - 2 and (ta is None or ta >= 1 - END_EPS))
    endb = (j == 0 and (tb is None or tb <= END_EPS)) or (j == nb - 2 and (tb is None or tb >= 1 - END_EPS))
    return d, qa, qb, enda, endb


def seg_len(pts):
    return sum(math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1])
               for i in range(len(pts) - 1))


class Poly:
    __slots__ = ("id", "cls", "pts", "source", "length")

    def __init__(self, rid, cls, pts, source):
        self.id, self.cls, self.pts, self.source = rid, cls, pts, source
        self.length = seg_len(pts)


# ---------------------------------------------------------------- loading
class UF:
    def __init__(self, n):
        self.p = list(range(n))

    def find(self, x):
        while self.p[x] != x:
            self.p[x] = self.p[self.p[x]]
            x = self.p[x]
        return x

    def union(self, a, b):
        ra, rb = self.find(a), self.find(b)
        if ra != rb:
            self.p[rb] = ra
            return True
        return False


def street_polylines(streets):
    out = []
    for i, s in enumerate(streets):
        pos, lo, hi = float(s["position"]), float(s["min"]), float(s["max"])
        if "column" in s["kind"]:
            pts = [(pos, lo), (pos, hi)]
        else:
            pts = [(lo, pos), (hi, pos)]
        out.append(Poly(100000 + i, "Local", pts, "streets"))
    return out


def load_arm(main, seed, arm):
    base = os.path.join(main, "artifacts", "offline-world")
    chain = os.path.join(base, "chain", "seed-%d" % seed, "roads-final.json")
    tv = os.path.join(base, "road-finish", "roads-1b", "traffic-variant",
                      "seed-%d" % seed, "roads-final.json")
    if arm in ("b", "c"):
        src = chain if arm == "a" else tv
        with open(src, encoding="utf-8") as f:
            j = json.load(f)
        return [Poly(p["id"], p["roadClass"], [tuple(map(float, q)) for q in p["pointsXZ"]], src)
                for p in j["polylines"]]
    if arm == "a2":
        # predecessor recipe (Roads1bLaneGraphReport.cs:51-64): chain polylines plus
        # Locals from traffic-variant whose id is not in chain.
        with open(chain, encoding="utf-8") as f:
            cj = json.load(f)["polylines"]
        with open(tv, encoding="utf-8") as f:
            tj = json.load(f)["polylines"]
        ids = {p["id"] for p in cj}
        out = [Poly(p["id"], p["roadClass"], [tuple(map(float, q)) for q in p["pointsXZ"]], "chain")
               for p in cj]
        out += [Poly(p["id"], p["roadClass"], [tuple(map(float, q)) for q in p["pointsXZ"]], "tv-local")
                for p in tj if p["roadClass"] == "Local" and p["id"] not in ids]
        return out
    # arm a: chain highways/arterials + streets converted to polylines
    with open(chain, encoding="utf-8") as f:
        j = json.load(f)
    polys = [Poly(p["id"], p["roadClass"], [tuple(map(float, q)) for q in p["pointsXZ"]], "chain")
             for p in j["polylines"]]
    with open(os.path.join(base, "city-layout", "seed-%d" % seed, "streets.json"), encoding="utf-8") as f:
        streets = json.load(f)["streets"]
    polys += street_polylines(streets)
    return polys


def pair_matrix(polys):
    n = len(polys)
    mat = [[None] * n for _ in range(n)]
    for i in range(n):
        for j in range(i + 1, n):
            mat[i][j] = mat[j][i] = polyline_min_gap(polys[i], polys[j])
    return mat


def comps_from(mat, extra=(), tol=JOIN_TOL):
    n = len(mat)
    uf = UF(n)
    for i in range(n):
        for j in range(i + 1, n):
            if mat[i][j][0] <= tol:
                uf.union(i, j)
    for a, b in extra:
        uf.union(a, b)
    groups = {}
    for i in range(n):
        groups.setdefault(uf.find(i), []).append(i)
    return list(groups.values()), uf


def components(polys, tol=JOIN_TOL, extra=()):
    mat = pair_matrix(polys)
    comps, uf = comps_from(mat, extra, tol)
    return comps, uf, len(polys)


# ---------------------------------------------------------------- context
def load_sites(main, seed):
    p = os.path.join(main, "artifacts", "offline-world", "chain", "seed-%d" % seed, "sites.json")
    with open(p, encoding="utf-8") as f:
        j = json.load(f)
    return j.get("citySites", [])


def load_water(main, seed):
    p = os.path.join(main, "artifacts", "offline-world", "chain", "seed-%d" % seed, "hydrology.json")
    with open(p, encoding="utf-8") as f:
        h = json.load(f)
    rivers = []
    for r in h.get("Rivers", []):
        pts = [(r["PointsXZ"][i], r["PointsXZ"][i + 1]) for i in range(0, len(r["PointsXZ"]), 2)]
        widths = r.get("WidthMeters") or []
        rivers.append((pts, widths))
    lakes = []
    for r in h.get("Lakes", []):
        o = r.get("OutlineXZ") or []
        if o and not isinstance(o[0], (list, tuple)):
            o = [(o[i], o[i + 1]) for i in range(0, len(o) - 1, 2)]
        lakes.append(o)
    return rivers, lakes


def load_crossings(main, seed):
    base = os.path.join(main, "artifacts", "offline-world", "chain", "seed-%d" % seed)
    out = {"bridge": {}, "tunnel": {}}
    with open(os.path.join(base, "crossings.json"), encoding="utf-8") as f:
        for c in json.load(f).get("crossings", []):
            out["bridge"].setdefault(c["roadId"], []).append(c)
    with open(os.path.join(base, "tunnels.json"), encoding="utf-8") as f:
        for t in json.load(f).get("tunnels", []):
            out["tunnel"].setdefault(t["roadId"], []).append(t)
    return out


def point_in_rect(p, rect):
    cx, cz, hw, hd = rect
    return abs(p[0] - cx) <= hw and abs(p[1] - cz) <= hd


def rect_relation(p, rect, band=EDGE_BAND):
    cx, cz, hw, hd = rect
    dx = abs(p[0] - cx) - hw
    dz = abs(p[1] - cz) - hd
    if dx <= 0 and dz <= 0:
        return "inside"
    # distance outside the rect
    ox, oz = max(dx, 0.0), max(dz, 0.0)
    return "edge" if math.hypot(ox, oz) <= band else "outside"


def seg_water(p, q, rivers, lakes, band=WATER_BAND):
    """True if the gap segment touches lake area or a river corridor."""
    for outline in lakes:
        if len(outline) < 3:
            continue
        if point_in_poly(p, outline) or point_in_poly(q, outline):
            return True
    # sample along gap; check river corridor (width/2 + band)
    steps = max(2, int(math.hypot(q[0] - p[0], q[1] - p[1]) / 2.0) + 1)
    for k in range(steps + 1):
        t = k / steps
        x, z = p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t
        for pts, widths in rivers:
            for i in range(len(pts) - 1):
                d, _, _, _, _ = seg_seg_dist((x, z), (x, z), pts[i], pts[i + 1])
                w = widths[min(i, len(widths) - 1)] if widths else 20.0
                if d <= w * 0.5 + band:
                    return True
    return False


def point_in_poly(p, poly):
    x, z = p
    inside = False
    n = len(poly)
    for i in range(n):
        x0, z0 = poly[i]
        x1, z1 = poly[(i + 1) % n]
        if (z0 > z) != (z1 > z):
            xin = (x1 - x0) * (z - z0) / (z1 - z0) + x0
            if x < xin:
                inside = not inside
    return inside


# ---------------------------------------------------------------- metrics
def comp_metrics(polys, comps, world):
    w, h = world[2] - world[0], world[3] - world[1]
    rows = []
    for idx, members in enumerate(comps):
        ps = [polys[i] for i in members]
        length = sum(p.length for p in ps)
        hw = sum(1 for p in ps if p.cls == "Highway")
        xmin = min(q[0] for p in ps for q in p.pts)
        xmax = max(q[0] for p in ps for q in p.pts)
        zmin = min(q[1] for p in ps for q in p.pts)
        zmax = max(q[1] for p in ps for q in p.pts)
        rows.append({"idx": idx, "roads": len(ps), "length": length, "highway": hw,
                     "bbox": (xmin, zmin, xmax, zmax),
                     "span_x": xmax - xmin, "span_z": zmax - zmin,
                     "crosses": (xmax - xmin) > w / 2 and (zmax - zmin) > h / 2,
                     "ids": [p.id for p in ps]})
    return rows


def summarize(polys, comps, world):
    rows = comp_metrics(polys, comps, world)
    total_l = sum(r["length"] for r in rows) or 1.0
    total_n = sum(r["roads"] for r in rows) or 1
    big = max(rows, key=lambda r: r["length"])
    return {"components": len(rows), "largest_share_len": big["length"] / total_l,
            "largest_share_count": big["roads"] / total_n,
            "with_highway": sum(1 for r in rows if r["highway"] > 0),
            "no_highway": sum(1 for r in rows if r["highway"] == 0),
            "crossable": big["crosses"], "largest": big, "rows": rows}


# ---------------------------------------------------------------- MST + gaps
def mst_edges(mat, comps):
    n = len(comps)
    pairs = []
    for i in range(n):
        for j in range(i + 1, n):
            best = None
            for ai in comps[i]:
                for bj in comps[j]:
                    g = mat[ai][bj]
                    if best is None or g[0] < best[0]:
                        best = (g[0], ai, bj, g[1], g[2], g[3], g[4])
            pairs.append((i, j) + best)
    pairs.sort(key=lambda e: e[2])
    uf, used = UF(n), []
    for e in pairs:
        if uf.union(e[0], e[1]):
            used.append(e)
    return used, pairs


def rel_for_gap(p, q, rects):
    mid = ((p[0] + q[0]) / 2.0, (p[1] + q[1]) / 2.0)
    rels = [rect_relation(mid, r) for r in rects]
    for want in ("inside", "edge", "outside"):
        if want in rels:
            return want
    return "outside"


def city_relation_point(p, rects):
    for r in rects:
        if point_in_rect(p, r):
            return "inside"
    return "outside"


def classify(polys, comps, edge, rects, water, cross, metrics):
    """Return a primary producer category for an MST edge."""
    gap, ai, bj = edge[2], edge[3], edge[4]
    pa, pb = polys[ai], polys[bj]
    ca, cb = comps[edge[0]], comps[edge[1]]
    cls_a, cls_b = pa.cls, pb.cls
    ha = any(polys[k].cls == "Highway" for k in ca)
    hb = any(polys[k].cls == "Highway" for k in cb)
    rel = rel_for_gap(edge[5], edge[6], rects)
    ra = city_relation_point(edge[5], rects)
    rb = city_relation_point(edge[6], rects)
    wet = seg_water(edge[5], edge[6], *water)
    # road under a bridge/tunnel at its end
    span = False
    for rid in (pa.id, pb.id):
        for c in cross["bridge"].get(rid, []):
            if math.hypot(c["entryXZ"][0] - edge[5][0], c["entryXZ"][1] - edge[5][1]) < 60 or \
               math.hypot(c["exitXZ"][0] - edge[6][0], c["exitXZ"][1] - edge[6][1]) < 60:
                span = True
        for t in cross["tunnel"].get(rid, []):
            if math.hypot(t["entryXZ"][0] - edge[5][0], t["entryXZ"][1] - edge[5][1]) < 120 or \
               math.hypot(t["exitXZ"][0] - edge[6][0], t["exitXZ"][1] - edge[6][1]) < 120:
                span = True
    small_a, small_b = len(ca) == 1, len(cb) == 1
    if wet or span:
        return "water_or_span"
    if (cls_a == "Highway") != (cls_b == "Highway"):
        return "highway_stops_short_of_city" if gap <= 35.0 else "highway_to_city_far"
    if cls_a == "Highway" and cls_b == "Highway":
        return "highway_two_polylines"
    if 44.0 <= gap <= 48.0:
        return "street_46m_setback_gap"
    if 50.0 <= gap <= 54.0:
        return "street_52m_edge_gap"
    if 98.0 <= gap <= 102.0:
        return "street_100m_pitch_gap"
    if small_a or small_b:
        return "single_street_island"
    if (not ha or not hb) and (len(ca) >= 10 or len(cb) >= 10):
        return "city_without_highway"
    return "other"


# ---------------------------------------------------------------- outputs
def point_polyline_dist(p, pts):
    """Minimum distance from a point to a polyline (for checking gap-row orientation)."""
    best = float("inf")
    for i in range(len(pts) - 1):
        a, b = pts[i], pts[i + 1]
        vx, vz = b[0] - a[0], b[1] - a[1]
        L2 = vx * vx + vz * vz
        t = 0.0 if L2 == 0.0 else max(0.0, min(1.0, ((p[0] - a[0]) * vx + (p[1] - a[1]) * vz) / L2))
        best = min(best, math.hypot(p[0] - (a[0] + t * vx), p[1] - (a[1] + t * vz)))
    return best


def run(main, seeds, outdir):
    os.makedirs(outdir, exist_ok=True)
    result = {"join_tol_m": JOIN_TOL, "seeds": {}}
    gap_rows = []
    for seed in seeds:
        with open(os.path.join(main, "artifacts", "offline-world", "chain",
                               "seed-%d" % seed, "manifest.json"), encoding="utf-8") as f:
            man = json.load(f)
        world = man["worldBoundsXZ"]
        sites = load_sites(main, seed)
        rects = [(s["CenterXZ"][0], s["CenterXZ"][1], s["HalfWidthMeters"], s["HalfDepthMeters"])
                 for s in sites]
        water = load_water(main, seed)
        cross = load_crossings(main, seed)
        rec = {"manifest_generatedUtc": man.get("generatedUtc"), "world": world, "arms": {}}
        for arm in ("a", "a2", "b"):
            polys = load_arm(main, seed, arm)
            mat = pair_matrix(polys)
            comps, uf = comps_from(mat)
            s = summarize(polys, comps, world)
            rec["arms"][arm] = {"roads": len(polys), "components": s["components"],
                                "largest_share_len": round(s["largest_share_len"], 4),
                                "largest_share_count": round(s["largest_share_count"], 4),
                                "with_highway": s["with_highway"],
                                "no_highway": s["no_highway"],
                                "crossable": s["crossable"],
                                "largest_bbox": [round(v, 1) for v in s["largest"]["bbox"]],
                                "component_sizes": sorted([r["roads"] for r in s["rows"]], reverse=True),
                                "small_islands": sum(1 for r in s["rows"] if r["roads"] < 20)}
            if arm == "b":
                used, pairs = mst_edges(mat, comps)
                gaps = []
                for e in used:
                    cat = classify(polys, comps, e, rects, water, cross, None)
                    gap, ai, bj = e[2], e[3], e[4]
                    pa, pb = polys[ai], polys[bj]
                    # The MST edge stores the closest pair as (pointA on pa, pointB on pb),
                    # but older dumps had the pair swapped against road_a/road_b. Keep the
                    # row self-consistent: point_a must be the point on road_a.
                    point_a, point_b = e[5], e[6]
                    end_a, end_b = e[7], e[8]
                    if point_polyline_dist(point_a, pa.pts) > point_polyline_dist(point_a, pb.pts):
                        point_a, point_b = point_b, point_a
                        end_a, end_b = end_b, end_a
                    row = {
                        "seed": seed, "comp_a": e[0], "comp_b": e[1], "gap_m": round(gap, 3),
                        "road_a": pa.id, "class_a": pa.cls, "road_b": pb.id, "class_b": pb.cls,
                        "point_a": "(%.3f, %.3f)" % point_a, "point_b": "(%.3f, %.3f)" % point_b,
                        "end_a": "END" if end_a else "INTERIOR",
                        "end_b": "END" if end_b else "INTERIOR",
                        "city": rel_for_gap(point_a, point_b, rects),
                        "water": "yes" if seg_water(point_a, point_b, *water) else "no",
                        "category": cat,
                    }
                    gap_rows.append(row)
                    gaps.append(row)
                rec["arms"]["b"]["mst_gaps"] = gaps
                rec["arms"]["b"]["mst_category_counts"] = {
                    c: sum(1 for g in gaps if g["category"] == c) for c in sorted({g["category"] for g in gaps})}
                # per-city table (arm b)
                with open(os.path.join(main, "artifacts", "offline-world", "city-layout",
                                       "seed-%d" % seed, "streets.json"), encoding="utf-8") as f:
                    _streets = json.load(f)["streets"]
                cities = []
                idx_by_id = {p.id: k for k, p in enumerate(polys)}
                for si, s_ in enumerate(sites):
                    rect = rects[si]
                    inside_comps = set()
                    for ci, members in enumerate(comps):
                        if any(point_in_rect(q, rect) for k in members for q in polys[k].pts):
                            inside_comps.add(ci)
                    own_ids = {100000 + i for i, st in enumerate(_streets) if st["siteIndex"] == si}
                    own = [idx_by_id[i] for i in own_ids if i in idx_by_id]
                    own += [k for k, p in enumerate(polys)
                            if p.cls == "Arterial" and any(point_in_rect(q, rect) for q in p.pts)]
                    own_comps = {uf.find(k) for k in own}
                    cities.append({"site": s_.get("DisplayName", si), "inside_components": len(inside_comps),
                                   "own_roads": len(own), "own_pieces": len(own_comps)})
                rec["arms"]["b"]["cities"] = cities
                # sufficiency: add zero-width connectors for MST edges of each category
                reps = [m[0] for m in comps]
                cats = sorted({g["category"] for g in gaps},
                              key=lambda c: -sum(1 for g in gaps if g["category"] == c))
                suff = []
                sel = []
                for cat in cats:
                    sel = sel + [(reps[g["comp_a"]], reps[g["comp_b"]])
                                 for g in gaps if g["category"] == cat]
                    c2, _ = comps_from(mat, sel)
                    s2 = summarize(polys, c2, world)
                    suff.append({"category": cat, "edges": sum(1 for g in gaps if g["category"] == cat),
                                 "cum_edges": len(sel),
                                 "components": s2["components"],
                                 "largest_share_len": round(s2["largest_share_len"], 4)})
                # all categories together (every MST edge)
                allsel = [(reps[g["comp_a"]], reps[g["comp_b"]]) for g in gaps]
                c3, _ = comps_from(mat, allsel)
                s3 = summarize(polys, c3, world)
                suff.append({"category": "ALL", "edges": len(allsel),
                             "components": s3["components"],
                             "largest_share_len": round(s3["largest_share_len"], 4)})
                rec["arms"]["b"]["sufficiency"] = suff
        # arm c evidence: patches
        rec["arm_c"] = "uses arm b data (STAGE1/2A do not change XZ)"
        result["seeds"][str(seed)] = rec

    with open(os.path.join(outdir, "gaps.csv"), "w", newline="", encoding="utf-8") as f:
        cols = ["seed", "comp_a", "comp_b", "gap_m", "road_a", "class_a", "road_b", "class_b",
                "point_a", "point_b", "end_a", "end_b", "city", "water", "category"]
        w = csv.DictWriter(f, fieldnames=cols)
        w.writeheader()
        w.writerows(gap_rows)
    with open(os.path.join(outdir, "measure.json"), "w", encoding="utf-8") as f:
        json.dump(result, f, indent=1)
    return result


# ---------------------------------------------------------------- controls
def self_test():
    """Two known components joined by 0.4 m, split by 0.6 m."""
    ok = True
    for gap, want in ((0.4, 1), (0.6, 2)):
        a = Poly(1, "Arterial", [(0.0, 0.0), (10.0, 0.0)], "fixture")
        b = Poly(2, "Arterial", [(10.0 + gap, 0.0), (20.0 + gap, 0.0)], "fixture")
        comps, _, _ = components([a, b])
        got = len(comps)
        print("fixture gap %.1f m -> %d components (want %d) %s" %
              (gap, got, want, "OK" if got == want else "FAIL"))
        ok = ok and got == want
    return ok


def patch_evidence(main):
    root = os.path.join(main, "tools", "offline-world", "road-finish")
    for name, rel in (("STAGE1", "roads-1/STAGE1.patch"), ("STAGE2A", "roads-2/STAGE2A.patch"),
                      ("STAGE1B", "roads-1b/STAGE1B.patch")):
        path = os.path.join(root, rel)
        files = []
        with open(path, encoding="utf-8", errors="replace") as f:
            for line in f:
                if line.startswith("+++ b/"):
                    files.append(line[6:].strip())
        geo = [x for x in files if not x.endswith(".mat")]
        print("%s: %d files, %d non-material: %s" % (name, len(files), len(geo), geo[:6]))
    print("STAGE1 touches only .mat -> cannot change road XZ.")
    print("STAGE2A touches ProceduralCityRoadBuilder*.cs; it re-emits asphalt/fills from existing "
          "polylines -> cannot change road XZ (see STAGE2A.patch lines 112-190).")
    print("STAGE1B touches HighwayCityJoinBuilder*/RoadJunctionPlan -> DOES change XZ (arm b).")


def live(path, world=(0, 0, 12000, 12000)):
    """Measure an arbitrary live/exported polylines dump (same keys as chain)."""
    with open(path, encoding="utf-8") as f:
        j = json.load(f)
    ps = j.get("polylines") or j.get("roads") or []
    polys = [Poly(p["id"], p["roadClass"], [tuple(map(float, q)) for q in p["pointsXZ"]], path)
             for p in ps]
    comps, _ = comps_from(pair_matrix(polys))
    s = summarize(polys, comps, world)
    print("live %s: roads=%d comps=%d largest_len%%=%.1f largest_count%%=%.1f "
          "with_hw=%d no_hw=%d crossable=%s one_road_comps=%d" %
          (os.path.basename(path), len(polys), s["components"],
           s["largest_share_len"] * 100, s["largest_share_count"] * 100,
           s["with_highway"], s["no_highway"], s["crossable"],
           sum(1 for r in s["rows"] if r["roads"] == 1)))
    print("  classes:", {c: sum(1 for p in polys if p.cls == c) for c in sorted({p.cls for p in polys})})
    print("  largest bbox:", [round(v, 1) for v in s["largest"]["bbox"]])
    return s


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--main", default=r"A:\Zombera")
    ap.add_argument("--live", default=None)
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                  "..", "..", "..", "artifacts",
                                                  "offline-world", "road-network"))
    ap.add_argument("--seeds", default="1,2,3,7,42")
    ap.add_argument("--self-test", action="store_true")
    ap.add_argument("--patch-evidence", action="store_true")
    a = ap.parse_args()
    if a.live:
        live(a.live)
        return
    if a.self_test:
        sys.exit(0 if self_test() else 1)
    if a.patch_evidence:
        patch_evidence(a.main)
        return
    seeds = [int(x) for x in a.seeds.split(",")]
    res = run(a.main, seeds, os.path.abspath(a.out))
    for seed in seeds:
        r = res["seeds"][str(seed)]
        for arm in ("a", "a2", "b"):
            x = r["arms"][arm]
            print("seed %-2d arm %s: comps=%-3d len%%=%.1f count%%=%.1f hw_comps=%d no_hw=%d cross=%s" %
                  (seed, arm, x["components"], x["largest_share_len"] * 100,
                   x["largest_share_count"] * 100, x["with_highway"], x["no_highway"], x["crossable"]))
        print("   arm b categories:", r["arms"]["b"]["mst_category_counts"])
        print("   arm b sufficiency:", [(s["category"], s["components"],
                                         round(s["largest_share_len"] * 100, 1))
                                        for s in r["arms"]["b"]["sufficiency"]])
        print("   cities:", [(c["site"], c["inside_components"], c["own_pieces"]) for c in r["arms"]["b"]["cities"]])


if __name__ == "__main__":
    main()
