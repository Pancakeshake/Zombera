#!/usr/bin/env python3
"""RN-12 step 2-4 analysis: stacked overlap, corner folds, new crossings."""
import csv, json, math, os

TMP = r"A:\ZomberaTemp\flush"
OUT = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush"
SEEDS = [1, 2, 3, 7, 42]


def seg(p, q, a, b):
    def cross(o, u, v):
        return (u[0] - o[0]) * (v[1] - o[1]) - (u[1] - o[1]) * (v[0] - o[0])
    d1 = cross(a, b, p); d2 = cross(a, b, q); d3 = cross(p, q, a); d4 = cross(p, q, b)
    if ((d1 > 0) != (d2 > 0)) and ((d3 > 0) != (d4 > 0)): return True
    return False


def near_end(x, z, pts, tol=2.0):
    return math.hypot(x - pts[0][0], z - pts[0][1]) < tol or math.hypot(x - pts[-1][0], z - pts[-1][1]) < tol


def crossings(roads, changed_ids):
    byid = {r["id"]: r for r in roads}
    hits = {}
    for rid in changed_ids:
        r = byid[rid]
        crossed = set()
        for o in roads:
            if o["id"] == rid or o["roadClass"] == "Highway": continue
            for i in range(len(r["pointsXZ"]) - 1):
                a, b = r["pointsXZ"][i], r["pointsXZ"][i + 1]
                for j in range(len(o["pointsXZ"]) - 1):
                    c, d = o["pointsXZ"][j], o["pointsXZ"][j + 1]
                    if seg(a, b, c, d):
                        # ignore shared endpoints: the joined terminal always touches its city road
                        if near_end(a[0], a[1], o["pointsXZ"]) or near_end(b[0], b[1], o["pointsXZ"]): continue
                        crossed.add(o["id"]); break
        hits[rid] = sorted(crossed)
    return hits


def closest(x, z, pts):
    best = 1e18
    for j in range(len(pts) - 1):
        ax, az = pts[j]; bx, bz = pts[j + 1]
        dx, dz = bx - ax, bz - az
        L2 = dx * dx + dz * dz
        t = 0.0 if L2 < 1e-12 else max(0.0, min(1.0, ((x - ax) * dx + (z - az) * dz) / L2))
        qx, qz = ax + dx * t, az + dz * t
        best = min(best, (x - qx) ** 2 + (z - qz) ** 2)
    return math.sqrt(best)


def overlap_pair(a, b, step=0.5):
    """Length of a's approach where a and b centrelines are inside the combined half width."""
    hw = (a["w"] + b["w"]) * 0.5
    pts = a["pointsXZ"]
    best = 0.0; run = 0.0
    for i in range(len(pts) - 1):
        ax, az = pts[i]; bx, bz = pts[i + 1]
        L = math.hypot(bx - ax, bz - az); n = max(1, int(L / step))
        for s in range(n):
            t = s / n; x = ax + (bx - ax) * t; z = az + (bz - az) * t
            if closest(x, z, b["pointsXZ"]) <= hw:
                run += L / n; best = max(best, run)
            else:
                run = 0.0
    return best


def main():
    result = {"overlap": [], "crossings": []}
    for seed in SEEDS:
        cand = json.load(open(os.path.join(TMP, "roads-FLUSH-cf97", "seed-%d.json" % seed)))
        head = json.load(open(os.path.join(TMP, "roads", "seed-%d.json" % seed)))
        cr = {r["id"]: r for r in cand["polylines"]}
        hr = {r["id"]: r for r in head["polylines"]}
        changed = []
        for rid, r in cr.items():
            if r["roadClass"] != "Highway" or rid not in hr: continue
            h = hr[rid]
            d = 0.0
            if len(h["pointsXZ"]) == len(r["pointsXZ"]):
                d = max(max(abs(x - y) for x, y in zip(p, q)) for p, q in zip(h["pointsXZ"], r["pointsXZ"]))
            else:
                d = 1e9
            if d > 0.01: changed.append(rid)
        ch = crossings(cand["polylines"], changed)
        hh = crossings(head["polylines"], changed)
        new = {rid: sorted(set(ch[rid]) - set(hh[rid])) for rid in changed}
        result["crossings"].append({"seed": seed, "changed": changed,
                                    "new_roads": {k: v for k, v in new.items() if v},
                                    "head_cross": {k: hh[k] for k in changed}})
        # welded pairs: ends within 0.5 m
        ends = []
        for r in cand["polylines"]:
            if r["roadClass"] != "Highway" or len(r["pointsXZ"]) < 2: continue
            ends.append((r["id"], "start", r["pointsXZ"][0]))
            ends.append((r["id"], "end", r["pointsXZ"][-1]))
        seen = set()
        for i in range(len(ends)):
            for j in range(i + 1, len(ends)):
                if ends[i][0] == ends[j][0]: continue
                if math.hypot(ends[i][2][0] - ends[j][2][0], ends[i][2][1] - ends[j][2][1]) < 0.5:
                    key = tuple(sorted((ends[i][0], ends[j][0])))
                    if key in seen: continue
                    seen.add(key)
                    a = cr[key[0]]; b = cr[key[1]]
                    ov = overlap_pair(a, b)
                    result["overlap"].append({"seed": seed, "pair": list(key), "overlap_m": round(ov, 1),
                                              "at": [round(ends[i][2][0], 1), round(ends[i][2][1], 1)]})
    open(os.path.join(OUT, "RN-12-analysis.json"), "w").write(json.dumps(result, indent=1))
    print(json.dumps(result, indent=1))


if __name__ == "__main__":
    main()
