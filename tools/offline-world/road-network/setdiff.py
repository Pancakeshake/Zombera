#!/usr/bin/env python3
"""RN-02: spatial diff between the live Unity dump and the lab seed-1 road set.

Read-only. Stdlib only, `python -I`.
"""
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import measure as M  # noqa: E402

LIVE = r"A:\Zombera\artifacts\grandplan-live\city-polylines.json"
LAB = r"A:\Zombera\artifacts\offline-world\road-finish\roads-1b\traffic-variant\seed-1\roads-final.json"
SITES = r"A:\Zombera\artifacts\offline-world\chain\seed-1\sites.json"
OUT = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network"


def load(path):
    with open(path, encoding="utf-8") as f:
        j = json.load(f)
    ps = j.get("polylines") or j.get("roads") or []
    return [M.Poly(p["id"], p["roadClass"], [tuple(map(float, q)) for q in p["pointsXZ"]], path)
            for p in ps]


def seg_grid(polys, cell=50.0):
    g = {}
    for p in polys:
        for i in range(len(p.pts) - 1):
            a, b = p.pts[i], p.pts[i + 1]
            x0, x1 = min(a[0], b[0]), max(a[0], b[0])
            z0, z1 = min(a[1], b[1]), max(a[1], b[1])
            for cx in range(int(x0 // cell), int(x1 // cell) + 1):
                for cz in range(int(z0 // cell), int(z1 // cell) + 1):
                    g.setdefault((cx, cz), []).append((a, b))
    return g


def point_seg(p, a, b):
    vx, vz = b[0] - a[0], b[1] - a[1]
    wx, wz = p[0] - a[0], p[1] - a[1]
    L2 = vx * vx + vz * vz
    t = 0.0 if L2 == 0 else max(0.0, min(1.0, (wx * vx + wz * vz) / L2))
    return math.hypot(p[0] - (a[0] + t * vx), p[1] - (a[1] + t * vz))


def min_dist(grid, p, r=5.0, cell=50.0):
    cx, cz = int(p[0] // cell), int(p[1] // cell)
    best = 1e9
    for ix in (cx - 1, cx, cx + 1):
        for iz in (cz - 1, cz, cz + 1):
            for a, b in grid.get((ix, iz), ()):
                d = point_seg(p, a, b)
                if d < best:
                    best = d
    return best


def samples(poly, step=2.0):
    for i in range(len(poly.pts) - 1):
        a, b = poly.pts[i], poly.pts[i + 1]
        L = math.hypot(b[0] - a[0], b[1] - a[1])
        n = max(1, int(L / step))
        for k in range(n):
            t = k / n
            yield (a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1])), L / n


def road_match(polys, grid):
    """Per road: (length, frac within 1 m, frac within 5 m)."""
    out = []
    for p in polys:
        tot = in1 = in5 = 0.0
        for q, w in samples(p):
            d = min_dist(grid, q)
            tot += w
            if d <= 1.0:
                in1 += w
            if d <= 5.0:
                in5 += w
        out.append((p, tot, in1 / tot if tot else 0.0, in5 / tot if tot else 0.0))
    return out


def family(p):
    if p.cls == "Highway":
        return "Highway 200xxx"
    bucket = p.id // 100000
    if p.id % 100000 < 1000:
        return p.cls + " 10xxx/100xxx (lab)"
    return "%s city-%d (id %dxxxxx)" % (p.cls, bucket, bucket)


def city_of(pt, sites):
    for s in sites:
        cx, cz = s["CenterXZ"]
        if abs(pt[0] - cx) <= s["HalfWidthMeters"] and abs(pt[1] - cz) <= s["HalfDepthMeters"]:
            return s["DisplayName"]
    return "outside"


def main():
    live, lab = load(LIVE), load(LAB)
    sites = json.load(open(SITES, encoding="utf-8"))["citySites"]
    g_lab, g_live = seg_grid(lab), seg_grid(live)
    lm = road_match(live, g_lab)
    lb = road_match(lab, g_live)
    res = {"live_roads": len(live), "lab_roads": len(lab)}

    # 1. seed check by highway
    hw_live = [r for r in lm if r[0].cls == "Highway"]
    hw_lab = [r for r in lb if r[0].cls == "Highway"]
    res["highway_len_live"] = sum(r[1] for r in hw_live)
    res["highway_share5_live_within_lab"] = sum(r[1] * r[3] for r in hw_live) / res["highway_len_live"]
    res["highway_share1_live_within_lab"] = sum(r[1] * r[2] for r in hw_live) / res["highway_len_live"]
    res["highway_share5_lab_within_live"] = sum(r[1] * r[3] for r in hw_lab) / sum(r[1] for r in hw_lab)

    # 2. per-family length and shares
    fam = {}
    for rows, tag in ((lm, "live"), (lb, "lab")):
        for p, L, s1, s5 in rows:
            k = tag + " | " + family(p)
            d = fam.setdefault(k, {"n": 0, "km": 0.0, "in1": 0.0, "in5": 0.0})
            d["n"] += 1
            d["km"] += L / 1000.0
            d["in1"] += L * s1
            d["in5"] += L * s5
    res["families"] = {k: {"n": v["n"], "km": round(v["km"], 3),
                           "pct1": round(100 * v["in1"] / v["km"] / 1000 if v["km"] else 0, 1),
                           "pct5": round(100 * v["in5"] / v["km"] / 1000 if v["km"] else 0, 1)}
                       for k, v in fam.items()}

    # 3. unmatched roads (lab lacks / lab extra)
    live_lacks = [r for r in lm if r[3] < 0.5]
    lab_extra = [r for r in lb if r[3] < 0.5]
    res["live_unmatched"] = len(live_lacks)
    res["live_unmatched_km"] = round(sum(r[1] for r in live_lacks) / 1000, 1)
    res["lab_unmatched"] = len(lab_extra)
    res["lab_unmatched_km"] = round(sum(r[1] for r in lab_extra) / 1000, 1)

    def examples(rows, k=3):
        out = []
        for p, L, s1, s5 in rows[:k]:
            mid = p.pts[len(p.pts) // 2]
            out.append({"id": p.id, "cls": p.cls, "km": round(L / 1000, 2),
                        "mid": [round(mid[0], 1), round(mid[1], 1)],
                        "city": city_of(mid, sites), "in5": round(100 * s5, 0)})
        return out
    live_lacks.sort(key=lambda r: -r[1])
    lab_extra.sort(key=lambda r: -r[1])
    res["live_lacks_examples"] = examples(live_lacks)
    res["lab_extra_examples"] = examples(lab_extra)
    res["live_lacks_by_family"] = {}
    for p, L, s1, s5 in live_lacks:
        k = family(p)
        d = res["live_lacks_by_family"].setdefault(k, {"n": 0, "km": 0.0})
        d["n"] += 1
        d["km"] += L / 1000.0
    for v in res["live_lacks_by_family"].values():
        v["km"] = round(v["km"], 1)
    res["lab_extra_by_family"] = {}
    for p, L, s1, s5 in lab_extra:
        k = family(p)
        d = res["lab_extra_by_family"].setdefault(k, {"n": 0, "km": 0.0})
        d["n"] += 1
        d["km"] += L / 1000.0
    for v in res["lab_extra_by_family"].values():
        v["km"] = round(v["km"], 1)

    # 4. components of live, live minus unmatched, live minus Arterial only
    def comps(polys):
        mat = M.pair_matrix(polys)
        cs, _ = M.comps_from(mat)
        s = M.summarize(polys, cs, (0, 0, 12000, 12000))
        return {"components": s["components"], "largest_len_pct": round(100 * s["largest_share_len"], 1),
                "largest_count_pct": round(100 * s["largest_share_count"], 1),
                "sizes": sorted((r["roads"] for r in s["rows"]), reverse=True)[:8]}
    res["live_all"] = comps(live)
    keep = [r[0] for r in lm if r[3] >= 0.5]
    res["live_matched_only"] = comps(keep)
    # remove the specific family that dominates the unmatched set
    main_fam = max(res["live_lacks_by_family"], key=lambda k: res["live_lacks_by_family"][k]["km"])
    res["removed_family"] = main_fam
    nofam = [r[0] for r in lm if family(r[0]) != main_fam]
    res["live_minus_main_family"] = comps(nofam)
    # reverse: lab + live unmatched roads
    res["lab_plus_live_unmatched"] = comps(lab + [r[0] for r in live_lacks])

    with open(os.path.join(OUT, "setdiff.json"), "w", encoding="utf-8") as f:
        json.dump(res, f, indent=1)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
